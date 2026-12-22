using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace DroidDeck.Lib.Webcam
{
    /// <summary>
    /// Gerencia o dispositivo de câmera virtual "DroidDeck Camera" no Windows:
    /// - Windows 11 22H2+ (build >= 22000 com mfsensorgroup.dll): Media Foundation Virtual Camera
    ///   (DroidDeckMfCam.dll + MFCreateVirtualCamera) — aparece em todos os apps (incluindo UWP
    ///   Câmera do Windows e Gerenciador de Dispositivos).
    /// - Windows 10 (ou fallback explícito): DirectShow Filter (DroidDeckCam.dll) — aparece em
    ///   OBS ("Dispositivo de Captura de Vídeo"), Discord, Chrome/Edge, Zoom e Teams.
    ///
    /// Ambas as DLLs leem da mesma Shared Memory (%ProgramData%\DroidDeck\Camera\frame.shm).
    /// </summary>
    public sealed class VirtualCameraManager : IHostedService, IDisposable
    {
        public const string DirectShowClsid = "{D4D0EC10-7A1B-4C8F-9E2A-31B5C7F9A001}";
        public const string MediaFoundationClsid = "{D4D0EC10-7A1B-4C8F-9E2A-31B5C7F9A002}";
        public const string FriendlyName = "DroidDeck Camera";

        private readonly ILogger<VirtualCameraManager> _logger;
        private readonly object _lock = new();
        private IntPtr _mfVirtualCam; // IMFVirtualCamera*
        private bool _mfActive;
        private string? _lastError;
        private bool _disposed;

        /// <summary>Instância viva para o menu da bandeja (sobe com o host web).</summary>
        public static VirtualCameraManager? Instance { get; private set; }

        public VirtualCameraManager(ILogger<VirtualCameraManager> logger)
        {
            _logger = logger;
            Instance = this;
        }

        public static string SystemCameraDir
        {
            get
            {
                if (OperatingSystem.IsWindows())
                {
                    var common = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
                    if (!string.IsNullOrWhiteSpace(common))
                        return Path.Combine(common, "DroidDeck", "Camera");
                }
                return Path.Combine(Path.GetTempPath(), "droiddeck-camera");
            }
        }

        public static string BundledCameraDir => Path.Combine(AppContext.BaseDirectory, "Camera");

        public static bool SupportsMediaFoundation =>
            OperatingSystem.IsWindows()
            && Environment.OSVersion.Version.Build >= 22000
            && HasMfCreateVirtualCamera();

        public static string PreferredBackend =>
            !OperatingSystem.IsWindows() ? "none"
            : SupportsMediaFoundation ? "mediafoundation"
            : "directshow";

        public static bool IsMediaFoundationRegistered() => IsClsidRegistered(MediaFoundationClsid);
        public static bool IsDirectShowRegistered() => IsClsidRegistered(DirectShowClsid);
        public static bool IsAnyInstalled() => IsMediaFoundationRegistered() || IsDirectShowRegistered();

        public static bool HasBundledDll(string backend)
        {
            var file = backend == "mediafoundation" ? "DroidDeckMfCam.dll" : "DroidDeckCam.dll";
            return File.Exists(Path.Combine(BundledCameraDir, file));
        }

        public object GetStatus()
        {
            var mfReg = IsMediaFoundationRegistered();
            var dsReg = IsDirectShowRegistered();
            var activeBackend = mfReg ? "mediafoundation" : dsReg ? "directshow" : PreferredBackend;
            return new
            {
                supported = OperatingSystem.IsWindows(),
                preferredBackend = PreferredBackend,
                backend = activeBackend,
                installed = mfReg || dsReg,
                mediaFoundationRegistered = mfReg,
                directShowRegistered = dsReg,
                active = _mfActive || dsReg,
                dllAvailable = HasBundledDll(PreferredBackend),
                error = _lastError,
            };
        }

        public Task StartAsync(CancellationToken cancellationToken)
        {
            // Se a DLL Media Foundation já estiver registrada no Windows 11, ativa a câmera virtual
            // automaticamente para a sessão atual do DroidDeck.
            if (SupportsMediaFoundation && IsMediaFoundationRegistered())
            {
                TryStartMediaFoundation();
            }
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            StopMediaFoundation();
            return Task.CompletedTask;
        }

        /// <summary>
        /// Instala (copia para %ProgramData%\DroidDeck\Camera com ACL de leitura para FrameServer
        /// e AppContainer + registra COM com elevação única) e ativa a câmera virtual.
        /// </summary>
        public (bool Ok, string? Error) Install(string? requestedBackend = null)
        {
            if (!OperatingSystem.IsWindows())
                return (false, L.Ui("Câmera virtual só está disponível no Windows."));

            var backend = (requestedBackend ?? "auto").ToLowerInvariant() switch
            {
                "mediafoundation" or "mf" => SupportsMediaFoundation ? "mediafoundation" : "directshow",
                "directshow" or "ds" => "directshow",
                _ => PreferredBackend,
            };

            var dllName = backend == "mediafoundation" ? "DroidDeckMfCam.dll" : "DroidDeckCam.dll";
            var otherDllName = backend == "mediafoundation" ? "DroidDeckCam.dll" : "DroidDeckMfCam.dll";
            var srcDll = Path.Combine(BundledCameraDir, dllName);
            if (!File.Exists(srcDll))
                return (false, L.Ui("Arquivo {dll} não encontrado ao lado do DroidDeck.", ("dll", dllName)));

            StopMediaFoundation();

            var dstDir = SystemCameraDir;
            var dstDll = Path.Combine(dstDir, dllName);
            var otherDstDll = Path.Combine(dstDir, otherDllName);

            // Um único prompt UAC via script .cmd temporário (evita quebra de aspas do cmd.exe /c
            // e usa SIDs universais no icacls para funcionar em qualquer idioma do Windows).
            var lines = new[]
            {
                $"if not exist \"{dstDir}\" mkdir \"{dstDir}\"",
                $"icacls \"{dstDir}\" /grant \"*S-1-15-2-1:(OI)(CI)(RX)\" /grant \"*S-1-5-19:(OI)(CI)(RX)\" /grant \"*S-1-5-32-545:(OI)(CI)(RX)\"",
                $"if exist \"{otherDstDll}\" regsvr32 /s /u \"{otherDstDll}\"",
                $"copy /y \"{srcDll}\" \"{dstDll}\"",
                "if errorlevel 1 exit /b 10",
                $"regsvr32 /s \"{dstDll}\"",
                "if errorlevel 1 exit /b 20",
                "exit /b 0",
            };

            var (ok, exitCode, log) = RunElevatedScript(lines);
            if (!ok)
            {
                _lastError = exitCode == -1
                    ? L.Ui("Permissão negada ao registrar a câmera virtual.")
                    : (L.Ui("Falha ao registrar a câmera virtual (código {code}).", ("code", exitCode)) + " " + log).Trim();
                _logger.LogWarning("VirtualCamera Install falhou (code={Code}): {Log}", exitCode, log);
                return (false, _lastError);
            }

            var registered = backend == "mediafoundation" ? IsMediaFoundationRegistered() : IsDirectShowRegistered();
            if (!registered)
            {
                _lastError = L.Ui("O registro da câmera virtual não foi concluído.");
                return (false, _lastError);
            }

            if (backend == "mediafoundation")
            {
                if (!TryStartMediaFoundation())
                    return (false, _lastError ?? L.Ui("Falha ao iniciar a câmera virtual Media Foundation."));
            }

            _lastError = null;
            return (true, null);
        }

        /// <summary>Desativa e remove o registro de ambas as DLLs de câmera virtual.</summary>
        public bool Uninstall()
        {
            if (!OperatingSystem.IsWindows()) return false;
            StopMediaFoundation();

            var dstDir = SystemCameraDir;
            var mfDll = Path.Combine(dstDir, "DroidDeckMfCam.dll");
            var dsDll = Path.Combine(dstDir, "DroidDeckCam.dll");

            var lines = new[]
            {
                $"if exist \"{mfDll}\" regsvr32 /s /u \"{mfDll}\"",
                $"if exist \"{dsDll}\" regsvr32 /s /u \"{dsDll}\"",
                "exit /b 0",
            };

            var (ok, _, _) = RunElevatedScript(lines);
            return ok && !IsAnyInstalled();
        }

        // ---- Windows 11 MFCreateVirtualCamera (carregado dinamicamente de mfsensorgroup.dll) ----

        public bool TryStartMediaFoundation()
        {
            if (!SupportsMediaFoundation) return false;
            lock (_lock)
            {
                if (_mfActive && _mfVirtualCam != IntPtr.Zero) return true;
                try
                {
                    if (!NativeLibrary.TryLoad("mfsensorgroup.dll", out var lib))
                    {
                        _lastError = "mfsensorgroup.dll indisponível.";
                        return false;
                    }
                    if (!NativeLibrary.TryGetExport(lib, "MFCreateVirtualCamera", out var fnPtr))
                    {
                        _lastError = "MFCreateVirtualCamera não encontrada.";
                        return false;
                    }

                    var create = Marshal.GetDelegateForFunctionPointer<MFCreateVirtualCameraDelegate>(fnPtr);
                    // Type=0 (SoftwareCameraSource), Lifetime=0 (Session), Access=0 (CurrentUser)
                    int hr = create(0, 0, 0, FriendlyName, MediaFoundationClsid, IntPtr.Zero, 0, out var vcam);
                    if (hr < 0 || vcam == IntPtr.Zero)
                    {
                        _lastError = $"MFCreateVirtualCamera falhou (0x{hr:X8}).";
                        _logger.LogWarning("VirtualCamera: {Error}", _lastError);
                        return false;
                    }

                    // IMFVirtualCamera::Start está no slot 36 da vtable (IUnknown[3] + IMFAttributes[30] + 3).
                    var startFn = GetVtableDelegate<MfStartDelegate>(vcam, 36);
                    hr = startFn(vcam, IntPtr.Zero);
                    if (hr < 0)
                    {
                        _lastError = $"IMFVirtualCamera.Start falhou (0x{hr:X8}).";
                        _logger.LogWarning("VirtualCamera: {Error}", _lastError);
                        ReleaseCom(vcam);
                        return false;
                    }

                    _mfVirtualCam = vcam;
                    _mfActive = true;
                    _lastError = null;
                    _logger.LogInformation("Câmera virtual Media Foundation iniciada ({Name})", FriendlyName);
                    return true;
                }
                catch (Exception ex)
                {
                    _lastError = ex.Message;
                    _logger.LogWarning(ex, "Falha ao iniciar câmera virtual Media Foundation");
                    return false;
                }
            }
        }

        public void StopMediaFoundation()
        {
            lock (_lock)
            {
                if (_mfVirtualCam == IntPtr.Zero) return;
                try
                {
                    var stopFn = GetVtableDelegate<MfVoidCallDelegate>(_mfVirtualCam, 37);     // Stop
                    var shutdownFn = GetVtableDelegate<MfVoidCallDelegate>(_mfVirtualCam, 43); // Shutdown
                    stopFn(_mfVirtualCam);
                    shutdownFn(_mfVirtualCam);
                }
                catch { }
                finally
                {
                    ReleaseCom(_mfVirtualCam);
                    _mfVirtualCam = IntPtr.Zero;
                    _mfActive = false;
                }
            }
        }

        private static T GetVtableDelegate<T>(IntPtr comPtr, int slot) where T : Delegate
        {
            var vtable = Marshal.ReadIntPtr(comPtr);
            var fnPtr = Marshal.ReadIntPtr(vtable, slot * IntPtr.Size);
            return Marshal.GetDelegateForFunctionPointer<T>(fnPtr);
        }

        private static void ReleaseCom(IntPtr comPtr)
        {
            if (comPtr == IntPtr.Zero) return;
            try { Marshal.Release(comPtr); } catch { }
        }

        private static bool HasMfCreateVirtualCamera()
        {
            try
            {
                if (!NativeLibrary.TryLoad("mfsensorgroup.dll", out var lib)) return false;
                return NativeLibrary.TryGetExport(lib, "MFCreateVirtualCamera", out _);
            }
            catch { return false; }
        }

        private static bool IsClsidRegistered(string clsid)
        {
            if (!OperatingSystem.IsWindows()) return false;
            try
            {
                using var key = Registry.ClassesRoot.OpenSubKey($@"CLSID\{clsid}\InprocServer32");
                var path = key?.GetValue(null) as string;
                return !string.IsNullOrWhiteSpace(path) && File.Exists(path);
            }
            catch { return false; }
        }

        private static (bool Ok, int ExitCode, string Log) RunElevatedScript(string[] commands)
        {
            var id = Guid.NewGuid().ToString("N");
            var scriptPath = Path.Combine(Path.GetTempPath(), $"droiddeck-vcam-{id}.cmd");
            var logPath = Path.Combine(Path.GetTempPath(), $"droiddeck-vcam-{id}.log");
            try
            {
                using (var sw = new StreamWriter(scriptPath, false, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
                {
                    sw.WriteLine("@echo off");
                    sw.WriteLine("chcp 65001 >nul");
                    sw.WriteLine($"call :main > \"{logPath}\" 2>&1");
                    sw.WriteLine("exit /b %errorlevel%");
                    sw.WriteLine(":main");
                    foreach (var line in commands)
                        sw.WriteLine(line);
                }

                using var p = Process.Start(new ProcessStartInfo(scriptPath)
                {
                    Verb = "runas",
                    UseShellExecute = true,
                    WindowStyle = ProcessWindowStyle.Hidden,
                });
                if (p == null) return (false, -1, "");
                p.WaitForExit();
                var log = File.Exists(logPath) ? File.ReadAllText(logPath).Trim() : "";
                return (p.ExitCode == 0, p.ExitCode, log);
            }
            catch (Exception ex)
            {
                return (false, -1, ex.Message);
            }
            finally
            {
                try { if (File.Exists(scriptPath)) File.Delete(scriptPath); } catch { }
                try { if (File.Exists(logPath)) File.Delete(logPath); } catch { }
            }
        }

        [UnmanagedFunctionPointer(CallingConvention.StdCall, CharSet = CharSet.Unicode)]
        private delegate int MFCreateVirtualCameraDelegate(
            int type,
            int lifetime,
            int access,
            [MarshalAs(UnmanagedType.LPWStr)] string friendlyName,
            [MarshalAs(UnmanagedType.LPWStr)] string sourceId,
            IntPtr categories,
            uint categoryCount,
            out IntPtr virtualCamera);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int MfStartDelegate(IntPtr self, IntPtr asyncCallback);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int MfVoidCallDelegate(IntPtr self);

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            StopMediaFoundation();
        }
    }
}
