using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Extensions.Logging;

namespace DroidDeck.Lib.Tray
{
    /// <summary>
    /// Bandeja nativa do Windows usando Win32 puro (Shell_NotifyIconW + CreatePopupMenu +
    /// TrackPopupMenuEx) — sem dependência de System.Windows.Forms.
    /// </summary>
    public sealed class WindowsTrayHost : ITrayHost
    {
        private const uint WM_DESTROY = 0x0002;
        private const uint WM_CLOSE = 0x0010;
        private const uint WM_USER = 0x0400;
        private const uint WM_TRAYICON = WM_USER + 1;
        private const uint WM_LBUTTONDBLCLK = 0x0203;
        private const uint WM_RBUTTONUP = 0x0205;
        private const uint WM_CONTEXTMENU = 0x007B;

        private const uint NIM_ADD = 0x00000000;
        private const uint NIM_MODIFY = 0x00000001;
        private const uint NIM_DELETE = 0x00000002;

        private const uint NIF_MESSAGE = 0x00000001;
        private const uint NIF_ICON = 0x00000002;
        private const uint NIF_TIP = 0x00000004;
        private const uint NIF_INFO = 0x00000010;

        private const uint NIIF_INFO = 0x00000001;
        private const uint NIIF_WARNING = 0x00000002;

        private const uint IMAGE_ICON = 1;
        private const uint LR_LOADFROMFILE = 0x0010;
        private const uint LR_DEFAULTSIZE = 0x0040;

        private const uint MF_STRING = 0x00000000;
        private const uint MF_GRAYED = 0x00000001;
        private const uint MF_CHECKED = 0x00000008;
        private const uint MF_SEPARATOR = 0x00000800;

        private const uint TPM_RIGHTBUTTON = 0x0002;
        private const uint TPM_RETURNCMD = 0x0100;
        private const uint TPM_NONOTIFY = 0x0080;

        private const uint MB_YESNO = 0x00000004;
        private const uint MB_ICONQUESTION = 0x00000020;
        private const int IDYES = 6;

        private readonly ILogger _logger;
        private readonly string _iconPath;
        private readonly object _sync = new();
        private IReadOnlyList<TrayMenuItem> _menuItems = Array.Empty<TrayMenuItem>();
        private string _tooltip;

        private IntPtr _hwnd;
        private IntPtr _hIcon;
        private bool _ownsIcon;
        private bool _iconAdded;
        private uint _taskbarCreatedMsg;
        private WndProcDelegate? _wndProc;
        private bool _disposed;

        public event Action? Activated;
        public event Action? MenuOpening;

        public WindowsTrayHost(ILogger logger, string tooltip, string iconPath)
        {
            _logger = logger;
            _tooltip = tooltip;
            _iconPath = iconPath;
        }

        public void SetMenu(IReadOnlyList<TrayMenuItem> items)
        {
            lock (_sync) _menuItems = items;
        }

        public void SetTooltip(string text)
        {
            _tooltip = text;
            if (_hwnd != IntPtr.Zero && _iconAdded)
                ModifyIcon(NIF_TIP);
        }

        public void ShowNotification(string title, string message, bool isWarning = false)
        {
            if (_hwnd == IntPtr.Zero || !_iconAdded) return;
            var nid = CreateBaseNid();
            nid.uFlags = NIF_INFO;
            nid.szInfoTitle = Truncate(title, 63);
            nid.szInfo = Truncate(message, 255);
            nid.dwInfoFlags = isWarning ? NIIF_WARNING : NIIF_INFO;
            Shell_NotifyIconW(NIM_MODIFY, ref nid);
        }

        public bool AskYesNo(string title, string message)
        {
            return MessageBoxW(_hwnd, message, title, MB_YESNO | MB_ICONQUESTION) == IDYES;
        }

        public void Run(CancellationToken cancellationToken)
        {
            var className = "DroidDeckTrayWindow_" + Guid.NewGuid().ToString("N");
            _wndProc = WndProc;
            _taskbarCreatedMsg = RegisterWindowMessageW("TaskbarCreated");

            var wc = new WNDCLASSEXW
            {
                cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
                hInstance = GetModuleHandleW(null),
                lpszClassName = className,
            };

            if (RegisterClassExW(ref wc) == 0)
            {
                _logger.LogWarning("Tray Windows: RegisterClassExW falhou ({Error})", Marshal.GetLastWin32Error());
                return;
            }

            _hwnd = CreateWindowExW(0, className, "DroidDeck", 0, 0, 0, 0, 0,
                IntPtr.Zero, IntPtr.Zero, wc.hInstance, IntPtr.Zero);
            if (_hwnd == IntPtr.Zero)
            {
                _logger.LogWarning("Tray Windows: CreateWindowExW falhou ({Error})", Marshal.GetLastWin32Error());
                return;
            }

            LoadTrayIcon();
            AddTrayIcon();

            using var reg = cancellationToken.Register(RequestExit);

            try
            {
                while (GetMessageW(out var msg, IntPtr.Zero, 0, 0) > 0)
                {
                    TranslateMessage(ref msg);
                    DispatchMessageW(ref msg);
                }
            }
            finally
            {
                RemoveTrayIcon();
                if (_hwnd != IntPtr.Zero)
                {
                    DestroyWindow(_hwnd);
                    _hwnd = IntPtr.Zero;
                }
                UnregisterClassW(className, wc.hInstance);
            }
        }

        public void RequestExit()
        {
            var hwnd = _hwnd;
            if (hwnd != IntPtr.Zero)
                PostMessageW(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        }

        private void LoadTrayIcon()
        {
            if (!string.IsNullOrEmpty(_iconPath) && File.Exists(_iconPath))
            {
                _hIcon = LoadImageW(IntPtr.Zero, _iconPath, IMAGE_ICON, 0, 0, LR_LOADFROMFILE | LR_DEFAULTSIZE);
                _ownsIcon = _hIcon != IntPtr.Zero;
            }
            if (_hIcon == IntPtr.Zero)
            {
                // Fallback para o ícone padrão de aplicação do Windows.
                _hIcon = LoadIconW(IntPtr.Zero, (IntPtr)32512);
                _ownsIcon = false;
            }
        }

        private NOTIFYICONDATAW CreateBaseNid() => new()
        {
            cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
            hWnd = _hwnd,
            uID = 1,
            uCallbackMessage = WM_TRAYICON,
            hIcon = _hIcon,
            szTip = Truncate(_tooltip, 127),
            szInfo = string.Empty,
            szInfoTitle = string.Empty,
        };

        private void AddTrayIcon()
        {
            var nid = CreateBaseNid();
            nid.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP;
            _iconAdded = Shell_NotifyIconW(NIM_ADD, ref nid);
            if (!_iconAdded)
                _logger.LogWarning("Tray Windows: Shell_NotifyIconW(NIM_ADD) falhou");
        }

        private void ModifyIcon(uint flags)
        {
            var nid = CreateBaseNid();
            nid.uFlags = flags;
            Shell_NotifyIconW(NIM_MODIFY, ref nid);
        }

        private void RemoveTrayIcon()
        {
            if (!_iconAdded || _hwnd == IntPtr.Zero) return;
            var nid = CreateBaseNid();
            Shell_NotifyIconW(NIM_DELETE, ref nid);
            _iconAdded = false;
        }

        private IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            if (msg == WM_TRAYICON)
            {
                var evt = (uint)(lParam.ToInt64() & 0xFFFF);
                if (evt == WM_LBUTTONDBLCLK)
                {
                    try { Activated?.Invoke(); } catch (Exception ex) { _logger.LogDebug(ex, "Tray Activated error"); }
                }
                else if (evt == WM_RBUTTONUP || evt == WM_CONTEXTMENU)
                {
                    ShowContextMenu();
                }
                return IntPtr.Zero;
            }

            if (_taskbarCreatedMsg != 0 && msg == _taskbarCreatedMsg)
            {
                AddTrayIcon();
                return IntPtr.Zero;
            }

            if (msg == WM_CLOSE)
            {
                PostQuitMessage(0);
                return IntPtr.Zero;
            }

            if (msg == WM_DESTROY)
            {
                PostQuitMessage(0);
                return IntPtr.Zero;
            }

            return DefWindowProcW(hWnd, msg, wParam, lParam);
        }

        private void ShowContextMenu()
        {
            try { MenuOpening?.Invoke(); } catch (Exception ex) { _logger.LogDebug(ex, "Tray MenuOpening error"); }

            IReadOnlyList<TrayMenuItem> items;
            lock (_sync) items = _menuItems;

            var hMenu = CreatePopupMenu();
            if (hMenu == IntPtr.Zero) return;

            var actions = new Dictionary<uint, Action>();
            try
            {
                uint id = 1000;
                foreach (var item in items)
                {
                    if (item.IsSeparator)
                    {
                        AppendMenuW(hMenu, MF_SEPARATOR, UIntPtr.Zero, null);
                        continue;
                    }

                    uint flags = MF_STRING;
                    if (!item.Enabled) flags |= MF_GRAYED;
                    if (item.Checked) flags |= MF_CHECKED;

                    var cmdId = id++;
                    AppendMenuW(hMenu, flags, (UIntPtr)cmdId, item.Label);
                    if (item.OnClick != null) actions[cmdId] = item.OnClick;
                }

                GetCursorPos(out var pt);
                // SetForegroundWindow é obrigatório pela doc Win32 para o menu fechar ao clicar fora.
                SetForegroundWindow(_hwnd);
                var chosen = TrackPopupMenuEx(hMenu, TPM_RIGHTBUTTON | TPM_RETURNCMD | TPM_NONOTIFY,
                    pt.X, pt.Y, _hwnd, IntPtr.Zero);
                PostMessageW(_hwnd, 0, IntPtr.Zero, IntPtr.Zero);

                if (chosen != 0 && actions.TryGetValue(chosen, out var handler))
                {
                    try { handler(); } catch (Exception ex) { _logger.LogWarning(ex, "Erro ao executar item da bandeja"); }
                }
            }
            finally
            {
                DestroyMenu(hMenu);
            }
        }

        private static string Truncate(string s, int max) =>
            string.IsNullOrEmpty(s) ? string.Empty : (s.Length <= max ? s : s[..max]);

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            RequestExit();
            if (_ownsIcon && _hIcon != IntPtr.Zero)
            {
                DestroyIcon(_hIcon);
                _hIcon = IntPtr.Zero;
            }
        }

        // ---- Win32 P/Invoke ----

        private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WNDCLASSEXW
        {
            public uint cbSize;
            public uint style;
            public IntPtr lpfnWndProc;
            public int cbClsExtra;
            public int cbWndExtra;
            public IntPtr hInstance;
            public IntPtr hIcon;
            public IntPtr hCursor;
            public IntPtr hbrBackground;
            public string? lpszMenuName;
            public string lpszClassName;
            public IntPtr hIconSm;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MSG
        {
            public IntPtr hwnd;
            public uint message;
            public IntPtr wParam;
            public IntPtr lParam;
            public uint time;
            public POINT pt;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct NOTIFYICONDATAW
        {
            public uint cbSize;
            public IntPtr hWnd;
            public uint uID;
            public uint uFlags;
            public uint uCallbackMessage;
            public IntPtr hIcon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string szTip;
            public uint dwState;
            public uint dwStateMask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
            public string szInfo;
            public uint uTimeoutOrVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
            public string szInfoTitle;
            public uint dwInfoFlags;
            public Guid guidItem;
            public IntPtr hBalloonIcon;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandleW(string? lpModuleName);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern ushort RegisterClassExW(ref WNDCLASSEXW lpwcx);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool UnregisterClassW(string lpClassName, IntPtr hInstance);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateWindowExW(
            uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle,
            int x, int y, int nWidth, int nHeight, IntPtr hWndParent, IntPtr hMenu,
            IntPtr hInstance, IntPtr lpParam);

        [DllImport("user32.dll")]
        private static extern bool DestroyWindow(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr DefWindowProcW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetMessageW(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

        [DllImport("user32.dll")]
        private static extern bool TranslateMessage(ref MSG lpMsg);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr DispatchMessageW(ref MSG lpMsg);

        [DllImport("user32.dll")]
        private static extern void PostQuitMessage(int nExitCode);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern uint RegisterWindowMessageW(string lpString);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr LoadImageW(IntPtr hInst, string name, uint type, int cx, int cy, uint fuLoad);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr LoadIconW(IntPtr hInstance, IntPtr lpIconName);

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern bool Shell_NotifyIconW(uint dwMessage, ref NOTIFYICONDATAW lpData);

        [DllImport("user32.dll")]
        private static extern IntPtr CreatePopupMenu();

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool AppendMenuW(IntPtr hMenu, uint uFlags, UIntPtr uIDNewItem, string? lpNewItem);

        [DllImport("user32.dll")]
        private static extern bool DestroyMenu(IntPtr hMenu);

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern uint TrackPopupMenuEx(IntPtr hMenu, uint uFlags, int x, int y, IntPtr hWnd, IntPtr lptpm);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);
    }
}
