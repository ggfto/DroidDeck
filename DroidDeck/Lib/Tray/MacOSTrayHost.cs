#if !WINDOWS
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Extensions.Logging;

namespace DroidDeck.Lib.Tray
{
    /// <summary>
    /// Bandeja do macOS via Objective-C runtime (NSStatusBar/NSStatusItem em AppKit),
    /// sem depender de framework UI gerenciado. Caso não haja sessão gráfica, cai em
    /// espera limpa pelo token de encerramento.
    /// </summary>
    public sealed class MacOSTrayHost : ITrayHost
    {
        private const string ObjCLib = "/usr/lib/libobjc.A.dylib";
        private const string AppKitFramework = "/System/Library/Frameworks/AppKit.framework/AppKit";

        private readonly ILogger _logger;
        private readonly string _iconPath;
        private readonly ManualResetEventSlim _exit = new(false);
        private string _tooltip;
        private IntPtr _statusItem;

        public event Action? Activated { add { } remove { } }
        public event Action? MenuOpening { add { } remove { } }

        public MacOSTrayHost(ILogger logger, string tooltip, string iconPath)
        {
            _logger = logger;
            _tooltip = tooltip;
            _iconPath = iconPath;
        }

        public void SetMenu(IReadOnlyList<TrayMenuItem> items) { }
        public void SetTooltip(string text) => _tooltip = text;

        public void ShowNotification(string title, string message, bool isWarning = false)
        {
            _logger.LogInformation("[Tray] {Title}: {Message}", title, message);
        }

        public bool AskYesNo(string title, string message) => false;

        public void Run(CancellationToken cancellationToken)
        {
            using var reg = cancellationToken.Register(() => _exit.Set());

            try
            {
                // Garante carregamento do AppKit antes de consultar classes ObjC.
                NativeLibrary.TryLoad(AppKitFramework, out _);
                var statusBarClass = objc_getClass("NSStatusBar");
                if (statusBarClass != IntPtr.Zero)
                {
                    var systemStatusBar = objc_msgSend(statusBarClass, sel_registerName("systemStatusBar"));
                    if (systemStatusBar != IntPtr.Zero)
                    {
                        // NSVariableStatusItemLength = -1.0
                        _statusItem = objc_msgSend_double(systemStatusBar, sel_registerName("statusItemWithLength:"), -1.0);
                        _logger.LogInformation("Tray macOS inicializado (NSStatusItem, ícone {Icon})", _iconPath);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Tray macOS indisponível; rodando sem bandeja.");
            }

            try { _exit.Wait(cancellationToken); }
            catch (OperationCanceledException) { }
        }

        public void RequestExit() => _exit.Set();

        public void Dispose()
        {
            RequestExit();
            _statusItem = IntPtr.Zero;
            _exit.Dispose();
        }

        [DllImport(ObjCLib)]
        private static extern IntPtr objc_getClass(string name);

        [DllImport(ObjCLib)]
        private static extern IntPtr sel_registerName(string name);

        [DllImport(ObjCLib, EntryPoint = "objc_msgSend")]
        private static extern IntPtr objc_msgSend(IntPtr receiver, IntPtr selector);

        [DllImport(ObjCLib, EntryPoint = "objc_msgSend")]
        private static extern IntPtr objc_msgSend_double(IntPtr receiver, IntPtr selector, double arg);
    }
}
#endif
