using System;
using System.Drawing;
using System.Reflection;

namespace FingerCtrl
{
    /// <summary>Иконки из встроенных ресурсов (app.ico / app_paused.ico).</summary>
    public static class AppIcons
    {
        private static Icon _active;
        private static Icon _paused;

        public static Icon Active
        {
            get
            {
                if (_active == null) _active = Load("app.ico");
                return _active;
            }
        }

        public static Icon Paused
        {
            get
            {
                if (_paused == null) _paused = Load("app_paused.ico");
                return _paused;
            }
        }

        private static Icon Load(string name)
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                using (var stream = asm.GetManifestResourceStream("FingerCtrl.Resources." + name))
                {
                    if (stream != null) return new Icon(stream);
                }
            }
            catch (Exception ex)
            {
                AppLog.Warn("Не удалось загрузить иконку " + name + ": " + ex.Message);
            }
            return (Icon)SystemIcons.Application.Clone();
        }
    }
}
