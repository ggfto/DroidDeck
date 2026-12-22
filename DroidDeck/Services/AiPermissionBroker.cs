using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DroidDeck.Hubs;
using Microsoft.AspNetCore.SignalR;

namespace DroidDeck.Services
{
    /// <summary>Uma opção de resposta para perguntas de múltipla escolha (ex.: formulários do OpenCode).</summary>
    public record PermissionOption(string Value, string Label);

    /// <summary>
    /// Um pedido de permissão ou pergunta de IA esperando resposta: quem pediu, qual ferramenta,
    /// o resumo do que vai rodar, opções (quando for pergunta de escolha) e quando foi criado.
    /// </summary>
    public record PendingPermission(
        string Id,
        string Provider,
        string Tool,
        string Summary,
        DateTimeOffset CreatedAt,
        IReadOnlyList<PermissionOption>? Options = null);

    /// <summary>
    /// Ponte entre o hook/plugin/watcher de IA rodando neste PC (que bloqueia a ferramenta
    /// esperando a decisão) e quem responde no celular ou no configurador: registra o
    /// pedido, avisa todo mundo pelo SignalR e espera "allow", "deny", "always" ou uma das
    /// opções da pergunta. Sem resposta no prazo, nega — ferramenta de IA travada para sempre
    /// é pior que um "não" que o modelo lê e contorna. Thread-safe com uma trava só.
    /// </summary>
    public class AiPermissionBroker
    {
        public const string Allow = "allow";
        public const string Deny = "deny";
        public const string Always = "always";
        public const string Cancelled = "cancelled";

        /// <summary>Evento SignalR de pedido novo: {id, provider, tool, summary, createdAt, options?}.</summary>
        public const string CreatedEvent = "ReceiveAiPermission";

        /// <summary>Evento SignalR de pedido resolvido: {id, decision}.</summary>
        public const string ResolvedEvent = "ReceiveAiPermissionResolved";

        private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(120);

        private sealed class PendingEntry
        {
            public required PendingPermission Info { get; init; }
            public required TaskCompletionSource<string> Done { get; init; }
        }

        private readonly object _gate = new();
        private readonly Dictionary<string, PendingEntry> _pending = new(StringComparer.Ordinal);
        private readonly IHubContext<DeckHub>? _hub;
        private readonly TimeSpan _timeout;

        /// <summary>Broker de verdade, para o DI: avisa os clientes pelo hub do deck.</summary>
        public AiPermissionBroker(IHubContext<DeckHub> hub, TimeSpan? timeout = null)
        {
            _hub = hub;
            _timeout = timeout is { } t && t > TimeSpan.Zero ? t : DefaultTimeout;
        }

        /// <summary>Broker sem hub (testes): os avisos viram no-op.</summary>
        public AiPermissionBroker(TimeSpan? timeout = null) : this(null!, timeout) { }

        /// <summary>Há pelo menos um cliente (celular/navegador) conectado no hub agora?</summary>
        public bool HasConnectedClients => _hub == null || DeckHub.ConnectedCount > 0;

        /// <summary>Foto das pendências agora, da mais antiga para a mais nova.</summary>
        public IReadOnlyList<PendingPermission> Pending
        {
            get
            {
                lock (_gate)
                {
                    return _pending.Values.Select(e => e.Info).OrderBy(p => p.CreatedAt).ToList();
                }
            }
        }

        /// <summary>
        /// Registra um pedido, avisa os clientes e espera a resposta até o prazo (ou cancelamento).
        /// Devolve "allow", "deny", "always", o valor escolhido de <paramref name="options"/>, ou
        /// <see cref="Cancelled"/> quando <paramref name="ct"/> é cancelado (ex.: respondido no terminal).
        /// </summary>
        public async Task<string> WaitAsync(
            string provider,
            string tool,
            string summary,
            IReadOnlyList<PermissionOption>? options = null,
            CancellationToken ct = default,
            bool requireClient = true)
        {
            // Ninguém olhando o celular: nega já (ou cancela, para watchers passivos), sem travar.
            if (requireClient && !HasConnectedClients) return Deny;

            var cleanTool = string.IsNullOrWhiteSpace(tool) ? "tool" : tool.Trim();
            var cleanOptions = options is { Count: > 0 } ? options : null;
            var info = new PendingPermission(
                Guid.NewGuid().ToString("N"),
                string.IsNullOrWhiteSpace(provider) ? "unknown" : provider.Trim(),
                cleanTool,
                string.IsNullOrWhiteSpace(summary) ? cleanTool : summary.Trim(),
                DateTimeOffset.UtcNow,
                cleanOptions);
            var entry = new PendingEntry
            {
                Info = info,
                Done = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously),
            };
            lock (_gate) _pending[info.Id] = entry;

            await BroadcastCreatedAsync(info);

            using var reg = ct.CanBeCanceled
                ? ct.Register(() => CancelInternal(info.Id, entry))
                : default;

            var winner = await Task.WhenAny(entry.Done.Task, Task.Delay(_timeout, ct.CanBeCanceled ? ct : CancellationToken.None));
            if (winner == entry.Done.Task) return await entry.Done.Task;

            // Prazo ou cancelamento: se o Resolve chegou junto e já tirou da lista, vale a resposta dele.
            bool removed;
            lock (_gate)
            {
                removed = _pending.TryGetValue(info.Id, out var current)
                    && ReferenceEquals(current, entry)
                    && _pending.Remove(info.Id);
            }
            if (!removed) return await entry.Done.Task;
            var fallback = ct.IsCancellationRequested ? Cancelled : Deny;
            await BroadcastResolvedAsync(info.Id, fallback);
            return fallback;
        }

        private void CancelInternal(string id, PendingEntry entry)
        {
            bool removed;
            lock (_gate)
            {
                removed = _pending.TryGetValue(id, out var current)
                    && ReferenceEquals(current, entry)
                    && _pending.Remove(id);
            }
            if (!removed) return;
            entry.Done.TrySetResult(Cancelled);
            _ = BroadcastResolvedAsync(id, Cancelled);
        }

        /// <summary>
        /// Responde um pedido pelo id. Para permissões comuns, aceita apenas allow/deny/always;
        /// para perguntas com opções, aceita "deny" ou qualquer opção válida (ou texto não vazio).
        /// </summary>
        public bool Resolve(string id, string decision)
        {
            if (string.IsNullOrWhiteSpace(id)) return false;
            var raw = decision?.Trim() ?? "";
            if (raw.Length == 0) return false;

            PendingEntry entry;
            string resolvedValue;
            lock (_gate)
            {
                if (!_pending.TryGetValue(id.Trim(), out var found)) return false;
                if (found.Info.Options is { Count: > 0 })
                {
                    resolvedValue = string.Equals(raw, Deny, StringComparison.OrdinalIgnoreCase) ? Deny : raw;
                }
                else
                {
                    var clean = raw.ToLowerInvariant();
                    if (clean is not (Allow or Deny or Always)) return false;
                    resolvedValue = clean;
                }
                entry = found;
                _pending.Remove(id.Trim());
            }
            entry.Done.TrySetResult(resolvedValue);
            // Resolve é síncrono: o aviso vai sem esperar (ele engole o próprio erro).
            _ = BroadcastResolvedAsync(entry.Info.Id, resolvedValue);
            return true;
        }

        private async Task BroadcastCreatedAsync(PendingPermission info)
        {
            if (_hub == null) return;
            try
            {
                await _hub.Clients.All.SendAsync(CreatedEvent, new
                {
                    id = info.Id,
                    provider = info.Provider,
                    tool = info.Tool,
                    summary = info.Summary,
                    createdAt = info.CreatedAt,
                    options = info.Options?.Select(o => new { value = o.Value, label = o.Label }).ToList(),
                });
            }
            catch { /* cliente desconectando não nega nem aprova nada */ }
        }

        private async Task BroadcastResolvedAsync(string id, string decision)
        {
            if (_hub == null) return;
            try
            {
                await _hub.Clients.All.SendAsync(ResolvedEvent, new { id, decision });
            }
            catch { /* idem */ }
        }
    }
}
