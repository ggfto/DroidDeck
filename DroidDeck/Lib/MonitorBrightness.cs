using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
#if WINDOWS
using System.Management;
#endif
using System.Runtime.InteropServices;

namespace DroidDeck.Lib
{
    public sealed record MonitorInfo(int Index, string Name, int? Brightness);

    /// <summary>
    /// Controle de monitores via DDC/CI (dxva2.dll) e WMI (tela de notebook): brilho
    /// individual ou global (0 a 100), ajuste relativo e troca de entrada de video
    /// (VCP 0x60: HDMI, DisplayPort, USB-C, DVI, VGA).
    /// </summary>
    public static class MonitorBrightness
    {
        public const byte VcpInputSelect = 0x60;

        /// <summary>Lista os monitores fisicos encontrados via DDC/CI (indice 0..N-1).</summary>
        public static List<MonitorInfo> List()
        {
            var result = new List<MonitorInfo>();
            if (!OperatingSystem.IsWindows()) return result;

            var idx = 0;
            ForEachPhysical((pm) =>
            {
                int? pct = null;
                if (GetMonitorBrightness(pm.Handle, out var min, out var cur, out var max) && max > min)
                    pct = (int)Math.Round((cur - min) * 100.0 / (max - min));
                var desc = string.IsNullOrWhiteSpace(pm.Description)
                    ? $"Monitor {idx + 1}"
                    : $"{idx + 1}. {pm.Description.Trim()}";
                result.Add(new MonitorInfo(idx, desc, pct));
                idx++;
            });
            return result;
        }

        /// <summary>Brilho atual (de um monitor ou media dos que respondem), ou null se nenhum responde.</summary>
        public static int? Get(int? monitorIndex = null)
        {
            if (!OperatingSystem.IsWindows()) return null;
            var values = new List<int>();
            var idx = 0;
            ForEachPhysical((pm) =>
            {
                var currentIdx = idx++;
                if (monitorIndex.HasValue && currentIdx != monitorIndex.Value) return;
                if (GetMonitorBrightness(pm.Handle, out var min, out var cur, out var max) && max > min)
                    values.Add((int)Math.Round((cur - min) * 100.0 / (max - min)));
            });
            if (!monitorIndex.HasValue)
            {
                var wmi = GetWmi();
                if (wmi.HasValue) values.Add(wmi.Value);
            }
            return values.Count == 0 ? null : (int)Math.Round(values.Average());
        }

        /// <summary>Muda o brilho (todos os monitores ou um indice especifico). False se nenhum aceitou.</summary>
        public static bool Set(int percent, int? monitorIndex = null)
        {
            if (!OperatingSystem.IsWindows()) return false;
            percent = Math.Clamp(percent, 0, 100);
            var any = false;
            var idx = 0;
            ForEachPhysical((pm) =>
            {
                var currentIdx = idx++;
                if (monitorIndex.HasValue && currentIdx != monitorIndex.Value) return;
                if (GetMonitorBrightness(pm.Handle, out var min, out _, out var max) && max >= min)
                {
                    var target = (uint)Math.Round(min + (max - min) * percent / 100.0);
                    if (SetMonitorBrightness(pm.Handle, target)) any = true;
                }
            });
            if (!monitorIndex.HasValue && SetWmi(percent)) any = true;
            return any;
        }

        /// <summary>Ajusta o brilho relativamente (+10, -15...). Retorna o novo brilho ou null se falhou.</summary>
        public static int? Adjust(int delta, int? monitorIndex = null)
        {
            var cur = Get(monitorIndex);
            if (!cur.HasValue) return null;
            var next = Math.Clamp(cur.Value + delta, 0, 100);
            return Set(next, monitorIndex) ? next : null;
        }

        /// <summary>Troca a entrada de video do monitor via VCP 0x60 (HDMI, DisplayPort, USB-C...).</summary>
        public static bool SetInputSource(uint vcpValue, int? monitorIndex = null)
        {
            if (!OperatingSystem.IsWindows()) return false;
            var any = false;
            var idx = 0;
            ForEachPhysical((pm) =>
            {
                var currentIdx = idx++;
                if (monitorIndex.HasValue && currentIdx != monitorIndex.Value) return;
                if (SetVCPFeature(pm.Handle, VcpInputSelect, vcpValue)) any = true;
            });
            return any;
        }

        /// <summary>Converte um preset ("hdmi1", "dp1", "usbc"...) ou codigo hex/decimal ("0x11", "17") em codigo VCP 0x60.</summary>
        public static bool TryParseInputCode(string? raw, out uint code)
        {
            code = 0;
            var s = (raw ?? "").Trim().ToLowerInvariant();
            if (s.Length == 0) return false;
            switch (s)
            {
                case "vga": case "vga1": code = 0x01; return true;
                case "dvi": case "dvi1": code = 0x03; return true;
                case "dvi2": code = 0x04; return true;
                case "dp": case "dp1": case "displayport1": code = 0x0F; return true;
                case "dp2": case "displayport2": code = 0x10; return true;
                case "hdmi": case "hdmi1": code = 0x11; return true;
                case "hdmi2": code = 0x12; return true;
                case "hdmi3": code = 0x13; return true;
                case "usbc": case "usb-c": case "typec": code = 0x1B; return true;
            }
            if (s.StartsWith("0x", StringComparison.Ordinal))
                return uint.TryParse(s[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code);
            return uint.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out code);
        }

        /// <summary>Interpreta o parametro "monitor": vazio/"all" -> null (todos); numero -> indice.</summary>
        public static int? ParseMonitorIndex(string? raw)
        {
            var s = (raw ?? "").Trim();
            if (s.Length == 0 || s.Equals("all", StringComparison.OrdinalIgnoreCase)) return null;
            return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var idx) && idx >= 0 ? idx : null;
        }

        // ---- DDC/CI (dxva2) ----

        private static void ForEachPhysical(Action<PhysicalMonitor> action)
        {
            var handles = new List<IntPtr>();
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr hdc, ref Rect r, IntPtr data) =>
            {
                handles.Add(hMon);
                return true;
            }, IntPtr.Zero);

            foreach (var hMon in handles)
            {
                if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out var count) || count == 0) continue;
                var physical = new PhysicalMonitor[count];
                if (!GetPhysicalMonitorsFromHMONITOR(hMon, count, physical)) continue;
                try
                {
                    foreach (var pm in physical)
                        action(pm);
                }
                finally
                {
                    DestroyPhysicalMonitors(count, physical);
                }
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct PhysicalMonitor
        {
            public IntPtr Handle;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        }

        private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, ref Rect rect, IntPtr data);

        [DllImport("user32.dll")]
        private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, out uint count);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, uint count, [Out] PhysicalMonitor[] monitors);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool DestroyPhysicalMonitors(uint count, PhysicalMonitor[] monitors);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool GetMonitorBrightness(IntPtr monitor, out uint min, out uint current, out uint max);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool SetMonitorBrightness(IntPtr monitor, uint brightness);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool SetVCPFeature(IntPtr monitor, byte bVCPCode, uint dwNewValue);

        // ---- WMI (tela interna do notebook) ----

        private static int? GetWmi()
        {
#if WINDOWS
            try
            {
                using var searcher = new ManagementObjectSearcher(@"root\WMI", "SELECT CurrentBrightness FROM WmiMonitorBrightness");
                foreach (ManagementObject o in searcher.Get())
                    using (o) return Convert.ToInt32(o["CurrentBrightness"]);
            }
            catch { }
#endif
            return null;
        }

        private static bool SetWmi(int percent)
        {
#if WINDOWS
            try
            {
                var ok = false;
                using var searcher = new ManagementObjectSearcher(@"root\WMI", "SELECT * FROM WmiMonitorBrightnessMethods");
                foreach (ManagementObject o in searcher.Get())
                {
                    using (o) o.InvokeMethod("WmiSetBrightness", new object[] { 1u, (byte)percent });
                    ok = true;
                }
                return ok;
            }
            catch
            {
                return false;
            }
#else
            return false;
#endif
        }
    }
}
