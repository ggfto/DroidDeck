using System;
using System.IO;
using Microsoft.Extensions.Logging;

namespace DroidDeck.Lib.Tray
{
    /// <summary>
    /// Fábrica de bandeja multi-SO: escolhe em tempo de execução a implementação nativa
    /// (Windows Shell_NotifyIconW, Linux StatusNotifierItem D-Bus, macOS NSStatusItem) ou
    /// fallback headless.
    /// </summary>
    public static class TrayHostFactory
    {
        public static ITrayHost Create(ILoggerFactory loggerFactory, bool headless = false)
        {
            if (headless)
                return new NullTrayHost();

            var logger = loggerFactory.CreateLogger<ITrayHost>();
            var baseDir = AppContext.BaseDirectory;

            if (PlatformInfo.IsWindows)
                return new WindowsTrayHost(logger, "DroidDeck", Path.Combine(baseDir, "droiddeck.ico"));

#if !WINDOWS
            if (PlatformInfo.IsLinux)
                return new LinuxTrayHost(logger, "DroidDeck", Path.Combine(baseDir, "tray-128.png"));

            if (PlatformInfo.IsMacOS)
                return new MacOSTrayHost(logger, "DroidDeck", Path.Combine(baseDir, "tray-128.png"));
#endif

            return new NullTrayHost();
        }
    }
}
