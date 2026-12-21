using System;
using System.Collections.Generic;
using System.Threading;

namespace DroidDeck.Lib.Tray
{
    /// <summary>Item do menu de contexto da bandeja (independente de framework UI).</summary>
    public sealed class TrayMenuItem
    {
        public string Label { get; set; } = string.Empty;
        public Action? OnClick { get; set; }
        public bool Enabled { get; set; } = true;
        public bool Checked { get; set; }
        public bool IsSeparator { get; init; }

        public static TrayMenuItem Separator() => new() { IsSeparator = true, Enabled = false };
    }

    /// <summary>
    /// Contrato da bandeja do sistema: ícone, menu de contexto, balão de aviso e loop nativo.
    /// Cada plataforma implementa seu jeito: Shell_NotifyIconW no Windows, StatusNotifierItem
    /// no Linux (D-Bus), NSStatusItem no macOS (AppKit via runtime ObjC), e NullTrayHost em
    /// modo headless/sem desktop.
    /// </summary>
    public interface ITrayHost : IDisposable
    {
        /// <summary>Disparado no clique principal/duplo no ícone (abre o configurador).</summary>
        event Action? Activated;

        /// <summary>Disparado imediatamente antes de exibir o menu, para atualizar estado dinâmico.</summary>
        event Action? MenuOpening;

        /// <summary>Atualiza a lista de itens do menu de contexto.</summary>
        void SetMenu(IReadOnlyList<TrayMenuItem> items);

        /// <summary>Atualiza o texto de tooltip do ícone.</summary>
        void SetTooltip(string text);

        /// <summary>Mostra um balão/notificação rápida ao usuário.</summary>
        void ShowNotification(string title, string message, bool isWarning = false);

        /// <summary>Pergunta Sim/Não nativa quando há desktop (retorna false em headless).</summary>
        bool AskYesNo(string title, string message);

        /// <summary>
        /// Entra no loop de mensagens nativo da bandeja e bloqueia até <see cref="RequestExit"/>
        /// ou cancelamento de <paramref name="cancellationToken"/>.
        /// </summary>
        void Run(CancellationToken cancellationToken);

        /// <summary>Solicita o encerramento do loop da bandeja (thread-safe).</summary>
        void RequestExit();
    }
}
