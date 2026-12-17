using System;
using Microsoft.Win32;
using System.Reflection;

namespace FingerCtrl
{
    /// <summary>Автозапуск при входе в Windows: HKCU\Software\Microsoft\Windows\CurrentVersion\Run.</summary>
    public static class Autostart
    {
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "FingerCtrl";

        public static string ExecutablePath
        {
            get
            {
                try
                {
                    string loc = Assembly.GetEntryAssembly() != null ? Assembly.GetEntryAssembly().Location : null;
                    if (!string.IsNullOrEmpty(loc)) return loc;
                }
                catch { }
                return System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName;
            }
        }

        public static string Command
        {
            get { return "\"" + ExecutablePath + "\" --minimized"; }
        }

        public static bool IsEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                {
                    if (key == null) return false;
                    var val = key.GetValue(ValueName) as string;
                    return !string.IsNullOrEmpty(val);
                }
            }
            catch { return false; }
        }

        public static bool SetEnabled(bool enabled)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath))
                {
                    if (key == null) return false;
                    if (enabled) key.SetValue(ValueName, Command, RegistryValueKind.String);
                    else key.DeleteValue(ValueName, false);
                }
                AppLog.Info((enabled ? "Автозапуск включён: " : "Автозапуск выключен (было: ") + Command + (enabled ? "" : ")"));
                return true;
            }
            catch (Exception ex)
            {
                AppLog.Warn("Не удалось изменить автозапуск: " + ex.Message);
                return false;
            }
        }
    }
}
