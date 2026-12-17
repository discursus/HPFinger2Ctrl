using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace FingerCtrl
{
    internal static class Program
    {
        /// <summary>Версия берётся из &lt;Version&gt; в csproj (AssemblyFileVersion / AssemblyVersion).</summary>
        public static readonly string Version = ReadVersion();
        public const string MutexName = @"Local\FingerCtrl.SingleInstance";
        public const string ExitEventName = @"Local\FingerCtrl.Exit";

        private static string ReadVersion()
        {
            System.Version v = Assembly.GetExecutingAssembly().GetName().Version;
            if (v == null) return "0.0.0";
            return v.Major + "." + v.Minor + "." + Math.Max(0, v.Build);
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AttachConsole(int dwProcessId);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetStdHandle(int nStdHandle);

        private static bool IsValidHandle(IntPtr h)
        {
            return h != IntPtr.Zero && h != new IntPtr(-1);
        }

        /// <summary>Подключает консоль родителя (для режимов --selftest/--probe/--help).</summary>
        private static void InitConsole()
        {
            try
            {
                IntPtr hOut = GetStdHandle(-11);
                IntPtr hErr = GetStdHandle(-12);
                if (!IsValidHandle(hOut) && !IsValidHandle(hErr)) AttachConsole(-1);
                hOut = GetStdHandle(-11);
                hErr = GetStdHandle(-12);

                if (IsValidHandle(hOut))
                {
                    var sw = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
                    Console.SetOut(TextWriter.Synchronized(sw));
                }
                else
                {
                    Console.SetOut(TextWriter.Null);
                }

                if (IsValidHandle(hErr))
                {
                    var sw = new StreamWriter(Console.OpenStandardError(), new UTF8Encoding(false)) { AutoFlush = true };
                    Console.SetError(TextWriter.Synchronized(sw));
                }
                else
                {
                    Console.SetError(TextWriter.Null);
                }

                try { Console.OutputEncoding = new UTF8Encoding(false); } catch { }
            }
            catch { }
        }

        private static void PrintHelp()
        {
            Console.WriteLine("FingerCtrl " + Version + " — правая Ctrl по касанию датчика отпечатка.");
            Console.WriteLine();
            Console.WriteLine("Без аргументов (или --minimized): приложение работает в системном трее.");
            Console.WriteLine("  --minimized     запуск в трей; используется автозапуском (без окон и сообщений)");
            Console.WriteLine("  --probe [сек]   консольный тест датчика: печатать события касаний (по умолчанию 30 с)");
            Console.WriteLine("  --selftest      самопроверка: режимы + реальная отправка правой Ctrl (хук клавиатуры)");
            Console.WriteLine("  --selftest --logic  только логические тесты режимов, без инъекции и хука (используется в CI)");
            Console.WriteLine("  --exit          остановить уже запущенный экземпляр");
            Console.WriteLine("  --version       показать версию");
            Console.WriteLine("  --help          эта справка");
            Console.WriteLine();
            Console.WriteLine("Настройки: " + AppPaths.ConfigFile);
            Console.WriteLine("Журнал:    " + AppPaths.LogFile);
        }

        private static int SignalExit()
        {
            try
            {
                using (EventWaitHandle ev = EventWaitHandle.OpenExisting(ExitEventName))
                {
                    ev.Set();
                }
                Console.WriteLine("FingerCtrl: сигнал остановки отправлен запущенному экземпляру.");
                return 0;
            }
            catch (WaitHandleCannotBeOpenedException)
            {
                Console.WriteLine("FingerCtrl: запущенный экземпляр не найден.");
                return 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine("FingerCtrl: не удалось остановить: " + ex.Message);
                return 1;
            }
        }

        [STAThread]
        private static int Main(string[] args)
        {
            string cmd = args.Length > 0 ? args[0].Trim().ToLowerInvariant() : "";
            bool minimizedArg = Array.IndexOf(args, "--minimized") >= 0 || Array.IndexOf(args, "-m") >= 0;

            switch (cmd)
            {
                case "--help":
                case "-h":
                case "/?":
                case "/help":
                    InitConsole();
                    PrintHelp();
                    return 0;
                case "--version":
                case "-v":
                    InitConsole();
                    Console.WriteLine("FingerCtrl " + Version);
                    return 0;
                case "--selftest":
                    InitConsole();
                    return SelfTest.Run(Array.IndexOf(args, "--logic") >= 0);
                case "--probe":
                {
                    InitConsole();
                    int seconds = 30;
                    if (args.Length > 1)
                    {
                        int parsed;
                        if (int.TryParse(args[1], out parsed)) seconds = parsed;
                    }
                    return ProbeMode.Run(seconds);
                }
                case "--exit":
                case "--stop":
                    InitConsole();
                    return SignalExit();
            }

            if (cmd.Length > 0 && !minimizedArg)
            {
                InitConsole();
                Console.WriteLine("FingerCtrl: неизвестный аргумент «" + args[0] + "».");
                Console.WriteLine();
                PrintHelp();
                return 2;
            }

            // ---------- основной режим: приложение в трее ----------
            bool createdNew;
            using (var mutex = new Mutex(true, MutexName, out createdNew))
            {
                if (!createdNew)
                {
                    if (!minimizedArg)
                    {
                        MessageBox.Show("FingerCtrl уже запущен — его значок находится в области уведомлений (трее).",
                            "FingerCtrl", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    return 0;
                }

                try
                {
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                    Application.ThreadException += (s, e) => AppLog.Error("Необработанное исключение UI: " + e.Exception);
                    AppDomain.CurrentDomain.UnhandledException += (s, e) => AppLog.Error("Необработанное исключение: " + e.ExceptionObject);

                    using (var ctx = new TrayAppContext())
                    {
                        Application.Run(ctx);
                    }
                    return 0;
                }
                catch (Exception ex)
                {
                    AppLog.Error("Критическая ошибка запуска: " + ex);
                    try
                    {
                        MessageBox.Show("FingerCtrl: ошибка запуска:\n" + ex.Message + "\n\nПодробности: " + AppPaths.LogFile,
                            "FingerCtrl", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                    catch { }
                    return 1;
                }
                finally
                {
                    try { mutex.ReleaseMutex(); } catch { }
                }
            }
        }
    }
}
