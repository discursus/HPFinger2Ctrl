using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace FingerCtrl
{
    /// <summary>
    /// Самопроверка: логика режимов (с подставным эмиттером) и реальная инъекция правой Ctrl
    /// через SendInput с перехватом низкоуровневым хуком клавиатуры.
    /// Запуск: FingerCtrl.exe --selftest
    /// </summary>
    public static class SelfTest
    {
        private sealed class FakeEmitter : IKeyEmitter
        {
            private readonly object _gate = new object();
            private readonly List<string> _events = new List<string>();

            public bool Send(bool down)
            {
                lock (_gate) _events.Add(down ? "down" : "up");
                return true;
            }

            public string Snapshot()
            {
                lock (_gate) return string.Join(",", _events);
            }
        }

        private sealed class CapturedKey
        {
            public bool IsDown;
            public uint Vk;
            public uint Scan;
            public uint Flags;
            public ulong Extra;
        }

        private const int WH_KEYBOARD_LL = 13;
        private const uint WM_QUIT = 0x0012;
        private const uint WM_KEYDOWN = 0x0100;
        private const uint WM_KEYUP = 0x0101;
        private const uint WM_SYSKEYDOWN = 0x0104;
        private const uint WM_SYSKEYUP = 0x0105;
        private const uint LLKHF_EXTENDED = 0x01;
        private const uint LLKHF_INJECTED = 0x10;
        private const uint LLKHF_UP = 0x80;

        private delegate IntPtr HookProcDelegate(int nCode, IntPtr wParam, IntPtr lParam);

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
        private static extern IntPtr SetWindowsHookEx(int idHook, HookProcDelegate lpfn, IntPtr hMod, uint dwThreadId);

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

        private static int _passed;
        private static int _failed;

        private static List<CapturedKey> _captured;
        private static object _captureGate = new object();
        private static HookProcDelegate _hookProc;

        private static TouchInfo NewTouch()
        {
            return new TouchInfo { UnitId = 3, RejectDetail = 0, Time = DateTime.Now };
        }

        private static void Check(string name, bool ok, string details = null)
        {
            if (ok) _passed++; else _failed++;
            Console.WriteLine("{0}  {1}{2}", ok ? "PASS" : "FAIL", name, string.IsNullOrEmpty(details) ? "" : "  [" + details + "]");
        }

        public static int Run(bool logicOnly = false)
        {
            _passed = 0;
            _failed = 0;
            Console.WriteLine("=== FingerCtrl " + Program.Version + " self-test" + (logicOnly ? " (--logic)" : "") + " ===");
            Console.WriteLine("Биометрические устройства:");
            Console.WriteLine(WinBioMonitor.DescribeUnits());
            Console.WriteLine();

            TestTap();
            TestStickyExtend();
            TestToggleManual();
            TestToggleTimeout();
            TestDebounce();
            TestSensitivityMapping();
            TestReleaseTimeoutMapping();
            TestReleaseCtrl();
            TestApplyConfigReleases();
            if (logicOnly)
            {
                Console.WriteLine("SKIP  SendInput: реальная инъекция и хук пропущены (--logic)");
            }
            else
            {
                TestRealSendInput();
            }

            Console.WriteLine();
            Console.WriteLine("Итого: PASS={0}, FAIL={1}", _passed, _failed);
            return _failed == 0 ? 0 : 1;
        }

        private static void TestTap()
        {
            var fake = new FakeEmitter();
            var changes = new List<bool>();
            int handled = 0;
            var cfg = new Config { Mode = CtrlMode.Tap, TapHoldMs = 70, DebounceMs = 0 };
            using (var c = new TouchController(fake, cfg))
            {
                c.CtrlStateChanged += d => { lock (changes) changes.Add(d); };
                c.TouchHandled += (i, r) => Interlocked.Increment(ref handled);
                c.HandleTouch(NewTouch());
                bool downNow = fake.Snapshot() == "down" && c.IsCtrlDown;
                Thread.Sleep(180);
                bool upLater = fake.Snapshot() == "down,up" && !c.IsCtrlDown;
                bool eventsOk;
                lock (changes) eventsOk = changes.Count == 2 && changes[0] && !changes[1];
                Check("Tap: keydown сразу, keyup через ~70 мс", downNow && upLater, fake.Snapshot());
                Check("Tap: события CtrlStateChanged/TouchHandled", eventsOk && handled == 1);
            }
        }

        private static void TestStickyExtend()
        {
            var fake = new FakeEmitter();
            var cfg = new Config { Mode = CtrlMode.Sticky, StickyMs = 250, DebounceMs = 0 };
            using (var c = new TouchController(fake, cfg))
            {
                TouchInfo t = NewTouch();
                c.HandleTouch(t);
                Thread.Sleep(100);
                c.HandleTouch(t);
                Thread.Sleep(100); // прошло 100 мс из 250 после второго касания
                bool stillDown = fake.Snapshot() == "down" && c.IsCtrlDown;
                Thread.Sleep(220); // теперь точно больше 250 мс после второго
                Check("Sticky: повторное касание продлевает удержание", stillDown && fake.Snapshot() == "down,up", fake.Snapshot());
            }
        }

        private static void TestToggleManual()
        {
            var fake = new FakeEmitter();
            var cfg = new Config { Mode = CtrlMode.Toggle, ToggleTimeoutMs = 5000, DebounceMs = 0 };
            using (var c = new TouchController(fake, cfg))
            {
                TouchInfo t = NewTouch();
                c.HandleTouch(t);
                Thread.Sleep(40);
                bool firstDown = fake.Snapshot() == "down" && c.IsCtrlDown;
                c.HandleTouch(t);
                Thread.Sleep(80);
                bool toggledOff = fake.Snapshot() == "down,up" && !c.IsCtrlDown;
                Check("Toggle: касание вкл, второе касание выкл", firstDown && toggledOff, fake.Snapshot());
            }
        }

        private static void TestToggleTimeout()
        {
            var fake = new FakeEmitter();
            var cfg = new Config { Mode = CtrlMode.Toggle, ToggleTimeoutMs = 90, DebounceMs = 0 };
            using (var c = new TouchController(fake, cfg))
            {
                c.HandleTouch(NewTouch());
                Thread.Sleep(60);
                bool stillDown = fake.Snapshot() == "down" && c.IsCtrlDown;
                Thread.Sleep(220);
                Check("Toggle: защитное автоснятие по таймауту", stillDown && fake.Snapshot() == "down,up" && !c.IsCtrlDown, fake.Snapshot());
            }
        }

        private static void TestDebounce()
        {
            var fake = new FakeEmitter();
            var cfg = new Config { Mode = CtrlMode.Sticky, StickyMs = 5000, DebounceMs = 80 };
            int filtered = 0;
            using (var c = new TouchController(fake, cfg))
            {
                c.TouchDebounced += (i, ms) => Interlocked.Increment(ref filtered);
                TouchInfo t = NewTouch();
                c.HandleTouch(t);
                c.HandleTouch(t);
                Thread.Sleep(15);
                c.HandleTouch(t);
                bool oneDown = fake.Snapshot() == "down";
                c.ReleaseCtrl("test");
                Check("Антидребезг: частые касания не дублируют keydown", oneDown && fake.Snapshot() == "down,up", fake.Snapshot());
                Check("Антидребезг: событие TouchDebounced для отфильтрованных касаний", filtered == 2, "filtered=" + filtered);
            }
        }

        private static void TestSensitivityMapping()
        {
            bool ok = Config.SensitivityToDebounce(100) == 0
                && Config.SensitivityToDebounce(0) == 500
                && Config.SensitivityToDebounce(88) == 60
                && Config.SensitivityToDebounce(50) == 250
                && Config.DebounceToSensitivity(0) == 100
                && Config.DebounceToSensitivity(500) == 0
                && Config.DebounceToSensitivity(60) == 88
                && Config.DebounceToSensitivity(2000) == 0
                && Config.SensitivityToDebounce(-10) == 500
                && Config.SensitivityToDebounce(150) == 0;
            Check("Чувствительность: 0…100 % ↔ антидребезг 500…0 мс", ok,
                "88%=" + Config.SensitivityToDebounce(88) + " мс, 60 мс=" + Config.DebounceToSensitivity(60) + " %");
        }

        private static void TestReleaseTimeoutMapping()
        {
            bool ok = Config.ReleaseSliderMin(CtrlMode.Tap) == 10
                && Config.ReleaseSliderMax(CtrlMode.Tap) == 1000
                && Config.ReleaseSliderToMs(CtrlMode.Tap, 40) == 40
                && Config.ReleaseSliderToMs(CtrlMode.Tap, 5) == 10
                && Config.ReleaseSliderToMs(CtrlMode.Tap, 5000) == 1000
                && Config.ReleaseMsToSlider(CtrlMode.Tap, 40) == 40
                && Config.ReleaseSliderMin(CtrlMode.Sticky) == 50
                && Config.ReleaseSliderMax(CtrlMode.Sticky) == 60000
                && Config.ReleaseSliderToMs(CtrlMode.Sticky, 1000) == 1000
                && Config.ReleaseMsToSlider(CtrlMode.Sticky, 1000) == 1000
                && Config.ReleaseSliderMin(CtrlMode.Toggle) == 1
                && Config.ReleaseSliderMax(CtrlMode.Toggle) == 300
                && Config.ReleaseSliderToMs(CtrlMode.Toggle, 15) == 15000
                && Config.ReleaseMsToSlider(CtrlMode.Toggle, 15000) == 15
                && Config.ReleaseSliderToMs(CtrlMode.Toggle, 500) == 300000
                && Config.ReleaseMsToSlider(CtrlMode.Toggle, 250) == 1
                && Config.ReleaseMsToSlider(CtrlMode.Toggle, 999999) == 300;
            Check("Время отключения: слайдер ↔ tap 10…1000 мс, sticky 50…60000 мс, toggle 1…300 с", ok,
                "tap 40=" + Config.ReleaseSliderToMs(CtrlMode.Tap, 40) + " мс, sticky 1000=" +
                Config.ReleaseSliderToMs(CtrlMode.Sticky, 1000) + " мс, toggle 15=" +
                Config.ReleaseSliderToMs(CtrlMode.Toggle, 15) + " мс");
        }

        private static void TestReleaseCtrl()
        {
            var fake = new FakeEmitter();
            var cfg = new Config { Mode = CtrlMode.Sticky, StickyMs = 5000, DebounceMs = 0 };
            using (var c = new TouchController(fake, cfg))
            {
                c.HandleTouch(NewTouch());
                c.ReleaseCtrl("test");
                bool released = !c.IsCtrlDown && fake.Snapshot() == "down,up";
                c.ReleaseCtrl("test-again");
                Thread.Sleep(50);
                Check("ReleaseCtrl: принудительное отпускание без дублей", released && fake.Snapshot() == "down,up", fake.Snapshot());
            }
        }

        private static void TestApplyConfigReleases()
        {
            var fake = new FakeEmitter();
            var cfg = new Config { Mode = CtrlMode.Sticky, StickyMs = 5000, DebounceMs = 0 };
            using (var c = new TouchController(fake, cfg))
            {
                c.HandleTouch(NewTouch());
                c.ApplyConfig(cfg.Clone());
                Check("ApplyConfig: нажатая Ctrl отпускается при смене настроек", !c.IsCtrlDown && fake.Snapshot() == "down,up", fake.Snapshot());
            }
        }

        private static IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                uint msg = (uint)wParam.ToInt64();
                if (msg == WM_KEYDOWN || msg == WM_KEYUP || msg == WM_SYSKEYDOWN || msg == WM_SYSKEYUP)
                {
                    var kb = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));
                    if (kb.vkCode == Win32KeyEmitter.VK_RCONTROL)
                    {
                        var item = new CapturedKey
                        {
                            IsDown = msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN,
                            Vk = kb.vkCode,
                            Scan = kb.scanCode,
                            Flags = kb.flags,
                            Extra = kb.dwExtraInfo.ToUInt64(),
                        };
                        lock (_captureGate) _captured.Add(item);
                    }
                }
            }
            return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
        }

        private static void TestRealSendInput()
        {
            _captured = new List<CapturedKey>();
            _hookProc = HookCallback;
            var ready = new ManualResetEventSlim(false);
            uint hookThreadId = 0;
            IntPtr hook = IntPtr.Zero;

            var hookThread = new Thread(() =>
            {
                hookThreadId = GetCurrentThreadId();
                hook = SetWindowsHookEx(WH_KEYBOARD_LL, _hookProc, GetModuleHandle(null), 0);
                ready.Set();
                if (hook == IntPtr.Zero) return;
                MSG msg;
                while (GetMessage(out msg, IntPtr.Zero, 0, 0) > 0)
                {
                    TranslateMessage(ref msg);
                    DispatchMessage(ref msg);
                }
                UnhookWindowsHookEx(hook);
            });
            hookThread.IsBackground = true;
            hookThread.SetApartmentState(ApartmentState.STA);
            hookThread.Start();
            ready.Wait(2000);
            Thread.Sleep(150);

            var emitter = new Win32KeyEmitter();
            bool okDown = emitter.Send(true);
            Thread.Sleep(45);
            bool okUp = emitter.Send(false);
            Thread.Sleep(250);

            if (hookThreadId != 0) PostThreadMessage(hookThreadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
            hookThread.Join(2000);

            List<CapturedKey> got;
            lock (_captureGate) got = new List<CapturedKey>(_captured);

            CapturedKey down = null, up = null;
            foreach (CapturedKey k in got)
            {
                if (k.IsDown && down == null) down = k;
                if (!k.IsDown && up == null) up = k;
            }

            string details = string.Format("SendInput={0}/{1}; hook={2} {3}", okDown, okUp, hook != IntPtr.Zero ? "ok" : "FAIL", DescribeCaptured(got));
            bool downOk = down != null
                && down.Vk == Win32KeyEmitter.VK_RCONTROL
                && down.Scan == Win32KeyEmitter.SCAN_RCONTROL
                && (down.Flags & LLKHF_EXTENDED) != 0
                && (down.Flags & LLKHF_INJECTED) != 0
                && down.Extra == (ulong)Win32KeyEmitter.ExtraInfoMarker.ToInt64();
            bool upOk = up != null
                && up.Vk == Win32KeyEmitter.VK_RCONTROL
                && up.Scan == Win32KeyEmitter.SCAN_RCONTROL
                && (up.Flags & LLKHF_EXTENDED) != 0
                && (up.Flags & LLKHF_INJECTED) != 0
                && (up.Flags & LLKHF_UP) != 0
                && up.Extra == (ulong)Win32KeyEmitter.ExtraInfoMarker.ToInt64();
            Check("SendInput: хук видит правую Ctrl down (VK 0xA3, scan 0x1D, extended, injected)", okDown && hook != IntPtr.Zero && downOk, details);
            Check("SendInput: хук видит правую Ctrl up (VK 0xA3, scan 0x1D, extended, injected, up)", okUp && upOk);
        }

        private static string DescribeCaptured(List<CapturedKey> got)
        {
            var parts = new List<string>();
            foreach (CapturedKey k in got)
                parts.Add(string.Format("{0}:vk=0x{1:X2},scan=0x{2:X2},flags=0x{3:X2}", k.IsDown ? "down" : "up", k.Vk, k.Scan, k.Flags));
            return string.Join(" | ", parts);
        }
    }
}
