using System;
using System.IO;
using System.Text;

namespace FingerCtrl
{
    /// <summary>Простой потокобезопасный журнал в %LOCALAPPDATA%\FingerCtrl\fingerctrl.log (ротация 1 МБ).</summary>
    public static class AppLog
    {
        private const long MaxBytes = 1024 * 1024;
        private static readonly object Gate = new object();
        private static volatile bool _console;

        public static string FilePath { get { return AppPaths.LogFile; } }

        public static void EnableConsole(bool enabled)
        {
            _console = enabled;
        }

        public static void Info(string message) { Write("INFO", message); }
        public static void Warn(string message) { Write("WARN", message); }
        public static void Error(string message) { Write("ERROR", message); }

        private static void Write(string level, string message)
        {
            string line = string.Format("{0:yyyy-MM-dd HH:mm:ss.fff} [{1}] {2}", DateTime.Now, level, message);
            lock (Gate)
            {
                try
                {
                    AppPaths.EnsureDataDir();
                    string path = AppPaths.LogFile;
                    try
                    {
                        var fi = new FileInfo(path);
                        if (fi.Exists && fi.Length > MaxBytes)
                        {
                            string old = path + ".1";
                            if (File.Exists(old)) File.Delete(old);
                            File.Move(path, old);
                        }
                    }
                    catch { /* ротация — не критично */ }
                    File.AppendAllText(path, line + Environment.NewLine, new UTF8Encoding(false));
                }
                catch { /* журнал не должен ронять приложение */ }

                if (_console)
                {
                    try { Console.WriteLine(line); } catch { }
                }
            }
        }
    }
}
