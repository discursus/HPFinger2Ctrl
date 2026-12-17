using System;
using System.Runtime.InteropServices;

namespace FingerCtrl
{
    /// <summary>Источник нажатий правой Ctrl (реализация по умолчанию — Win32 SendInput).</summary>
    public interface IKeyEmitter
    {
        /// <summary>Отправить keydown (down=true) или keyup (down=false) правой Ctrl.</summary>
        bool Send(bool down);
    }

    /// <summary>
    /// Инъекция правой Ctrl через SendInput: VK_RCONTROL (0xA3), скан-код E0 1D
    /// (KEYEVENTF_EXTENDEDKEY), чтобы приложения отличали её от левой Ctrl.
    /// </summary>
    public sealed class Win32KeyEmitter : IKeyEmitter
    {
        public const ushort VK_RCONTROL = 0xA3;
        public const ushort SCAN_RCONTROL = 0x1D;
        public const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
        public const uint KEYEVENTF_KEYUP = 0x0002;
        public const uint INPUT_KEYBOARD = 1;

        /// <summary>Метка в dwExtraInfo, по ней наши события можно отличить в хуках/отладке.</summary>
        public static readonly IntPtr ExtraInfoMarker = new IntPtr(unchecked((int)0x46435054)); // "FCPT"

        [StructLayout(LayoutKind.Sequential)]
        private struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HARDWAREINPUT
        {
            public uint uMsg;
            public ushort wParamL;
            public ushort wParamH;
        }

        // Структура INPUT для x64 (приложение собирается под x64).
        [StructLayout(LayoutKind.Explicit)]
        private struct INPUT
        {
            [FieldOffset(0)] public uint type;
            [FieldOffset(8)] public MOUSEINPUT mi;
            [FieldOffset(8)] public KEYBDINPUT ki;
            [FieldOffset(8)] public HARDWAREINPUT hi;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, [In] INPUT[] pInputs, int cbSize);

        public bool Send(bool down)
        {
            var inputs = new INPUT[1];
            inputs[0].type = INPUT_KEYBOARD;
            inputs[0].ki.wVk = VK_RCONTROL;
            inputs[0].ki.wScan = SCAN_RCONTROL;
            inputs[0].ki.dwFlags = KEYEVENTF_EXTENDEDKEY | (down ? 0u : KEYEVENTF_KEYUP);
            inputs[0].ki.time = 0;
            inputs[0].ki.dwExtraInfo = ExtraInfoMarker;

            uint sent = SendInput(1, inputs, Marshal.SizeOf(typeof(INPUT)));
            if (sent != 1)
            {
                int err = Marshal.GetLastWin32Error();
                AppLog.Error(string.Format("SendInput(RCtrl {0}) не сработал: winerr={1} (возможно, активно окно с правами администратора)",
                    down ? "down" : "up", err));
                return false;
            }
            return true;
        }
    }
}
