using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace FingerCtrl
{
    /// <summary>Приложение в системном трее: иконка, меню, монитор датчика и контроллер правой Ctrl.</summary>
    public sealed class TrayAppContext : ApplicationContext, ITestWindowHost
    {
        private readonly NotifyIcon _tray;
        private readonly ContextMenuStrip _menu;
        private readonly Control _invoker;
        private readonly Font _boldFont;
        private readonly Config _cfg;
        private readonly WinBioMonitor _monitor;
        private readonly TouchController _controller;
        private readonly EventWaitHandle _exitEvent;
        private readonly RegisteredWaitHandle _exitWait;

        private volatile TestWindow _testWindow;
        private bool _userPaused;
        private int _lastPersistedDebounceMs;
        private readonly int[] _lastPersistedTimeoutMs = new int[3];
        private bool _sessionLocked;
        private bool _suspended;
        private bool _monitorActive;
        private string _lastMonitorError;
        private bool _errorBalloonShown;
        private int _firstTouchShown;
        private bool _exiting;

        public TrayAppContext()
        {
            AppPaths.EnsureDataDir();
            bool configExisted = File.Exists(AppPaths.ConfigFile);
            _cfg = Config.Load(AppPaths.ConfigFile);
            if (!configExisted) _cfg.Save(AppPaths.ConfigFile);
            _lastPersistedDebounceMs = _cfg.DebounceMs;
            _lastPersistedTimeoutMs[(int)CtrlMode.Tap] = _cfg.TapHoldMs;
            _lastPersistedTimeoutMs[(int)CtrlMode.Sticky] = _cfg.StickyMs;
            _lastPersistedTimeoutMs[(int)CtrlMode.Toggle] = _cfg.ToggleTimeoutMs;
            _userPaused = _cfg.Paused;

            AppLog.Info("=== FingerCtrl " + Program.Version + ": запуск === " + _cfg.Summary() + ", пауза=" + _userPaused);
            AppLog.Info("Исполняемый файл: " + Autostart.ExecutablePath);

            // Скрытый контрол для маршалинга вызовов из фоновых потоков в UI-поток.
            _invoker = new Control();
            IntPtr forceHandle = _invoker.Handle;
            GC.KeepAlive(forceHandle);
            _boldFont = new Font(SystemFonts.MenuFont, FontStyle.Bold);

            _controller = new TouchController(new Win32KeyEmitter(), _cfg);
            _controller.TouchHandled += OnTouchHandled;
            _controller.TouchDebounced += OnTouchDebounced;
            _controller.CtrlStateChanged += OnCtrlStateChanged;

            _monitor = new WinBioMonitor();
            _monitor.StateChanged += OnMonitorStateChanged;
            _monitor.Touch += OnSensorTouch;

            _menu = new ContextMenuStrip();
            _menu.Opening += (s, e) => PopulateMenu();

            _tray = new NotifyIcon();
            _tray.Icon = AppIcons.Paused;
            _tray.Text = "FingerCtrl";
            _tray.ContextMenuStrip = _menu;
            _tray.MouseClick += OnTrayMouseClick;
            _tray.Visible = true;

            _exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ExitEventName, out _);
            _exitWait = ThreadPool.RegisterWaitForSingleObject(_exitEvent,
                (state, timedOut) => Post(ExitApplication), null, Timeout.Infinite, false);

            SystemEvents.PowerModeChanged += SystemEvents_PowerModeChanged;
            SystemEvents.SessionSwitch += SystemEvents_SessionSwitch;

            UpdateUi();
            UpdateMonitoring();

            if (!configExisted)
            {
                Post(() => ShowBalloon("FingerCtrl запущен",
                    "Коснитесь датчика отпечатка — будет нажата правая Ctrl. Настройки и выход — в меню значка в трее.",
                    ToolTipIcon.Info));
            }
        }

        // ------------------------------------------------------------------ маршалинг в UI

        private void Post(Action action)
        {
            if (_exiting) return;
            try
            {
                if (_invoker.IsDisposed || !_invoker.IsHandleCreated) return;
                _invoker.BeginInvoke(action);
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private void ShowBalloon(string title, string text, ToolTipIcon icon)
        {
            if (_exiting) return;
            try
            {
                _tray.BalloonTipTitle = title;
                _tray.BalloonTipText = text;
                _tray.BalloonTipIcon = icon;
                _tray.ShowBalloonTip(2500);
            }
            catch { }
        }

        // ------------------------------------------------------------------ обработчики датчика и контроллера

        private void OnSensorTouch(TouchInfo info)
        {
            // Поток-потребитель WinBioMonitor: контроллер сам логирует и шлёт SendInput.
            _controller.HandleTouch(info);
        }

        private void OnTouchHandled(TouchInfo info, TouchResult result)
        {
            if (_testWindow != null)
            {
                Post(() => { if (_testWindow != null) _testWindow.NotifyTouch(info, result); });
            }
            if (!_cfg.NotifyFirstTouch) return;
            if (Interlocked.Exchange(ref _firstTouchShown, 1) != 0) return;
            string mode = Config.ModeTitle(_cfg.Mode);
            Post(() => ShowBalloon("FingerCtrl работает",
                "Касание датчика → правая Ctrl (" + mode + ").", ToolTipIcon.Info));
        }

        private void OnTouchDebounced(TouchInfo info, int debounceMs)
        {
            if (_testWindow == null) return;
            Post(() => { if (_testWindow != null) _testWindow.NotifyDebounced(info, debounceMs); });
        }

        private void OnCtrlStateChanged(bool down)
        {
            if (_testWindow == null) return;
            Post(() => { if (_testWindow != null) _testWindow.NotifyCtrlState(down); });
        }

        private void OnMonitorStateChanged(bool active, string error)
        {
            Post(() =>
            {
                if (_exiting) return;
                _monitorActive = active;
                _lastMonitorError = error;
                if (active)
                {
                    _errorBalloonShown = false;
                }
                else if (error != null && !_errorBalloonShown && !_userPaused && !_sessionLocked && !_suspended)
                {
                    _errorBalloonShown = true;
                    ShowBalloon("FingerCtrl: нет связи с датчиком",
                        "Не удалось запустить монитор (" + error + "). Повторяю попытки, подробности — в журнале.",
                        ToolTipIcon.Warning);
                }
                UpdateUi();
            });
        }

        // ------------------------------------------------------------------ состояние и мониторинг

        private bool EffectiveActive
        {
            get { return !_userPaused && !_sessionLocked && !_suspended; }
        }

        private void UpdateMonitoring()
        {
            if (EffectiveActive) _monitor.Start();
            else _monitor.Stop();
            UpdateUi();
        }

        private void UpdateUi()
        {
            if (_exiting) return;
            bool listening = EffectiveActive && _monitorActive;
            _tray.Icon = listening ? AppIcons.Active : AppIcons.Paused;

            string tip;
            if (_userPaused) tip = "FingerCtrl: пауза";
            else if (_suspended) tip = "FingerCtrl: ожидание (сон)";
            else if (_sessionLocked) tip = "FingerCtrl: экран заблокирован";
            else if (_monitorActive) tip = "FingerCtrl: активен — " + ShortMode(_cfg);
            else tip = "FingerCtrl: нет связи с датчиком";
            if (tip.Length > 63) tip = tip.Substring(0, 63);
            try { _tray.Text = tip; } catch { }

            if (_testWindow != null && !_testWindow.IsDisposed) _testWindow.RefreshState();
        }

        // ------------------------------------------------------------------ окно проверки

        private void OnTrayMouseClick(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) ShowTestWindow();
        }

        private void ShowTestWindow()
        {
            if (_exiting) return;
            if (_testWindow == null || _testWindow.IsDisposed)
            {
                var window = new TestWindow(this);
                window.FormClosed += (s, e) =>
                {
                    if (ReferenceEquals(_testWindow, window)) _testWindow = null;
                };
                _testWindow = window;
                window.Show();
            }
            else
            {
                if (_testWindow.WindowState == FormWindowState.Minimized)
                    _testWindow.WindowState = FormWindowState.Normal;
                _testWindow.Show();
                _testWindow.Activate();
                _testWindow.BringToFront();
            }
            _testWindow.RefreshState();
        }

        private string StatusLine()
        {
            if (_userPaused) return "Состояние: пауза";
            if (_suspended) return "Состояние: ожидание после сна";
            if (_sessionLocked) return "Состояние: экран заблокирован";
            if (_monitorActive) return "Состояние: слушает датчик · " + ShortMode(_cfg);
            return "Состояние: нет связи с датчиком";
        }

        private static string ShortMode(Config cfg)
        {
            switch (cfg.Mode)
            {
                case CtrlMode.Tap: return "тап " + cfg.TapHoldMs + " мс";
                case CtrlMode.Toggle: return "переключатель";
                default: return "удержание " + FormatMs(cfg.StickyMs);
            }
        }

        private static string ModeDescription(Config cfg)
        {
            switch (cfg.Mode)
            {
                case CtrlMode.Tap:
                    return "каждое касание — короткое нажатие правой Ctrl (" + cfg.TapHoldMs + " мс)";
                case CtrlMode.Toggle:
                    return "касание включает и выключает правую Ctrl (защитное автоснятие через " + FormatMs(cfg.ToggleTimeoutMs) + ")";
                default:
                    return "касание нажимает правую Ctrl и отпускает её через " + FormatMs(cfg.StickyMs) +
                           "; повторное касание продлевает удержание";
            }
        }

        private static string FormatMs(int ms)
        {
            if (ms < 1000) return ms + " мс";
            if (ms % 1000 == 0) return (ms / 1000) + " с";
            return (ms / 1000.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture).Replace('.', ',') + " с";
        }

        // ------------------------------------------------------------------ действия меню

        private void TogglePause()
        {
            _userPaused = !_userPaused;
            _cfg.Paused = _userPaused;
            _cfg.Save(AppPaths.ConfigFile);
            if (_userPaused) _controller.ReleaseCtrl("пауза");
            AppLog.Info(_userPaused ? "Пользователь поставил паузу" : "Пользователь снял паузу");
            UpdateMonitoring();
            ShowBalloon("FingerCtrl",
                _userPaused ? "Пауза: касания датчика не обрабатываются." : "Активен: касания датчика снова нажимают правую Ctrl.",
                _userPaused ? ToolTipIcon.Warning : ToolTipIcon.Info);
        }

        private void SetMode(CtrlMode mode)
        {
            if (_cfg.Mode == mode) return;
            _cfg.Mode = mode;
            _cfg.Save(AppPaths.ConfigFile);
            _controller.ApplyConfig(_cfg);
            AppLog.Info("Режим изменён: " + _cfg.Summary());
            UpdateUi();
            ShowBalloon("FingerCtrl", "Режим: " + ModeDescription(_cfg), ToolTipIcon.Info);
        }

        private void SetStickyMs(int ms)
        {
            if (_cfg.StickyMs == ms) return;
            _cfg.StickyMs = ms;
            _cfg.Save(AppPaths.ConfigFile);
            _controller.ApplyConfig(_cfg);
            AppLog.Info("Длительность удержания изменена: " + ms + " мс");
            UpdateUi();
            ShowBalloon("FingerCtrl", "Удержание правой Ctrl: " + FormatMs(ms) + " после касания.", ToolTipIcon.Info);
        }

        private void SetDebounceMs(int ms, bool persist)
        {
            if (ms < 0) ms = 0;
            if (ms > Config.SensitivityDebounceMaxMs) ms = Config.SensitivityDebounceMaxMs;
            bool changed = _cfg.DebounceMs != ms;
            if (changed)
            {
                _cfg.DebounceMs = ms;
                _controller.ApplyConfig(_cfg);
            }
            if (persist)
            {
                _cfg.Save(AppPaths.ConfigFile);
                if (_lastPersistedDebounceMs != ms)
                {
                    _lastPersistedDebounceMs = ms;
                    AppLog.Info("Чувствительность изменена: антидребезг " + ms + " мс");
                }
            }
            if (changed) UpdateUi();
        }

        private void SetReleaseTimeoutMs(CtrlMode mode, int ms, bool persist)
        {
            int min, max;
            switch (mode)
            {
                case CtrlMode.Tap: min = 10; max = 1000; break;
                case CtrlMode.Toggle: min = 500; max = 3600000; break;
                default: min = 50; max = 60000; break;
            }
            if (ms < min) ms = min;
            if (ms > max) ms = max;

            bool changed = false;
            switch (mode)
            {
                case CtrlMode.Tap:
                    if (_cfg.TapHoldMs != ms) { _cfg.TapHoldMs = ms; changed = true; }
                    break;
                case CtrlMode.Toggle:
                    if (_cfg.ToggleTimeoutMs != ms) { _cfg.ToggleTimeoutMs = ms; changed = true; }
                    break;
                default:
                    if (_cfg.StickyMs != ms) { _cfg.StickyMs = ms; changed = true; }
                    break;
            }
            if (changed && mode == _cfg.Mode) _controller.ApplyConfig(_cfg);
            if (persist)
            {
                _cfg.Save(AppPaths.ConfigFile);
                int idx = (int)mode;
                if (_lastPersistedTimeoutMs[idx] != ms)
                {
                    _lastPersistedTimeoutMs[idx] = ms;
                    AppLog.Info("Время отключения нажатия изменено (" + Config.ModeToString(mode) + "): " + ms + " мс");
                }
            }
            if (changed) UpdateUi();
        }

        private void ToggleAutostart()
        {
            bool current = Autostart.IsEnabled();
            bool ok = Autostart.SetEnabled(!current);
            if (ok)
            {
                ShowBalloon("FingerCtrl", !current
                    ? "Автозапуск включён: " + Autostart.Command
                    : "Автозапуск выключен.", ToolTipIcon.Info);
            }
            else
            {
                ShowBalloon("FingerCtrl", "Не удалось изменить автозапуск. Подробности в журнале.", ToolTipIcon.Warning);
            }
        }

        private void RunCheckFromMenu()
        {
            SendTestCtrl(true);
        }

        private bool SendTestCtrl(bool showBalloon)
        {
            var emitter = new Win32KeyEmitter();
            bool down = emitter.Send(true);
            bool up = emitter.Send(false);
            AppLog.Info("Проверка SendInput: down=" + down + ", up=" + up);
            if (showBalloon)
            {
                if (down && up)
                    ShowBalloon("Проверка правой Ctrl", "Правая Ctrl отправлена (нажатие и отпускание).", ToolTipIcon.Info);
                else
                    ShowBalloon("Проверка правой Ctrl", "SendInput не сработал. Подробности — в журнале.", ToolTipIcon.Warning);
            }
            return down && up;
        }

        private void OpenLog()
        {
            try
            {
                if (!File.Exists(AppLog.FilePath))
                {
                    ShowBalloon("FingerCtrl", "Журнал пока пуст.", ToolTipIcon.Info);
                    return;
                }
                Process.Start(new ProcessStartInfo(AppLog.FilePath) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                AppLog.Warn("Не удалось открыть журнал: " + ex.Message);
                ShowBalloon("FingerCtrl", "Не удалось открыть журнал: " + ex.Message, ToolTipIcon.Warning);
            }
        }

        private void OpenDataFolder()
        {
            try
            {
                AppPaths.EnsureDataDir();
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + AppPaths.DataDir + "\"") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                AppLog.Warn("Не удалось открыть папку настроек: " + ex.Message);
            }
        }

        private void ShowAbout()
        {
            string units;
            try { units = WinBioMonitor.DescribeUnits(); }
            catch (Exception ex) { units = "не удалось получить список: " + ex.Message; }

            string text =
                "FingerCtrl " + Program.Version + Environment.NewLine +
                "Правая Ctrl по касанию датчика отпечатка (без проверки совпадения отпечатка)." + Environment.NewLine + Environment.NewLine +
                "Текущий режим: " + ModeDescription(_cfg) + Environment.NewLine +
                "Чувствительность: " + Config.DebounceToSensitivity(_cfg.DebounceMs) + " % (антидребезг " + _cfg.DebounceMs + " мс)" + Environment.NewLine + Environment.NewLine +
                "Датчик:" + Environment.NewLine + units + Environment.NewLine + Environment.NewLine +
                "Настройки: " + AppPaths.ConfigFile + Environment.NewLine +
                "Журнал: " + AppPaths.LogFile + Environment.NewLine + Environment.NewLine +
                "Если целевая программа запущена от администратора, запустите FingerCtrl тоже от администратора." + Environment.NewLine +
                "Пока открыт запрос Windows Hello (вход, UAC), датчик занят системой и касания не перехватываются.";
            MessageBox.Show(text, "О программе FingerCtrl", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        // ------------------------------------------------------------------ интерфейс окна проверки

        bool ITestWindowHost.IsPaused { get { return _userPaused; } }
        bool ITestWindowHost.IsListening { get { return EffectiveActive && _monitorActive; } }
        string ITestWindowHost.StatusText { get { return StatusLine(); } }
        int ITestWindowHost.DebounceMs { get { return _cfg.DebounceMs; } }
        void ITestWindowHost.SetDebounceMs(int ms, bool persist) { SetDebounceMs(ms, persist); }
        CtrlMode ITestWindowHost.Mode { get { return _cfg.Mode; } }
        int ITestWindowHost.ReleaseTimeoutMs
        {
            get
            {
                switch (_cfg.Mode)
                {
                    case CtrlMode.Tap: return _cfg.TapHoldMs;
                    case CtrlMode.Toggle: return _cfg.ToggleTimeoutMs;
                    default: return _cfg.StickyMs;
                }
            }
        }
        void ITestWindowHost.SetReleaseTimeoutMs(CtrlMode mode, int ms, bool persist) { SetReleaseTimeoutMs(mode, ms, persist); }
        void ITestWindowHost.TogglePause() { TogglePause(); }
        bool ITestWindowHost.SendTestCtrl() { return SendTestCtrl(false); }
        void ITestWindowHost.OpenLog() { OpenLog(); }

        public void ExitApplication()
        {
            if (_exiting) return;
            _exiting = true;
            AppLog.Info("Выход из приложения");
            try { _controller.ReleaseCtrl("выход"); } catch { }
            try
            {
                SystemEvents.PowerModeChanged -= SystemEvents_PowerModeChanged;
                SystemEvents.SessionSwitch -= SystemEvents_SessionSwitch;
            }
            catch { }
            try { if (_exitWait != null) _exitWait.Unregister(null); } catch { }
            try { if (_testWindow != null) { _testWindow.Close(); _testWindow = null; } } catch { }
            try { _monitor.StateChanged -= OnMonitorStateChanged; _monitor.Touch -= OnSensorTouch; _monitor.Dispose(); } catch { }
            try { _controller.TouchHandled -= OnTouchHandled; _controller.TouchDebounced -= OnTouchDebounced; _controller.CtrlStateChanged -= OnCtrlStateChanged; _controller.Dispose(); } catch { }
            try { _tray.Visible = false; _tray.Dispose(); } catch { }
            try { _menu.Dispose(); } catch { }
            try { _boldFont.Dispose(); } catch { }
            try { _exitEvent.Dispose(); } catch { }
            try { _invoker.Dispose(); } catch { }
            ExitThread();
        }

        // ------------------------------------------------------------------ системные события

        private void SystemEvents_PowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            PowerModes mode = e.Mode;
            Post(() =>
            {
                if (_exiting) return;
                if (mode == PowerModes.Suspend)
                {
                    if (_suspended) return;
                    _suspended = true;
                    _controller.ReleaseCtrl("сон системы");
                    AppLog.Info("Система уходит в сон — останавливаю монитор (важно для Windows Hello после пробуждения)");
                    UpdateMonitoring();
                }
                else if (mode == PowerModes.Resume)
                {
                    if (!_suspended) return;
                    _suspended = false;
                    AppLog.Info("Пробуждение системы — возобновляю монитор");
                    UpdateMonitoring();
                }
            });
        }

        private void SystemEvents_SessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            SessionSwitchReason reason = e.Reason;
            Post(() =>
            {
                if (_exiting) return;
                switch (reason)
                {
                    case SessionSwitchReason.SessionLock:
                    case SessionSwitchReason.RemoteDisconnect:
                        if (_sessionLocked) return;
                        _sessionLocked = true;
                        _controller.ReleaseCtrl("блокировка/отключение сеанса");
                        AppLog.Info("Сеанс заблокирован или отключён — останавливаю монитор");
                        UpdateMonitoring();
                        break;
                    case SessionSwitchReason.SessionUnlock:
                    case SessionSwitchReason.ConsoleConnect:
                    case SessionSwitchReason.RemoteConnect:
                        if (!_sessionLocked) return;
                        _sessionLocked = false;
                        AppLog.Info("Сеанс разблокирован или подключён — возобновляю монитор");
                        UpdateMonitoring();
                        break;
                }
            });
        }

        // ------------------------------------------------------------------ меню

        private static ToolStripMenuItem Item(string text, Action onClick)
        {
            var item = new ToolStripMenuItem(text);
            item.Click += (s, e) => onClick();
            return item;
        }

        private static ToolStripMenuItem CheckItem(string text, bool isChecked, Action onClick)
        {
            var item = new ToolStripMenuItem(text);
            item.Checked = isChecked;
            item.Click += (s, e) => onClick();
            return item;
        }

        private void PopulateMenu()
        {
            _menu.Items.Clear();

            var header = new ToolStripLabel("FingerCtrl " + Program.Version + " — правая Ctrl по касанию");
            header.Font = _boldFont;
            _menu.Items.Add(header);

            var status = new ToolStripLabel(StatusLine());
            status.ForeColor = SystemColors.GrayText;
            _menu.Items.Add(status);

            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(Item("Проверка нажатия…", ShowTestWindow));
            _menu.Items.Add(new ToolStripSeparator());

            var modeMenu = new ToolStripMenuItem("Режим работы");
            modeMenu.DropDownItems.Add(CheckItem("Краткое нажатие (тап)", _cfg.Mode == CtrlMode.Tap, () => SetMode(CtrlMode.Tap)));
            modeMenu.DropDownItems.Add(CheckItem("Удержание после касания", _cfg.Mode == CtrlMode.Sticky, () => SetMode(CtrlMode.Sticky)));
            modeMenu.DropDownItems.Add(CheckItem("Переключатель (касание = вкл/выкл)", _cfg.Mode == CtrlMode.Toggle, () => SetMode(CtrlMode.Toggle)));
            _menu.Items.Add(modeMenu);

            var durMenu = new ToolStripMenuItem("Удержание Ctrl: " + FormatMs(_cfg.StickyMs));
            durMenu.Enabled = _cfg.Mode == CtrlMode.Sticky;
            int[] presets = { 300, 500, 1000, 1500, 2000, 3000, 5000 };
            foreach (int ms in presets)
            {
                int value = ms;
                durMenu.DropDownItems.Add(CheckItem(FormatMs(ms), _cfg.StickyMs == ms, () => SetStickyMs(value)));
            }
            _menu.Items.Add(durMenu);

            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(CheckItem("Пауза", _userPaused, TogglePause));
            _menu.Items.Add(CheckItem("Запускать при входе в Windows", Autostart.IsEnabled(), ToggleAutostart));
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(Item("Проверить правую Ctrl", RunCheckFromMenu));
            _menu.Items.Add(Item("Открыть журнал", OpenLog));
            _menu.Items.Add(Item("Папка настроек и журнала", OpenDataFolder));
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(Item("О программе", ShowAbout));
            _menu.Items.Add(Item("Выход", ExitApplication));
        }
    }
}
