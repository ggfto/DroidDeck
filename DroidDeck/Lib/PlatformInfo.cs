using System;
using System.Runtime.InteropServices;

namespace DroidDeck.Lib
{
    /// <summary>
    /// Sistema operacional em tempo de execução. O núcleo (HTTP, SignalR, perfis,
    /// integrações de rede) é portável; o que é só do Windows fica atrás destas
    /// perguntas — bandeja nativa por SO, mídia WinRT, mixer WASAPI, Voicemeeter,
    /// contadores de desempenho, DPAPI, netsh. É o mapa do caminho multiplataforma:
    /// cada serviço de sistema ganha a sua variante aqui, sem espalhar
    /// <c>OperatingSystem.IsWindows()</c> pelo código inteiro.
    /// </summary>
    public static class PlatformInfo
    {
        public static bool IsWindows => OperatingSystem.IsWindows();
        public static bool IsLinux => OperatingSystem.IsLinux();
        public static bool IsMacOS => OperatingSystem.IsMacOS();

        /// <summary>"Windows", "Linux", "macOS" ou o nome do sistema como o runtime o conhece.</summary>
        public static string Name =>
            IsWindows ? "Windows" :
            IsLinux ? "Linux" :
            IsMacOS ? "macOS" :
            RuntimeInformation.OSDescription;
    }
}
