using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using Microsoft.Win32;

namespace DroidDeck.Lib.Tray
{
    /// <summary>
    /// Controlador da bandeja do sistema (independente de WinForms): monta o menu nativo,
    /// coordena autostart (Windows), firewall, conexão USB e atualizações em segundo plano.
    /// </summary>
    public sealed class TrayApp : IDisposable
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string AppRunName = "DroidDeck";
        private const string WebUrl = "http://localhost:4787/";
        private const string PairUrl = "http://localhost:4787/pair";

        private readonly ITrayHost _host;
        private readonly CancellationTokenSource _updateCts = new();
        private bool _usbHooked;
        private bool _downloadingAdb;
        private bool _checkingUpdate;
        private string? _pendingUpdateVersion;

        public TrayApp(ITrayHost host)
        {
            _host = host;
            _host.Activated += () => OpenUrl(WebUrl);
            _host.MenuOpening += RebuildMenu;
        }

        /// <summary>Inicializa o menu, autostart pós-instalação, checagem de updates e entra no loop.</summary>
        public void Run(CancellationToken cancellationToken)
        {
            RebuildMenu();

            Program.Updater.UpdateReady += OnUpdateReady;
            Program.Updater.StartBackgroundChecks(_updateCts.Token);

            // Dispara o aviso de boas-vindas e o setup inicial logo após o loop subir.
            _ = System.Threading.Tasks.Task.Run(async () =>
            {
                await System.Threading.Tasks.Task.Delay(600, cancellationToken).ConfigureAwait(false);
                _host.ShowNotification("DroidDeck", L.Ui("Rodando na bandeja — servidor em {url}", ("url", WebUrl)));
                if (Program.FirstRunAfterInstall)
                    FirstRunSetup();
            }, cancellationToken);

            _host.Run(cancellationToken);
        }

        private void RebuildMenu()
        {
            if (UsbBridge.Instance is { } usb && !_usbHooked)
            {
                usb.Changed += RebuildMenu;
                _usbHooked = true;
            }

            var items = new List<TrayMenuItem>
            {
                new() { Label = L.Ui("Abrir no navegador"), OnClick = () => OpenUrl(WebUrl) },
                new() { Label = L.Ui("Parear dispositivo (QR)…"), OnClick = () => OpenUrl(PairUrl) },
                TrayMenuItem.Separator(),
            };

            if (PlatformInfo.IsWindows)
            {
                var autoStart = IsAutoStartEnabled();
                items.Add(new TrayMenuItem
                {
                    Label = L.Ui("Iniciar com o Windows"),
                    Checked = autoStart,
                    OnClick = () =>
                    {
                        SetAutoStart(!autoStart);
                        RebuildMenu();
                    },
                });
                items.Add(new TrayMenuItem
                {
                    Label = L.Ui("Liberar no firewall (rede local)"),
                    Checked = FirewallSetup.RulesExist(),
                    OnClick = AllowFirewall,
                });
                items.Add(new TrayMenuItem
                {
                    Label = L.Ui("Câmera virtual (DroidDeck Camera)"),
                    Checked = Webcam.VirtualCameraManager.IsAnyInstalled(),
                    OnClick = ToggleVirtualCamera,
                });
            }

            items.Add(new TrayMenuItem
            {
                Label = _downloadingAdb ? L.Ui("Baixando o adb…") : UsbLabel(),
                Enabled = !_downloadingAdb,
                Checked = UsbBridge.Enabled,
                OnClick = ToggleUsb,
            });

            items.Add(TrayMenuItem.Separator());

            var version = Program.Updater.CurrentVersion;
            items.Add(new TrayMenuItem
            {
                Label = version != null
                    ? $"DroidDeck v{version}"
                    : L.Ui("DroidDeck v{version} (sem instalador)", ("version", AppUpdater.AssemblyVersion)),
                Enabled = false,
            });
            items.Add(new TrayMenuItem
            {
                Label = UpdateLabel(),
                Enabled = !_checkingUpdate,
                OnClick = OnUpdateClick,
            });

            items.Add(TrayMenuItem.Separator());
            items.Add(new TrayMenuItem
            {
                Label = L.Ui("Encerrar"),
                OnClick = () => _host.RequestExit(),
            });

            _host.SetMenu(items);
        }

        private string UsbLabel()
        {
            var count = UsbBridge.Instance?.Devices.Count ?? 0;
            return !UsbBridge.Enabled ? L.Ui("Conexão USB (cabo)")
                : count == 0 ? L.Ui("Conexão USB (cabo): aguardando celular")
                : count == 1 ? L.Ui("Conexão USB (cabo): 1 celular conectado")
                : L.Ui("Conexão USB (cabo): {n} celulares conectados", ("n", count));
        }

        private string UpdateLabel()
        {
            if (_checkingUpdate) return L.Ui("Procurando atualização…");
            if (_pendingUpdateVersion != null) return L.Ui("Reiniciar para atualizar (v{version})", ("version", _pendingUpdateVersion));
            return Program.Updater.IsInstalled
                ? L.Ui("Procurar atualização")
                : L.Ui("Baixar versão mais recente…");
        }

        private void FirstRunSetup()
        {
            if (!PlatformInfo.IsWindows) return;
            SetAutoStart(true);
            RebuildMenu();

            if (FirewallSetup.RulesExist()) return;
            var allow = _host.AskYesNo("DroidDeck",
                L.Ui("Para o celular encontrar e conectar no DroidDeck, o Firewall do Windows precisa liberar as portas {tcp} (TCP) e {udp} (UDP), só para a sua rede local.\n\nLiberar agora? O Windows vai pedir permissão de administrador.",
                    ("tcp", PairingInfo.Port), ("udp", FirewallSetup.DiscoveryPort)));
            if (allow) AllowFirewall();
        }

        private void AllowFirewall()
        {
            if (FirewallSetup.AddRules())
                _host.ShowNotification("DroidDeck", L.Ui("Firewall liberado para a rede local."));
            else
                _host.ShowNotification("DroidDeck",
                    L.Ui("O firewall não foi alterado. Você pode tentar de novo pelo menu da bandeja."), isWarning: true);
            RebuildMenu();
        }

        private void ToggleVirtualCamera()
        {
            var mgr = Webcam.VirtualCameraManager.Instance;
            if (mgr == null) return;
            if (Webcam.VirtualCameraManager.IsAnyInstalled())
            {
                var remove = _host.AskYesNo("DroidDeck",
                    L.Ui("Remover o dispositivo de câmera virtual \"DroidDeck Camera\" do Windows? O Windows vai pedir permissão de administrador."));
                if (!remove) return;
                if (mgr.Uninstall())
                    _host.ShowNotification("DroidDeck", L.Ui("Câmera virtual removida."));
                else
                    _host.ShowNotification("DroidDeck", L.Ui("Não foi possível remover a câmera virtual."), isWarning: true);
            }
            else
            {
                var (ok, error) = mgr.Install();
                if (ok)
                    _host.ShowNotification("DroidDeck", L.Ui("Câmera virtual \"DroidDeck Camera\" pronta para uso."));
                else
                    _host.ShowNotification("DroidDeck", error ?? L.Ui("Não foi possível instalar a câmera virtual."), isWarning: true);
            }
            RebuildMenu();
        }

        private async void ToggleUsb()
        {
            if (UsbBridge.Enabled)
            {
                UsbBridge.Enabled = false;
                RebuildMenu();
                return;
            }
            if (UsbBridge.FindAdb() == null)
            {
                var download = _host.AskYesNo(
                    L.Ui("DroidDeck — Conexão USB"),
                    L.Ui("Para conectar pelo cabo, o DroidDeck usa o adb, a ferramenta oficial do Google para falar com celulares Android (uns 7 MB).\n\nBaixar agora do site do Google?\n\nNo celular, ligue a \"Depuração USB\" nas opções do desenvolvedor."));
                if (!download) return;
                _downloadingAdb = true;
                RebuildMenu();
                try
                {
                    await UsbBridge.DownloadAdbAsync();
                }
                catch (Exception ex)
                {
                    Log.Error($"Falha ao baixar o adb: {ex.Message}");
                    _host.ShowNotification("DroidDeck",
                        L.Ui("Não foi possível baixar o adb. Tente de novo mais tarde."), isWarning: true);
                    _downloadingAdb = false;
                    RebuildMenu();
                    return;
                }
                _downloadingAdb = false;
            }
            UsbBridge.Enabled = true;
            RebuildMenu();
            _host.ShowNotification("DroidDeck",
                L.Ui("Conexão USB ligada. Ligue a depuração USB no celular e aceite o aviso que aparecer nele."));
        }

        private void OnUpdateReady(string version)
        {
            _pendingUpdateVersion = version;
            RebuildMenu();
            _host.ShowNotification("DroidDeck",
                L.Ui("A versão {version} foi baixada e entra na próxima vez que o DroidDeck abrir. Para atualizar agora, use o menu da bandeja.", ("version", version)));
        }

        private async void OnUpdateClick()
        {
            var updater = Program.Updater;
            if (!updater.IsInstalled)
            {
                OpenUrl(AppUpdater.RepoUrl + "/releases/latest");
                return;
            }
            if (updater.PendingVersion != null)
            {
                updater.ApplyAndRestart();
                return;
            }

            _checkingUpdate = true;
            RebuildMenu();
            var version = await updater.CheckAndDownloadAsync();
            _checkingUpdate = false;
            if (version != null)
            {
                _pendingUpdateVersion = version;
            }
            else
            {
                _host.ShowNotification("DroidDeck",
                    L.Ui("Você está na versão mais recente ({version}).", ("version", updater.CurrentVersion ?? "")));
            }
            RebuildMenu();
        }

        public static void OpenUrl(string url)
        {
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch { }
        }

        // ---- Autostart no Windows (HKCU\...\Run) ----

        public static bool IsAutoStartEnabled()
        {
            if (!OperatingSystem.IsWindows()) return false;
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey, false);
                return key?.GetValue(AppRunName) is string s && !string.IsNullOrWhiteSpace(s);
            }
            catch { return false; }
        }

        public static void SetAutoStart(bool enabled)
        {
            if (!OperatingSystem.IsWindows()) return;
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey, true);
                if (key == null) return;
                if (enabled)
                {
                    var exe = Environment.ProcessPath;
                    if (!string.IsNullOrEmpty(exe))
                        key.SetValue(AppRunName, $"\"{exe}\"");
                }
                else
                {
                    key.DeleteValue(AppRunName, false);
                }
            }
            catch { }
        }

        /// <summary>Remove a entrada de autostart durante a desinstalação do Velopack, só se apontar pra nós.</summary>
        public static void RemoveAutoStartIfOurs()
        {
            if (!OperatingSystem.IsWindows()) return;
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey, true);
                if (key?.GetValue(AppRunName) is string val &&
                    val.Contains("DroidDeck", StringComparison.OrdinalIgnoreCase))
                {
                    key.DeleteValue(AppRunName, false);
                }
            }
            catch { }
        }

        public void Dispose()
        {
            Program.Updater.UpdateReady -= OnUpdateReady;
            if (UsbBridge.Instance is { } usb && _usbHooked)
                usb.Changed -= RebuildMenu;
            try { _updateCts.Cancel(); } catch { }
            _updateCts.Dispose();
            _host.Dispose();
        }
    }
}
