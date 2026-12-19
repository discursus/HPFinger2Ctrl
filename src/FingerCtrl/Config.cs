using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace FingerCtrl
{
    public enum CtrlMode
    {
        /// <summary>Каждое касание — короткое нажатие правой Ctrl (keydown + keyup через TapHoldMs).</summary>
        Tap = 0,
        /// <summary>Касание нажимает правую Ctrl и отпускает её через StickyMs; повторное касание продлевает удержание.</summary>
        Sticky = 1,
        /// <summary>Касание переключает правую Ctrl: вкл → выкл. Защитное автоснятие через ToggleTimeoutMs.</summary>
        Toggle = 2,
    }

    /// <summary>Настройки приложения (INI-файл в %LOCALAPPDATA%\FingerCtrl\config.ini).</summary>
    public sealed class Config
    {
        /// <summary>Максимальный антидребезг, который выставляет слайдер чувствительности (0 %).</summary>
        public const int SensitivityDebounceMaxMs = 500;

        public CtrlMode Mode = CtrlMode.Tap;
        public int TapHoldMs = 40;
        public int StickyMs = 1000;
        public int ToggleTimeoutMs = 15000;
        public int DebounceMs = 60;
        public bool Paused = false;
        public bool NotifyFirstTouch = true;

        /// <summary>
        /// Чувствительность 0…100 % → антидребезг. 100 % — без задержки (0 мс),
        /// 0 % — игнорировать повторные касания в течение 500 мс.
        /// </summary>
        public static int SensitivityToDebounce(int percent)
        {
            if (percent < 0) percent = 0;
            if (percent > 100) percent = 100;
            return (int)Math.Round((100 - percent) * (SensitivityDebounceMaxMs / 100.0));
        }

        /// <summary>Антидребезг → чувствительность 0…100 % (значения больше 500 мс дают 0 %).</summary>
        public static int DebounceToSensitivity(int debounceMs)
        {
            if (debounceMs <= 0) return 100;
            if (debounceMs >= SensitivityDebounceMaxMs) return 0;
            return 100 - (int)Math.Round(debounceMs * 100.0 / SensitivityDebounceMaxMs);
        }

        /// <summary>
        /// Минимум слайдера «Время отключения нажатия» в единицах слайдера:
        /// для тапа и удержания — миллисекунды, для переключателя — секунды.
        /// </summary>
        public static int ReleaseSliderMin(CtrlMode mode)
        {
            switch (mode)
            {
                case CtrlMode.Tap: return 10;
                case CtrlMode.Toggle: return 1;
                default: return 50;
            }
        }

        /// <summary>Максимум слайдера «Время отключения нажатия» (мс для тапа/удержания, с для переключателя).</summary>
        public static int ReleaseSliderMax(CtrlMode mode)
        {
            switch (mode)
            {
                case CtrlMode.Tap: return 1000;
                case CtrlMode.Toggle: return 300;
                default: return 60000;
            }
        }

        /// <summary>Значение слайдера → время отключения нажатия в миллисекундах.</summary>
        public static int ReleaseSliderToMs(CtrlMode mode, int sliderValue)
        {
            int min = ReleaseSliderMin(mode);
            int max = ReleaseSliderMax(mode);
            if (sliderValue < min) sliderValue = min;
            if (sliderValue > max) sliderValue = max;
            return mode == CtrlMode.Toggle ? sliderValue * 1000 : sliderValue;
        }

        /// <summary>Время отключения нажатия (мс) → значение слайдера (с округлением для переключателя).</summary>
        public static int ReleaseMsToSlider(CtrlMode mode, int ms)
        {
            int min = ReleaseSliderMin(mode);
            int max = ReleaseSliderMax(mode);
            int value = mode == CtrlMode.Toggle ? (int)Math.Round(ms / 1000.0) : ms;
            if (value < min) value = min;
            if (value > max) value = max;
            return value;
        }

        public Config Clone()
        {
            return (Config)MemberwiseClone();
        }

        public static Config Load(string path)
        {
            var cfg = new Config();
            try
            {
                if (!File.Exists(path)) return cfg;
                foreach (string raw in File.ReadAllLines(path, Encoding.UTF8))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line[0] == ';' || line[0] == '#') continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim().ToLowerInvariant();
                    string val = line.Substring(eq + 1).Trim();
                    switch (key)
                    {
                        case "mode":
                            cfg.Mode = ParseMode(val, cfg.Mode);
                            break;
                        case "tap_hold_ms":
                            cfg.TapHoldMs = ClampInt(val, cfg.TapHoldMs, 10, 1000);
                            break;
                        case "sticky_ms":
                            cfg.StickyMs = ClampInt(val, cfg.StickyMs, 50, 60000);
                            break;
                        case "toggle_timeout_ms":
                            cfg.ToggleTimeoutMs = ClampInt(val, cfg.ToggleTimeoutMs, 500, 3600000);
                            break;
                        case "debounce_ms":
                            cfg.DebounceMs = ClampInt(val, cfg.DebounceMs, 0, 2000);
                            break;
                        case "paused":
                            cfg.Paused = ParseBool(val, cfg.Paused);
                            break;
                        case "notify_first_touch":
                            cfg.NotifyFirstTouch = ParseBool(val, cfg.NotifyFirstTouch);
                            break;
                    }
                }
            }
            catch (Exception ex)
            {
                AppLog.Warn("Не удалось прочитать настройки " + path + ": " + ex.Message);
            }
            return cfg;
        }

        public void Save(string path)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var sb = new StringBuilder();
                sb.AppendLine("; FingerCtrl — настройки. Файл можно править вручную и перезапускать приложение.");
                sb.AppendLine("; mode: tap | sticky | toggle");
                sb.AppendLine("; debounce_ms: антидребезг; в окне проверки чувствительность 100…0 % = 0…500 мс");
                sb.AppendLine("; tap_hold_ms / sticky_ms / toggle_timeout_ms: время отключения нажатия (слайдер в окне проверки)");
                sb.AppendLine("mode=" + ModeToString(Mode));
                sb.AppendLine("tap_hold_ms=" + TapHoldMs.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("sticky_ms=" + StickyMs.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("toggle_timeout_ms=" + ToggleTimeoutMs.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("debounce_ms=" + DebounceMs.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("paused=" + (Paused ? "1" : "0"));
                sb.AppendLine("notify_first_touch=" + (NotifyFirstTouch ? "1" : "0"));
                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                AppLog.Warn("Не удалось сохранить настройки " + path + ": " + ex.Message);
            }
        }

        public static string ModeToString(CtrlMode mode)
        {
            switch (mode)
            {
                case CtrlMode.Tap: return "tap";
                case CtrlMode.Toggle: return "toggle";
                default: return "sticky";
            }
        }

        public static string ModeTitle(CtrlMode mode)
        {
            switch (mode)
            {
                case CtrlMode.Tap: return "краткое нажатие (тап)";
                case CtrlMode.Toggle: return "переключатель";
                default: return "удержание после касания";
            }
        }

        public string Summary()
        {
            switch (Mode)
            {
                case CtrlMode.Tap:
                    return string.Format("режим: тап ({0} мс)", TapHoldMs);
                case CtrlMode.Toggle:
                    return string.Format("режим: переключатель (автоснятие {0:0.#} с)", ToggleTimeoutMs / 1000.0);
                default:
                    return string.Format("режим: удержание {0:0.#} с", StickyMs / 1000.0);
            }
        }

        private static CtrlMode ParseMode(string val, CtrlMode fallback)
        {
            switch (val.Trim().ToLowerInvariant())
            {
                case "tap": return CtrlMode.Tap;
                case "sticky": return CtrlMode.Sticky;
                case "toggle": return CtrlMode.Toggle;
                default: return fallback;
            }
        }

        private static int ClampInt(string val, int fallback, int min, int max)
        {
            int n;
            if (!int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return fallback;
            if (n < min) return min;
            if (n > max) return max;
            return n;
        }

        private static bool ParseBool(string val, bool fallback)
        {
            switch (val.Trim().ToLowerInvariant())
            {
                case "1": case "true": case "yes": case "on": return true;
                case "0": case "false": case "no": case "off": return false;
                default: return fallback;
            }
        }
    }
}
