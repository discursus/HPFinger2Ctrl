using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

/// <summary>KeySpy — маленький отладочный инструмент: печатает все нажатия клавиш (включая инъекцию).</summary>
static class KeySpy
{
    private const int WH_KEYBOARD_LL = 13;
    private const uint WM_QUIT = 0x0012;

    private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public UIntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public UIntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public int ptX;
        public int ptY;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);
    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);
    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")]
    private static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);
    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref MSG lpMsg);
    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage(ref MSG lpMsg);
    [DllImport("user32.dll")]
    private static extern bool PostThreadMessage(uint idThread, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll")]
    private static extern IntPtr GetModuleHandle(string lpModuleName);
    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int dwProcessId);

    private static HookProc _proc;
    private static uint _tid;

    private static string KeyName(uint vk)
    {
        switch (vk)
        {
            case 0xA3: return "RCONTROL";
            case 0xA2: return "LCONTROL";
            case 0xA0: return "LSHIFT";
            case 0xA1: return "RSHIFT";
            case 0xA4: return "LMENU";
            case 0xA5: return "RMENU";
            case 0x5B: return "LWIN";
            case 0x5C: return "RWIN";
            case 0x0D: return "ENTER";
            case 0x20: return "SPACE";
            case 0x1B: return "ESCAPE";
            case 0x09: return "TAB";
            case 0x10: return "SHIFT";
            case 0x11: return "CONTROL";
            case 0x12: return "MENU";
            default:
                if (vk >= 0x30 && vk <= 0x39) return ((char)vk).ToString();
                if (vk >= 0x41 && vk <= 0x5A) return ((char)vk).ToString();
                return "?";
        }
    }

    private static IntPtr Hook(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            uint msg = (uint)wParam.ToInt64();
            if (msg == 0x0100 || msg == 0x0101 || msg == 0x0104 || msg == 0x0105)
            {
                var kb = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));
                bool down = msg == 0x0100 || msg == 0x0104;
                bool inj = (kb.flags & 0x10) != 0;
                Console.WriteLine("{0:HH:mm:ss.fff} {1,-4} vk=0x{2:X2} {3,-8} scan=0x{4:X2} flags=0x{5:X2}{6}{7}{8} extra=0x{9:X}",
                    DateTime.Now, down ? "DOWN" : "UP", kb.vkCode, KeyName(kb.vkCode), kb.scanCode, kb.flags,
                    (kb.flags & 0x01) != 0 ? " EXT" : "", inj ? " INJ" : "", (kb.flags & 0x80) != 0 ? " UP" : "",
                    kb.dwExtraInfo.ToUInt64());
                if (kb.vkCode == 0xA3 || inj)
                    Console.WriteLine("     ^^^ {0} {1}", down ? "НАЖАТИЕ" : "ОТПУСКАНИЕ", inj ? "ИНЪЕКТИРОВАНО" : "ФИЗИЧЕСКОЕ");
            }
        }
        return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
    }

    private static int Main(string[] args)
    {
        try
        {
            if (AttachConsole(-1))
            {
                var sw = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
                Console.SetOut(TextWriter.Synchronized(sw));
            }
        }
        catch { }
        try { Console.OutputEncoding = new UTF8Encoding(false); } catch { }

        int seconds = 45;
        if (args.Length > 0) int.TryParse(args[0], out seconds);
        if (seconds < 1) seconds = 45;

        _proc = Hook;
        _tid = GetCurrentThreadId();
        IntPtr hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
        Console.WriteLine("KeySpy: слушаю клавиатуру {0} с (хук {1}). Нажмите правую Ctrl или коснитесь датчика отпечатка...",
            seconds, hook != IntPtr.Zero ? "установлен" : "НЕ УСТАНОВЛЕН, winerr=" + Marshal.GetLastWin32Error());
        var timer = new Timer(_ => PostThreadMessage(_tid, WM_QUIT, IntPtr.Zero, IntPtr.Zero), null, seconds * 1000, Timeout.Infinite);
        MSG msg;
        while (GetMessage(out msg, IntPtr.Zero, 0, 0) > 0)
        {
            TranslateMessage(ref msg);
            DispatchMessage(ref msg);
        }
        if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook);
        timer.Dispose();
        Console.WriteLine("KeySpy: готово.");
        return 0;
    }
}
