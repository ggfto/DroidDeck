using System;
using System.Runtime.InteropServices;

namespace DroidDeck.Lib.Input
{
    /// <summary>
    /// Mouse pelo SendInput: movimento relativo e clique, para o botão trackpad
    /// (e o ditado não precisa dele). Fora do Windows, não faz nada — o resto do
    /// servidor nem registra o tipo nesses sistemas (ver ServiceRegistration).
    /// </summary>
    public static class MouseInput
    {
        public static void MoveRelative(int dx, int dy)
        {
            if (!OperatingSystem.IsWindows()) return;
            dx = Math.Clamp(dx, -500, 500);
            dy = Math.Clamp(dy, -500, 500);
            if (dx == 0 && dy == 0) return;
            Dispatch(new[] { Mouse(dx, dy, MOUSEEVENTF_MOVE) });
        }

        public static void Click(bool right)
        {
            if (!OperatingSystem.IsWindows()) return;
            var (down, up) = right ? (MOUSEEVENTF_RIGHTDOWN, MOUSEEVENTF_RIGHTUP) : (MOUSEEVENTF_LEFTDOWN, MOUSEEVENTF_LEFTUP);
            Dispatch(new[] { Mouse(0, 0, down), Mouse(0, 0, up) });
        }

        private static INPUT Mouse(int dx, int dy, uint flags) => new()
        {
            type = INPUT_MOUSE,
            u = new InputUnion { mi = new MOUSEINPUT { dx = dx, dy = dy, dwFlags = flags } },
        };

        private static void Dispatch(INPUT[] inputs)
        {
            uint sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
            if (sent != inputs.Length)
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "SendInput (mouse) falhou");
        }

        private const uint INPUT_MOUSE = 0;
        private const uint MOUSEEVENTF_MOVE = 0x0001;
        private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        private const uint MOUSEEVENTF_LEFTUP = 0x0004;
        private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
        private const uint MOUSEEVENTF_RIGHTUP = 0x0010;

        // Mesmo desenho de KeyboardInput (sequencial + union): é o tamanho que o SendInput espera.
        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT
        {
            public uint type;
            public InputUnion u;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct InputUnion
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MOUSEINPUT
        {
            public int dx, dy;
            public uint mouseData, dwFlags, time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT
        {
            public ushort wVk, wScan;
            public uint dwFlags, time;
            public IntPtr dwExtraInfo;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);
    }
}
