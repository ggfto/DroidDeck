using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using DroidDeck.Audio;
using DroidDeck.Hubs;
using DroidDeck.Lib;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
#if WINDOWS
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
#endif

namespace DroidDeck.Actions.Providers
{
    /// <summary>
    /// Acoes do proprio Windows: trocar o dispositivo de audio padrao, travar, suspender e
    /// desligar a tela. Nenhuma executa codigo arbitrario, entao valem tambem pelo celular.
    ///
    /// O estado (dispositivos padrao atuais) acompanha trocas feitas fora do deck: o
    /// Windows avisa pelo IMMNotificationClient.
    /// </summary>
#if WINDOWS
    public sealed class WindowsProvider : IStatefulActionProvider, IMMNotificationClient, IDisposable
#else
    public sealed class WindowsProvider : IStatefulActionProvider, IDisposable
#endif
    {
        public const string None = "none";

        private readonly IHubContext<DeckHub> _hub;
        private readonly ILogger<WindowsProvider> _logger;
        private string? _lastPickedHex;
        private string? _lastPickedColor;
#if WINDOWS
        private readonly MMDeviceEnumerator? _enumerator;
        private System.Threading.Timer? _debounce;
#endif

        public WindowsProvider(IHubContext<DeckHub> hub, ILogger<WindowsProvider> logger)
        {
            _hub = hub;
            _logger = logger;
#if WINDOWS
            try
            {
                _enumerator = new MMDeviceEnumerator();
                _enumerator.RegisterEndpointNotificationCallback(this);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Windows: sem aviso de troca de dispositivo padrao");
            }
#endif
        }

        public string Type => "windows";
        public string StateEvent => "ReceiveWindowsState";

        public object GetState() => new
        {
            defaultOutput = DefaultAudioEndpoint.GetDefault(input: false),
            defaultInput = DefaultAudioEndpoint.GetDefault(input: true),
            lastPickedHex = _lastPickedHex,
            lastPickedColor = _lastPickedColor,
        };

        public ActionSchema Describe() => new()
        {
            Type = Type,
            Title = "Windows",
            Icon = "computer",
            Category = "Sistema",
            Stateful = true,
            Fields =
            {
                ActionField.Select("operation", "Ação",
                    ("setDefaultAudio", "Trocar o dispositivo de áudio padrão"),
                    ("colorPicker", "Conta-gotas (cor sob o cursor)"),
                    ("snapLeft", "Encaixar janela à esquerda"),
                    ("snapRight", "Encaixar janela à direita"),
                    ("maximize", "Maximizar janela"),
                    ("minimize", "Minimizar janela"),
                    ("moveNextMonitor", "Mover janela para outro monitor"),
                    ("superAltF4", "Fechar à força a janela em foco"),
                    ("restartExplorer", "Reiniciar barra de tarefas (Explorer)"),
                    ("clearClipboard", "Limpar área de transferência"),
                    ("lock", "Travar o computador"),
                    ("sleep", "Suspender"),
                    ("hibernate", "Hibernar"),
                    ("displayOff", "Desligar a tela"),
                    ("restart", "Reiniciar o PC"),
                    ("shutdown", "Desligar o PC")),
                ActionField.Select("colorFormat", "Formato da cor",
                    ("hex", "HEX (#RRGGBB)"),
                    ("rgb", "RGB (r, g, b)"),
                    ("hsl", "HSL (h, s%, l%)"))
                    .When("operation", "colorPicker"),
                ActionField.Select("deviceKind", "Tipo",
                    ("output", "Saída (fone, caixa de som)"),
                    ("input", "Entrada (microfone)"))
                    .When("operation", "setDefaultAudio"),
                ActionField.Dynamic("deviceId", "Dispositivo", "/api/actions/windows/audio-devices?kind={deviceKind}")
                    .When("operation", "setDefaultAudio"),
                new ActionField
                {
                    Key = "altDeviceId",
                    Label = "Alternar com (opcional)",
                    Kind = FieldKind.Select,
                    Default = None,
                    OptionsSource = "/api/actions/windows/audio-devices?kind={deviceKind}&optional=true",
                    Help = "Com um segundo dispositivo, cada toque alterna entre os dois (fone ↔ caixa de som).",
                }.When("operation", "setDefaultAudio"),
            },
        };

        public async Task ExecuteAsync(ActionContext c)
        {
            switch (c.Operation("setdefaultaudio"))
            {
                case "lock":
                    LockWorkStation();
                    break;
                case "sleep":
                    // Suspende (nao hiberna). Assincrono: o Windows dorme depois de responder.
                    _ = Task.Run(() => SetSuspendState(false, false, false));
                    break;
                case "hibernate":
                    _ = Task.Run(() => SetSuspendState(true, false, false));
                    break;
                case "displayoff":
                    // SC_MONITORPOWER 2 = desligar. SendMessageTimeout: um app travado no
                    // broadcast nao pode prender o deck.
                    SendMessageTimeout(HwndBroadcast, WmSysCommand, ScMonitorPower, (IntPtr)2, 0x0002, 1000, out _);
                    break;
                case "restart":
                    _ = Task.Run(() => RunShutdown("/r /t 0"));
                    break;
                case "shutdown":
                    _ = Task.Run(() => RunShutdown("/s /t 0"));
                    break;
                case "colorpicker":
                    await PickColorUnderCursorAsync(c.Get("colorFormat", "hex"));
                    break;
                case "snapleft":
                    SnapForegroundWindow(left: true);
                    break;
                case "snapright":
                    SnapForegroundWindow(left: false);
                    break;
                case "maximize":
                    ShowForegroundWindow(SwMaximize);
                    break;
                case "minimize":
                    ShowForegroundWindow(SwMinimize);
                    break;
                case "movenextmonitor":
                    MoveForegroundToNextMonitor();
                    break;
                case "superaltf4":
                    ForceCloseForegroundWindow();
                    break;
                case "restartexplorer":
                    RestartExplorer();
                    break;
                case "clearclipboard":
                    ClearClipboard();
                    break;
                default:
                    await SetDefaultAudioAsync(c);
                    break;
            }
        }

        private async Task PickColorUnderCursorAsync(string format)
        {
            if (!OperatingSystem.IsWindows()) return;
            if (!GetCursorPos(out var pt)) return;
            var dc = GetDC(IntPtr.Zero);
            if (dc == IntPtr.Zero) return;
            uint colorRef;
            try { colorRef = GetPixel(dc, pt.X, pt.Y); }
            finally { ReleaseDC(IntPtr.Zero, dc); }
            if (colorRef == 0xFFFFFFFFu) return;

            var r = (int)(colorRef & 0xFF);
            var g = (int)((colorRef >> 8) & 0xFF);
            var b = (int)((colorRef >> 16) & 0xFF);
            var hex = FormatColor(r, g, b, "hex");
            var formatted = FormatColor(r, g, b, format);

            _lastPickedHex = hex;
            _lastPickedColor = formatted;
            SetClipboardText(formatted);
            await BroadcastAsync();
        }

        /// <summary>Formata RGB para HEX (#RRGGBB), RGB ou HSL (testavel em qualquer SO).</summary>
        public static string FormatColor(int r, int g, int b, string format)
        {
            r = Math.Clamp(r, 0, 255);
            g = Math.Clamp(g, 0, 255);
            b = Math.Clamp(b, 0, 255);
            switch ((format ?? "hex").Trim().ToLowerInvariant())
            {
                case "rgb":
                    return $"rgb({r}, {g}, {b})";
                case "hsl":
                    var rf = r / 255.0;
                    var gf = g / 255.0;
                    var bf = b / 255.0;
                    var max = Math.Max(rf, Math.Max(gf, bf));
                    var min = Math.Min(rf, Math.Min(gf, bf));
                    var delta = max - min;
                    var l = (max + min) / 2.0;
                    double h = 0, s = 0;
                    if (delta > 0.0001)
                    {
                        s = l > 0.5 ? delta / (2.0 - max - min) : delta / (max + min);
                        if (Math.Abs(max - rf) < 0.0001) h = ((gf - bf) / delta) + (gf < bf ? 6 : 0);
                        else if (Math.Abs(max - gf) < 0.0001) h = ((bf - rf) / delta) + 2;
                        else h = ((rf - gf) / delta) + 4;
                        h *= 60.0;
                    }
                    return string.Format(CultureInfo.InvariantCulture, "hsl({0}, {1}%, {2}%)",
                        (int)Math.Round(h), (int)Math.Round(s * 100), (int)Math.Round(l * 100));
                default:
                    return $"#{r:X2}{g:X2}{b:X2}";
            }
        }

        private static void SnapForegroundWindow(bool left)
        {
            if (!OperatingSystem.IsWindows()) return;
            var hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return;
            var mon = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (!GetMonitorInfo(mon, ref mi)) return;

            ShowWindow(hwnd, SwRestore);
            var w = (mi.rcWork.Right - mi.rcWork.Left) / 2;
            var h = mi.rcWork.Bottom - mi.rcWork.Top;
            var x = left ? mi.rcWork.Left : mi.rcWork.Left + w;
            MoveWindow(hwnd, x, mi.rcWork.Top, w, h, true);
        }

        private static void ShowForegroundWindow(int cmd)
        {
            if (!OperatingSystem.IsWindows()) return;
            var hwnd = GetForegroundWindow();
            if (hwnd != IntPtr.Zero) ShowWindow(hwnd, cmd);
        }

        private static void MoveForegroundToNextMonitor()
        {
            if (!OperatingSystem.IsWindows()) return;
            var hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return;
            var monitors = new List<MONITORINFO>();
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (hMon, _, _, _) =>
            {
                var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                if (GetMonitorInfo(hMon, ref info)) monitors.Add(info);
                return true;
            }, IntPtr.Zero);
            if (monitors.Count < 2) return;

            var curMon = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
            var curInfo = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (!GetMonitorInfo(curMon, ref curInfo)) return;
            var idx = monitors.FindIndex(m =>
                m.rcMonitor.Left == curInfo.rcMonitor.Left && m.rcMonitor.Top == curInfo.rcMonitor.Top);
            var next = monitors[(idx + 1) % monitors.Count];

            var wasMax = IsZoomed(hwnd);
            if (wasMax) ShowWindow(hwnd, SwRestore);
            if (GetWindowRect(hwnd, out var wr))
            {
                var curW = Math.Max(1, curInfo.rcWork.Right - curInfo.rcWork.Left);
                var curH = Math.Max(1, curInfo.rcWork.Bottom - curInfo.rcWork.Top);
                var nextW = next.rcWork.Right - next.rcWork.Left;
                var nextH = next.rcWork.Bottom - next.rcWork.Top;
                var relX = (double)(wr.Left - curInfo.rcWork.Left) / curW;
                var relY = (double)(wr.Top - curInfo.rcWork.Top) / curH;
                var winW = Math.Min(wr.Right - wr.Left, nextW);
                var winH = Math.Min(wr.Bottom - wr.Top, nextH);
                var x = next.rcWork.Left + (int)Math.Round(relX * nextW);
                var y = next.rcWork.Top + (int)Math.Round(relY * nextH);
                MoveWindow(hwnd, x, y, winW, winH, true);
            }
            if (wasMax) ShowWindow(hwnd, SwMaximize);
        }

        private static readonly HashSet<string> ProtectedProcesses = new(StringComparer.OrdinalIgnoreCase)
        {
            "explorer", "droiddeck", "dwm", "csrss", "winlogon", "lsass", "services", "system", "idle", "shellexperiencehost", "startmenuexperiencehost",
        };

        private void ForceCloseForegroundWindow()
        {
            if (!OperatingSystem.IsWindows()) return;
            var hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return;
            GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == 0 || pid == Environment.ProcessId) return;
            try
            {
                using var p = Process.GetProcessById((int)pid);
                if (ProtectedProcesses.Contains(p.ProcessName)) return;
                p.Kill(entireProcessTree: false);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Windows: falha ao encerrar processo da janela em foco");
            }
        }

        private void RestartExplorer()
        {
            if (!OperatingSystem.IsWindows()) return;
            try
            {
                foreach (var p in Process.GetProcessesByName("explorer"))
                {
                    try { p.Kill(); p.WaitForExit(3000); } catch { }
                    finally { p.Dispose(); }
                }
                Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Windows: falha ao reiniciar explorer.exe");
            }
        }

        private static void ClearClipboard()
        {
            if (!OperatingSystem.IsWindows()) return;
            if (!OpenClipboard(IntPtr.Zero)) return;
            try { EmptyClipboard(); }
            finally { CloseClipboard(); }
        }

        private static void SetClipboardText(string text)
        {
            if (!OperatingSystem.IsWindows()) return;
            if (!OpenClipboard(IntPtr.Zero)) return;
            try
            {
                EmptyClipboard();
                var bytes = (text.Length + 1) * 2;
                var hGlobal = GlobalAlloc(GmemMoveable, (UIntPtr)bytes);
                if (hGlobal == IntPtr.Zero) return;
                var ptr = GlobalLock(hGlobal);
                if (ptr != IntPtr.Zero)
                {
                    try { Marshal.Copy(text.ToCharArray(), 0, ptr, text.Length); Marshal.WriteInt16(ptr, text.Length * 2, 0); }
                    finally { GlobalUnlock(hGlobal); }
                    if (SetClipboardData(CfUnicodeText, hGlobal) == IntPtr.Zero)
                        GlobalFree(hGlobal);
                }
                else
                {
                    GlobalFree(hGlobal);
                }
            }
            finally { CloseClipboard(); }
        }

        private static void RunShutdown(string args)
        {
            if (!OperatingSystem.IsWindows()) return;
            try
            {
                Process.Start(new ProcessStartInfo("shutdown.exe", args)
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                });
            }
            catch { }
        }

        private async Task SetDefaultAudioAsync(ActionContext c)
        {
            var deviceId = c.Get("deviceId");
            if (deviceId.Length == 0)
            {
                _logger.LogWarning("Windows: trocar audio sem dispositivo");
                return;
            }

            var input = c.Get("deviceKind") == "input";
            var alt = c.Get("altDeviceId", None);
            var target = deviceId;
            // Alterna: se o principal ja e o padrao, vai para o outro.
            if (alt != None && alt.Length > 0 && DefaultAudioEndpoint.GetDefault(input) == deviceId)
                target = alt;

            try
            {
                DefaultAudioEndpoint.Set(target);
                _logger.LogInformation("Windows: dispositivo padrao de {Kind} trocado", input ? "entrada" : "saida");
            }
            catch (Exception ex)
            {
                // Id de um dispositivo desconectado cai aqui.
                _logger.LogWarning(ex, "Windows: nao foi possivel trocar o dispositivo padrao");
            }
            await BroadcastAsync();
        }

        /// <summary>Opcoes do campo de dispositivo.</summary>
        public static List<Actions.FieldOption> AudioDevices(bool input, bool optional)
        {
            var list = DefaultAudioEndpoint.List(input)
                .Select(d => new Actions.FieldOption(d.Id, d.Name))
                .ToList();
            if (optional) list.Insert(0, new Actions.FieldOption(None, L.T("Nenhum (só define o de cima)")));
            return list;
        }

        private async Task BroadcastAsync()
        {
            try { await _hub.Clients.All.SendAsync(StateEvent, GetState()); } catch { }
        }

#if WINDOWS
        // ---- IMMNotificationClient: troca feita fora do deck (bandeja do Windows, outro app) ----

        public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
        {
            // O Windows avisa uma vez por papel; agrupa num envio so.
            _debounce?.Dispose();
            _debounce = new System.Threading.Timer(_ => _ = BroadcastAsync(), null, 300, Timeout.Infinite);
        }

        public void OnDeviceStateChanged(string deviceId, DeviceState newState) { }
        public void OnDeviceAdded(string pwstrDeviceId) { }
        public void OnDeviceRemoved(string deviceId) { }
        public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }
#endif

        public void Dispose()
        {
#if WINDOWS
            try { _enumerator?.UnregisterEndpointNotificationCallback(this); } catch { }
            _enumerator?.Dispose();
            _debounce?.Dispose();
#endif
        }

        // ---- Win32 ----

        private static readonly IntPtr HwndBroadcast = new(0xffff);
        private const uint WmSysCommand = 0x0112;
        private static readonly IntPtr ScMonitorPower = new(0xF170);
        private const int SwMaximize = 3, SwMinimize = 6, SwRestore = 9;
        private const uint MonitorDefaultToNearest = 2;
        private const uint CfUnicodeText = 13;
        private const uint GmemMoveable = 0x0002;

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }

        private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, IntPtr lprcMonitor, IntPtr dwData);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool LockWorkStation();

        [DllImport("powrprof.dll", SetLastError = true)]
        private static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam,
            uint flags, uint timeout, out IntPtr result);

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll")]
        private static extern uint GetPixel(IntPtr hdc, int nXPos, int nYPos);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        [DllImport("user32.dll")]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        [DllImport("user32.dll")]
        private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        private static extern bool MoveWindow(IntPtr hWnd, int X, int Y, int nWidth, int nHeight, bool bRepaint);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool IsZoomed(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool OpenClipboard(IntPtr hWndNewOwner);

        [DllImport("user32.dll")]
        private static extern bool EmptyClipboard();

        [DllImport("user32.dll")]
        private static extern bool CloseClipboard();

        [DllImport("user32.dll")]
        private static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GlobalLock(IntPtr hMem);

        [DllImport("kernel32.dll")]
        private static extern bool GlobalUnlock(IntPtr hMem);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GlobalFree(IntPtr hMem);
    }
}
