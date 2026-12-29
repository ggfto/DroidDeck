using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using DroidDeck.Hubs;
using DroidDeck.Lib;
using DroidDeck.Models;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;

namespace DroidDeck.Services
{
    /// <summary>
    /// Indice atual dos botoes multi-passo (Steps: 1 -> 2 -> 3 -> 1). Persistido em steps.json
    /// e sincronizado em tempo real via SignalR (ReceiveButtonSteps).
    /// </summary>
    public class ButtonStepService
    {
        public const string Event = "ReceiveButtonSteps";

        private readonly ILogger<ButtonStepService> _logger;
        private readonly IHubContext<DeckHub>? _hub;
        private readonly object _lock = new();
        private readonly Dictionary<string, int> _indices;

        public ButtonStepService(ILogger<ButtonStepService> logger, IHubContext<DeckHub>? hub = null)
        {
            _logger = logger;
            _hub = hub;
            _indices = Load();
        }

        private static string FilePath => Path.Combine(AppPaths.RoamingDir, "steps.json");

        public int CurrentIndex(string buttonId)
        {
            lock (_lock) return _indices.TryGetValue(buttonId, out var i) && i >= 0 ? i : 0;
        }

        public object GetState()
        {
            lock (_lock) return new Dictionary<string, int>(_indices);
        }

        /// <summary>
        /// Executa o passo atual do botao e avanca ciclicamente para o proximo passo.
        /// Retorna a acao do passo executado.
        /// </summary>
        public DeckAction? Press(DeckButton button)
        {
            var steps = button.Steps;
            if (steps == null || steps.Count == 0) return button.Action;

            int current;
            lock (_lock)
            {
                current = _indices.TryGetValue(button.Id, out var i) && i >= 0 && i < steps.Count ? i : 0;
                var next = (current + 1) % steps.Count;
                if (next == 0) _indices.Remove(button.Id);
                else _indices[button.Id] = next;
                Save();
            }
            _ = BroadcastAsync();
            return steps[current]?.Action;
        }

        public void SetStep(string buttonId, int index)
        {
            lock (_lock)
            {
                if (index <= 0) _indices.Remove(buttonId);
                else _indices[buttonId] = index;
                Save();
            }
            _ = BroadcastAsync();
        }

        private async Task BroadcastAsync()
        {
            if (_hub == null) return;
            try { await _hub.Clients.All.SendAsync(Event, GetState()); }
            catch { }
        }

        private Dictionary<string, int> Load()
        {
            try
            {
                if (File.Exists(FilePath))
                    return JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(FilePath)) ?? new();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "steps.json ilegivel, iniciando no passo 0");
            }
            return new();
        }

        private void Save()
        {
            try
            {
                Directory.CreateDirectory(AppPaths.RoamingDir);
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(_indices));
                File.Move(tmp, FilePath, overwrite: true);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Falha ao gravar steps.json");
            }
        }
    }
}
