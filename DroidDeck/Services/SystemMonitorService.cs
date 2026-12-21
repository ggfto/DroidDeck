using DroidDeck.Hubs;
using DroidDeck.Models;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
#if WINDOWS
using Windows.Devices.Power;
#endif

namespace DroidDeck.Services
{
    public class SystemMonitorService : BackgroundService
    {
        private readonly ILogger<SystemMonitorService> _logger;
        private readonly IHubContext<DeckHub> _hubContext;
        private readonly IMediaControl _media;
#if WINDOWS
        private PerformanceCounter? _cpuCounter;
#endif

        // Estado para throughput de rede (deltas por segundo).
        private long _lastSent;
        private long _lastRecv;
        private DateTime _lastNetTime = DateTime.UtcNow;

#if WINDOWS
        // Counters de GPU (uso) por instância de engine 3D; cacheados entre ticks.
        private readonly Dictionary<string, PerformanceCounter> _gpuCounters = new();
        // A enumeração de instâncias ("GetInstanceNames") é cara e aloca uma string por
        // engine de GPU a cada chamada. Só rescaneia a cada N ticks; entre eles, só lê os
        // counters já cacheados (evita pressão de GC constante no loop de 1s).
        private int _gpuTick = 0;
        private const int GpuRescanEveryTicks = 30;
#endif

        // Espaço em disco muda devagar: lê a cada 30 s e repete o último nos outros ticks.
        private const int DiskEveryTicks = 30;
        private List<DiskStat>? _disks;

        // Históricos pro desenho das barras no app: uma amostra por tick (1 s), máx. 60 cada.
        // Só andam com cliente conectado — sem cliente o loop sai antes e não computa nada.
        internal const int HistoryMaxSamples = 60;
        private readonly List<double> _cpuHistory = new();
        private readonly List<double> _gpuHistory = new();
        private readonly List<double> _ramHistory = new();
        private readonly List<double> _netDownHistory = new();
        private readonly List<double> _netUpHistory = new();

        // Ping pro gateway a cada 5 ticks (5 s): ICMP a cada segundo era exagero e o
        // instante atual vale entre uma tentativa e outra.
        private const int PingEveryTicks = 5;
        private const int PingTimeoutMs = 800;
        private readonly Ping _ping = new();
        private double? _pingMs;

        // A bateria muda devagar: amostra a cada 10 ticks (o WinRT aloca a cada leitura).
        private const int BatteryEveryTicks = 10;
        private float? _batteryPercent;
        private bool? _batteryCharging;

        public SystemMonitorService(ILogger<SystemMonitorService> logger, IHubContext<DeckHub> hubContext, IMediaControl media)
        {
            _logger = logger;
            _hubContext = hubContext;
            _media = media;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            // Rede, disco e ping são portáveis e rodam em qualquer sistema; o que é
            // contador do Windows (CPU/GPU/RAM) fica guardado onde é usado.
#if WINDOWS
            try
            {
                if (OperatingSystem.IsWindows())
                {
                    try
                    {
                        _cpuCounter = new PerformanceCounter("Processor", "% Processor Time", "_Total");
                    }
                    catch
                    {
                        // Fallback for PT-BR
                        try { _cpuCounter = new PerformanceCounter("Processador", "% tempo de processador", "_Total"); }
                        catch (Exception ex) { _logger.LogError(ex, "Failed to init CPU Counter"); }
                    }

                    if (_cpuCounter != null) _cpuCounter.NextValue();
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Fatal Error initializing Monitors");
                return;
            }
#endif

            int tick = 0;
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    // Sem clientes ouvindo, não computa nem transmite nada — evita o poll
                    // de mídia WinRT (caro) e as alocações de rede/GPU 24/7 com o app ocioso.
                    if (DeckHub.ConnectedCount <= 0)
                    {
                        await Task.Delay(1000, stoppingToken);
                        continue;
                    }

#if WINDOWS
                    var cpu = _cpuCounter?.NextValue() ?? 0;
#else
                    var cpu = 0f;
#endif

                    // RAM: GlobalMemoryStatusEx no Windows; /proc/meminfo no Linux.
                    float ramTotal = 0, ramAvailable = 0, ramLoad = 0;
                    if (OperatingSystem.IsWindows())
                    {
                        var mem = new MEMORYSTATUSEX();
                        if (GlobalMemoryStatusEx(mem))
                        {
                            ramTotal = mem.ullTotalPhys / (1024f * 1024f); // MB
                            ramAvailable = mem.ullAvailPhys / (1024f * 1024f); // MB
                            ramLoad = mem.dwMemoryLoad; // % usada (0-100)
                        }
                    }
                    else if (OperatingSystem.IsLinux())
                    {
                        (ramTotal, ramAvailable) = SampleLinuxMemory();
                        ramLoad = ramTotal > 0 ? (ramTotal - ramAvailable) / ramTotal * 100f : 0;
                    }

                    var (netUp, netDown) = SampleNetwork();
                    var gpu = SampleGpu();

                    // Uma amostra por tick em cada histórico (o PushHistory corta no máx. 60).
                    PushHistory(_cpuHistory, cpu);
                    PushHistory(_gpuHistory, gpu);
                    PushHistory(_ramHistory, ramLoad);
                    PushHistory(_netDownHistory, netDown);
                    PushHistory(_netUpHistory, netUp);

                    if (tick % PingEveryTicks == 0)
                        _pingMs = SamplePing();

                    if (tick % BatteryEveryTicks == 0)
                        SampleBattery();

                    var stats = new SystemStats
                    {
                        CpuUsage = (float)Math.Round(cpu, 1),
                        RamTotal = ramTotal,
                        RamAvailable = ramAvailable,
                        RamUsage = ramLoad,
                        NetUpKBps = netUp,
                        NetDownKBps = netDown,
                        GpuUsage = gpu,
                        PingMs = _pingMs,
                        BatteryPercent = _batteryPercent,
                        BatteryCharging = _batteryCharging,
                        // Cópia: a lista viva continua andando nos próximos ticks, e o
                        // envio deste stats não pode ver a lista mudar no meio.
                        CpuHistory = _cpuHistory.ToList(),
                        GpuHistory = _gpuHistory.ToList(),
                        RamHistory = _ramHistory.ToList(),
                        NetDownHistory = _netDownHistory.ToList(),
                        NetUpHistory = _netUpHistory.ToList(),
                        Disks = tick % DiskEveryTicks == 0 || _disks == null ? (_disks = SampleDisks()) : _disks,
                    };

                    // Broadcast to clients listening on "ReceiveSystemStats"
                    await _hubContext.Clients.All.SendAsync("ReceiveSystemStats", stats, cancellationToken: stoppingToken);

                    // Estado de reprodução de mídia (pra botões play/pause refletirem).
                    // A cada 3s: o acesso WinRT (RequestAsync) é caro; 1s era exagero.
                    if (tick % 3 == 0)
                    {
                        try
                        {
                            var playing = await _media.IsAnythingPlayingAsync();
                            await _hubContext.Clients.All.SendAsync("ReceiveMediaStatus",
                                new { playing }, cancellationToken: stoppingToken);
                        }
                        catch { }
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error broadcasting system stats");
                }

                tick++;
                await Task.Delay(1000, stoppingToken);
            }

#if WINDOWS
            // Libera os PerformanceCounter ao encerrar o serviço.
            try { _cpuCounter?.Dispose(); } catch { }
            foreach (var c in _gpuCounters.Values) { try { c.Dispose(); } catch { } }
            _gpuCounters.Clear();
#endif
            try { _ping.Dispose(); } catch { }
        }

        /// <summary>Total/disponível de RAM (MB) do /proc/meminfo, no Linux.</summary>
        private static (float totalMb, float availableMb) SampleLinuxMemory()
        {
            float total = 0, available = 0;
            try
            {
                foreach (var line in File.ReadLines("/proc/meminfo"))
                {
                    // "MemTotal:        16384256 kB"
                    var parts = line.Split(':', 2);
                    if (parts.Length != 2) continue;
                    if (!long.TryParse(parts[1].Trim().Split(' ')[0], out var kb)) continue;
                    if (parts[0] == "MemTotal") total = kb / 1024f;
                    else if (parts[0] == "MemAvailable") available = kb / 1024f;
                }
            }
            catch { }
            return (total, available);
        }

        /// <summary>Carga/carregando da bateria agregada (notebook); sem bateria vira null.</summary>
        private void SampleBattery()
        {
#if WINDOWS
            try
            {
                if (!OperatingSystem.IsWindows()) { _batteryPercent = null; _batteryCharging = null; return; }
                var report = Battery.AggregateBattery.GetReport();
                var full = report.FullChargeCapacityInMilliwattHours;
                var left = report.RemainingCapacityInMilliwattHours;
                if (full is > 0 && left is >= 0)
                {
                    _batteryPercent = (float)Math.Round(left.Value * 100.0 / full.Value);
                    _batteryCharging = report.ChargeRateInMilliwatts > 0;
                }
                else { _batteryPercent = null; _batteryCharging = null; }
            }
            catch { _batteryPercent = null; _batteryCharging = null; }
#else
            _batteryPercent = null;
            _batteryCharging = null;
#endif
        }

        /// <summary>Acrescenta uma amostra ao histórico e descarta as mais antigas além do máx. 60.</summary>
        internal static void PushHistory(List<double> history, double value)
        {
            history.Add(value);
            if (history.Count > HistoryMaxSamples)
                history.RemoveRange(0, history.Count - HistoryMaxSamples);
        }

        /// <summary>
        /// Ping até o gateway padrão (primeiro endereço que não é loopback); sem gateway,
        /// até o 8.8.8.8. Qualquer falha vira null — sem ping, o app mostra "sem resposta".
        /// </summary>
        private double? SamplePing()
        {
            try
            {
                IPAddress? gateway = null;
                foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.OperationalStatus != OperationalStatus.Up) continue;
                    var gw = nic.GetIPProperties().GatewayAddresses
                        .FirstOrDefault(g => !IPAddress.IsLoopback(g.Address));
                    if (gw != null) { gateway = gw.Address; break; }
                }
                var target = gateway ?? IPAddress.Parse("8.8.8.8");
                var reply = _ping.Send(target, PingTimeoutMs);
                return reply.Status == IPStatus.Success ? reply.RoundtripTime : null;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>Unidades fixas prontas (HD/SSD; pendrive e rede ficam de fora), em ordem de letra.</summary>
        public static List<DiskStat> SampleDisks()
        {
            var list = new List<DiskStat>();
            try
            {
                foreach (var d in System.IO.DriveInfo.GetDrives())
                {
                    try
                    {
                        if (d.DriveType != System.IO.DriveType.Fixed || !d.IsReady || d.TotalSize <= 0) continue;
                        list.Add(new DiskStat
                        {
                            Name = d.Name.TrimEnd('\\'),
                            Label = d.VolumeLabel ?? "",
                            TotalBytes = d.TotalSize,
                            FreeBytes = d.TotalFreeSpace,
                        });
                    }
                    catch { } // unidade que some no meio da leitura
                }
            }
            catch { }
            return list.OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private (float up, float down) SampleNetwork()
        {
            long sent = 0, recv = 0;
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    var s = ni.GetIPv4Statistics();
                    sent += s.BytesSent;
                    recv += s.BytesReceived;
                }
            }
            catch { }

            var now = DateTime.UtcNow;
            var elapsed = (now - _lastNetTime).TotalSeconds;
            float up = 0, down = 0;
            if (_lastSent > 0 && elapsed > 0.1)
            {
                up = (float)Math.Max(0, (sent - _lastSent) / elapsed / 1024.0);   // KB/s
                down = (float)Math.Max(0, (recv - _lastRecv) / elapsed / 1024.0); // KB/s
            }
            _lastSent = sent;
            _lastRecv = recv;
            _lastNetTime = now;
            return (up, down);
        }

        private float SampleGpu()
        {
#if WINDOWS
            if (!OperatingSystem.IsWindows()) return 0; // contadores de GPU são do Windows por enquanto
            try
            {
                // Rescan das instâncias só de tempos em tempos (caro). No 1º tick e a cada N.
                if (_gpuTick++ % GpuRescanEveryTicks == 0)
                {
                    var cat = new PerformanceCounterCategory("GPU Engine");
                    var names = cat.GetInstanceNames()
                        .Where(n => n.EndsWith("engtype_3D"))
                        .ToHashSet();

                    foreach (var n in names)
                    {
                        if (!_gpuCounters.ContainsKey(n))
                        {
                            var c = new PerformanceCounter("GPU Engine", "Utilization Percentage", n, true);
                            try { c.NextValue(); } catch { } // prime: 1ª leitura é 0
                            _gpuCounters[n] = c;
                        }
                    }
                    foreach (var key in _gpuCounters.Keys.Where(k => !names.Contains(k)).ToList())
                    {
                        try { _gpuCounters[key].Dispose(); } catch { }
                        _gpuCounters.Remove(key);
                    }
                }

                float sum = 0;
                foreach (var c in _gpuCounters.Values)
                {
                    try { sum += c.NextValue(); } catch { }
                }
                return Math.Min(sum, 100f);
            }
            catch
            {
                return 0; // GPU Engine indisponível neste sistema
            }
#else
            return 0;
#endif
        }

        [StructLayout(LayoutKind.Sequential)]
        private class MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;

            public MEMORYSTATUSEX()
            {
                dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
            }
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX lpBuffer);
    }
}
