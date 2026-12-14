using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DroidDeck.Hubs;
using Microsoft.AspNetCore.SignalR;

namespace DroidDeck.Services
{
    /// <summary>
    /// Um pedido de permissão de IA esperando resposta: quem pediu, qual ferramenta,
    /// o resumo do que vai rodar e quando foi criado.
    /// </summary>
    public record PendingPermission(string Id, string Provider, string Tool, string Summary, DateTimeOffset CreatedAt);

    /// <summary>
    /// Ponte entre o hook/plugin de IA rodando neste PC (que bloqueia a ferramenta
    /// esperando a decisão) e quem responde no celular ou no configurador: registra o
    /// pedido, avisa todo mundo pelo SignalR e espera "allow", "deny" ou "always".
    /// Sem resposta no prazo, nega — ferramenta de IA travada para sempre é pior que
    /// um "não" que o modelo lê e contorna. Thread-safe com uma trava só.
    /// </summary>
    public class AiPermissionBroker
    {
        public const string Allow = "allow";
        public const string Deny = "deny";
        public const string Always = "always";

        /// <summary>Evento SignalR de pedido novo: {id, provider, tool, summary, createdAt}.</summary>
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
        /// Registra um pedido, avisa os clientes e espera a resposta até o prazo.
        /// Devolve "allow", "deny" ou "always"; no prazo estourado devolve "deny" e
        /// tira o pedido da lista (com o aviso de resolvido, para a tela limpar).
        /// </summary>
        public async Task<string> WaitAsync(string provider, string tool, string summary)
        {
            // Ninguém olhando o celular: nega já, sem travar a ferramenta pelo prazo inteiro.
            if (_hub != null && DeckHub.ConnectedCount == 0) return Deny;

            var cleanTool = string.IsNullOrWhiteSpace(tool) ? "tool" : tool.Trim();
            var info = new PendingPermission(
                Guid.NewGuid().ToString("N"),
                string.IsNullOrWhiteSpace(provider) ? "unknown" : provider.Trim(),
                cleanTool,
                string.IsNullOrWhiteSpace(summary) ? cleanTool : summary.Trim(),
                DateTimeOffset.UtcNow);
            var entry = new PendingEntry
            {
                Info = info,
                Done = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously),
            };
            lock (_gate) _pending[info.Id] = entry;

            await BroadcastCreatedAsync(info);

            var winner = await Task.WhenAny(entry.Done.Task, Task.Delay(_timeout));
            if (winner == entry.Done.Task) return await entry.Done.Task;

            // Prazo: se o Resolve chegou junto e já tirou da lista, vale a resposta dele.
            bool removed;
            lock (_gate)
            {
                removed = _pending.TryGetValue(info.Id, out var current)
                    && ReferenceEquals(current, entry)
                    && _pending.Remove(info.Id);
            }
            if (!removed) return await entry.Done.Task;
            await BroadcastResolvedAsync(info.Id, Deny);
            return Deny;
        }

        /// <summary>
        /// Responde um pedido pelo id. Decisão fora de allow/deny/always não vale nada
        /// (nem derruba o pedido) e id que não está esperando devolve false.
        /// </summary>
        public bool Resolve(string id, string decision)
        {
            if (string.IsNullOrWhiteSpace(id)) return false;
            var clean = decision?.Trim().ToLowerInvariant() ?? "";
            if (clean is not (Allow or Deny or Always)) return false;

            PendingEntry entry;
            lock (_gate)
            {
                if (!_pending.TryGetValue(id.Trim(), out var found)) return false;
                entry = found;
                _pending.Remove(id.Trim());
            }
            entry.Done.TrySetResult(clean);
            // Resolve é síncrono: o aviso vai sem esperar (ele engole o próprio erro).
            _ = BroadcastResolvedAsync(entry.Info.Id, clean);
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
