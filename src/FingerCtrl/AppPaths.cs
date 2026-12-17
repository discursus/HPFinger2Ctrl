using System;
using System.IO;

namespace FingerCtrl
{
    /// <summary>Пути к данным приложения (%LOCALAPPDATA%\FingerCtrl).</summary>
    public static class AppPaths
    {
        public const string AppName = "FingerCtrl";

        public static string DataDir
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    AppName);
            }
        }

        public static string ConfigFile { get { return Path.Combine(DataDir, "config.ini"); } }
        public static string LogFile { get { return Path.Combine(DataDir, "fingerctrl.log"); } }

        public static void EnsureDataDir()
        {
            try { Directory.CreateDirectory(DataDir); } catch { /* логирование само разберётся */ }
        }
    }
}
