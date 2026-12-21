using System;
using System.Collections.Generic;
using System.Threading;

namespace DroidDeck.Lib.Tray
{
    /// <summary>
    /// Implementação vazia para modo headless (--headless/--no-tray) ou ambiente sem desktop.
    /// Apenas mantém o processo vivo até receber sinal de encerramento.
    /// </summary>
    public sealed class NullTrayHost : ITrayHost
    {
        private readonly ManualResetEventSlim _exit = new(false);

        public event Action? Activated { add { } remove { } }
        public event Action? MenuOpening { add { } remove { } }

        public void SetMenu(IReadOnlyList<TrayMenuItem> items) { }
        public void SetTooltip(string text) { }
        public void ShowNotification(string title, string message, bool isWarning = false) { }
        public bool AskYesNo(string title, string message) => false;

        public void Run(CancellationToken cancellationToken)
        {
            try
            {
                using var reg = cancellationToken.Register(() => _exit.Set());
                _exit.Wait(cancellationToken);
            }
            catch (OperationCanceledException) { }
        }

        public void RequestExit() => _exit.Set();
        public void Dispose() => _exit.Dispose();
    }
}
