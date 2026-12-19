using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace FingerCtrl
{
    /// <summary>Действия, которые окну проверки предоставляет приложение в трее.</summary>
    public interface ITestWindowHost
    {
        bool IsPaused { get; }
        bool IsListening { get; }
        string StatusText { get; }
        int DebounceMs { get; }
        void SetDebounceMs(int ms, bool persist);
        CtrlMode Mode { get; }
        /// <summary>Время отключения нажатия для текущего режима, мс.</summary>
        int ReleaseTimeoutMs { get; }
        void SetReleaseTimeoutMs(CtrlMode mode, int ms, bool persist);
        void TogglePause();
        bool SendTestCtrl();
        void OpenLog();
    }

    /// <summary>
    /// Небольшое окно проверки нажатия: индикатор правой Ctrl, счётчики касаний,
    /// слайдер чувствительности (антидребезга) и слайдер времени отключения нажатия.
    /// Открывается кликом по значку в трее.
    /// </summary>
    public sealed class TestWindow : Form
    {
        private static readonly Color Green = Color.FromArgb(46, 204, 113);
        private static readonly Color GreenDark = Color.FromArgb(30, 150, 80);
        private static readonly Color GreenLight = Color.FromArgb(88, 214, 141);
        private static readonly Color Amber = Color.FromArgb(243, 156, 18);
        private static readonly Color AmberDark = Color.FromArgb(190, 110, 0);
        private static readonly Color GrayFill = Color.FromArgb(228, 232, 235);
        private static readonly Color GrayBorder = Color.FromArgb(176, 186, 194);
        private static readonly Color GrayText = Color.FromArgb(96, 108, 118);
        private static readonly Color TextNeutral = Color.FromArgb(60, 72, 82);
        private static readonly Color TextGreen = Color.FromArgb(26, 122, 64);
        private static readonly Color TextAmber = Color.FromArgb(176, 98, 0);
        private static readonly Color TextRed = Color.FromArgb(180, 40, 40);

        private readonly ITestWindowHost _host;
        private readonly IndicatorPanel _indicator;
        private readonly Label _statusLabel;
        private readonly Label _stateLabel;
        private readonly Label _statsLabel;
        private readonly Label _lastLabel;
        private readonly Label _sensitivityValue;
        private readonly TrackBar _sensitivity;
        private readonly GroupBox _releaseGroup;
        private readonly TrackBar _releaseSlider;
        private readonly Label _releaseValue;
        private readonly Label _releaseHint;
        private readonly Button _pauseButton;
        private readonly Button _checkButton;
        private readonly Button _resetButton;
        private readonly Button _closeButton;
        private readonly CheckBox _topMostCheck;
        private readonly LinkLabel _logLink;
        private readonly Timer _uiTimer;
        private readonly Timer _saveTimer;
        private readonly Timer _releaseSaveTimer;
        private readonly ToolTip _toolTip;

        private bool _updating;
        private bool _ctrlDown;
        private int _accepted;
        private int _filtered;
        private string _lastAction;
        private DateTime _lastTouchTime;
        private long _pressStartTicks;
        private int _lastPressMs = -1;
        private long _flashUntilTicks;
        private long _filteredUntilTicks;
        private long _messageUntilTicks;
        private CtrlMode _shownMode = (CtrlMode)(-1);
        private bool _releaseDirty;
        private CtrlMode _releaseDirtyMode;
        private int _releaseDirtyMs;

        public TestWindow(ITestWindowHost host)
        {
            if (host == null) throw new ArgumentNullException("host");
            _host = host;

            SuspendLayout();
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96F, 96F);
            Text = "FingerCtrl " + Program.Version + " — проверка нажатия";
            Icon = AppIcons.Active;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(440, 660);
            MinimumSize = new Size(420, 620);
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = true;
            KeyPreview = true;
            TopMost = true;
            BackColor = SystemColors.Window;
            Font = SystemFonts.MessageBoxFont;

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 9,
                Padding = new Padding(12, 10, 12, 10),
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));    // 0: состояние монитора
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); // 1: индикатор
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));    // 2: крупная надпись
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));    // 3: счётчики
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));    // 4: последнее событие
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));    // 5: чувствительность
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));    // 6: время отключения нажатия
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));    // 7: кнопки
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));    // 8: поверх окон / журнал

            _statusLabel = new Label
            {
                AutoSize = true,
                Dock = DockStyle.Fill,
                ForeColor = SystemColors.GrayText,
                Margin = new Padding(3, 0, 3, 0),
                Text = "Состояние: …",
            };
            root.Controls.Add(_statusLabel, 0, 0);

            _indicator = new IndicatorPanel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(3, 6, 3, 6),
                MinimumSize = new Size(120, 120),
            };
            root.Controls.Add(_indicator, 0, 1);

            _stateLabel = new Label
            {
                AutoSize = true,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font(Font.FontFamily, 12.5f, FontStyle.Bold),
                ForeColor = TextNeutral,
                Margin = new Padding(3, 0, 3, 2),
                Text = "Коснитесь датчика отпечатка",
            };
            root.Controls.Add(_stateLabel, 0, 2);

            _statsLabel = new Label
            {
                AutoSize = true,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = TextNeutral,
                Margin = new Padding(3, 4, 3, 0),
                Text = "Принято: 0 · отфильтровано: 0",
            };
            root.Controls.Add(_statsLabel, 0, 3);

            _lastLabel = new Label
            {
                AutoSize = true,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = SystemColors.GrayText,
                Margin = new Padding(3, 2, 3, 0),
                Text = "Последнее: —",
            };
            root.Controls.Add(_lastLabel, 0, 4);

            var sensGroup = new GroupBox
            {
                Text = "Чувствительность",
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(10, 4, 10, 6),
                Margin = new Padding(3, 10, 3, 3),
            };
            var sensLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = 3,
                Margin = new Padding(0),
            };
            sensLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            sensLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            sensLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            sensLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            _sensitivity = new TrackBar
            {
                Dock = DockStyle.Fill,
                Minimum = 0,
                Maximum = 100,
                TickFrequency = 10,
                SmallChange = 1,
                LargeChange = 10,
                TickStyle = TickStyle.BottomRight,
                AutoSize = false,
                Height = 42,
                Margin = new Padding(3, 0, 3, 0),
            };
            _sensitivity.ValueChanged += OnSensitivityChanged;
            sensLayout.Controls.Add(_sensitivity, 0, 0);

            _sensitivityValue = new Label
            {
                AutoSize = true,
                Dock = DockStyle.Fill,
                ForeColor = TextNeutral,
                Margin = new Padding(3, 0, 3, 0),
                Text = "Чувствительность: …",
            };
            sensLayout.Controls.Add(_sensitivityValue, 0, 1);

            var hint = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                Height = 34,
                ForeColor = SystemColors.GrayText,
                Margin = new Padding(3, 2, 3, 0),
                Text = "100 % — без задержки; 0 % — игнорировать повторные касания в течение 500 мс.",
            };
            sensLayout.Controls.Add(hint, 0, 2);
            sensGroup.Controls.Add(sensLayout);
            root.Controls.Add(sensGroup, 0, 5);

            _releaseGroup = new GroupBox
            {
                Text = "Время отключения нажатия",
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(10, 4, 10, 6),
                Margin = new Padding(3, 10, 3, 3),
            };
            var releaseLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = 3,
                Margin = new Padding(0),
            };
            releaseLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            releaseLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            releaseLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            releaseLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            _releaseSlider = new TrackBar
            {
                Dock = DockStyle.Fill,
                TickStyle = TickStyle.BottomRight,
                AutoSize = false,
                Height = 42,
                Margin = new Padding(3, 0, 3, 0),
            };
            _releaseSlider.ValueChanged += OnReleaseChanged;
            releaseLayout.Controls.Add(_releaseSlider, 0, 0);

            _releaseValue = new Label
            {
                AutoSize = true,
                Dock = DockStyle.Fill,
                ForeColor = TextNeutral,
                Margin = new Padding(3, 0, 3, 0),
                Text = "Отключение: …",
            };
            releaseLayout.Controls.Add(_releaseValue, 0, 1);

            _releaseHint = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                Height = 34,
                ForeColor = SystemColors.GrayText,
                Margin = new Padding(3, 2, 3, 0),
                Text = "",
            };
            releaseLayout.Controls.Add(_releaseHint, 0, 2);
            _releaseGroup.Controls.Add(releaseLayout);
            root.Controls.Add(_releaseGroup, 0, 6);

            var buttons = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                ColumnCount = 4,
                RowCount = 1,
                Margin = new Padding(0, 10, 0, 0),
            };
            for (int i = 0; i < 4; i++) buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
            _pauseButton = MakeButton("Пауза");
            _checkButton = MakeButton("Проверить Ctrl");
            _resetButton = MakeButton("Сброс");
            _closeButton = MakeButton("Закрыть");
            _pauseButton.Click += (s, e) => { _host.TogglePause(); RefreshState(); };
            _checkButton.Click += OnCheckClick;
            _resetButton.Click += OnResetClick;
            _closeButton.Click += (s, e) => Close();
            buttons.Controls.Add(_pauseButton, 0, 0);
            buttons.Controls.Add(_checkButton, 1, 0);
            buttons.Controls.Add(_resetButton, 2, 0);
            buttons.Controls.Add(_closeButton, 3, 0);
            root.Controls.Add(buttons, 0, 7);

            var bottom = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Margin = new Padding(0, 8, 0, 0),
            };
            _topMostCheck = new CheckBox
            {
                Text = "Поверх других окон",
                AutoSize = true,
                Checked = true,
                Margin = new Padding(3, 3, 14, 0),
            };
            _topMostCheck.CheckedChanged += (s, e) => TopMost = _topMostCheck.Checked;
            _logLink = new LinkLabel
            {
                Text = "Открыть журнал",
                AutoSize = true,
                Margin = new Padding(3, 4, 3, 0),
            };
            _logLink.LinkClicked += (s, e) => _host.OpenLog();
            bottom.Controls.Add(_topMostCheck);
            bottom.Controls.Add(_logLink);
            root.Controls.Add(bottom, 0, 8);

            Controls.Add(root);

            _uiTimer = new Timer { Interval = 50 };
            _uiTimer.Tick += (s, e) => UpdateVisualState();
            _saveTimer = new Timer { Interval = 400 };
            _saveTimer.Tick += (s, e) => { _saveTimer.Stop(); _host.SetDebounceMs(CurrentDebounceMs, true); };
            _releaseSaveTimer = new Timer { Interval = 400 };
            _releaseSaveTimer.Tick += (s, e) =>
            {
                _releaseSaveTimer.Stop();
                FlushReleaseSave();
            };
            _toolTip = new ToolTip();
            _toolTip.SetToolTip(_sensitivity, "100 % — без антидребезга (0 мс); 0 % — игнорировать повторные касания 500 мс.");
            _toolTip.SetToolTip(_releaseSlider,
                "Для тапа — сколько держать правую Ctrl; для удержания — через сколько отпустить после последнего касания; " +
                "для переключателя — защитное автоснятие.");
            _toolTip.SetToolTip(_statusLabel, "Правый клик по значку в трее — меню режимов и настроек.");

            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };

            _updating = true;
            _sensitivity.Value = Config.DebounceToSensitivity(_host.DebounceMs);
            _updating = false;

            ResumeLayout(false);
            PerformLayout();

            RefreshState();
            _uiTimer.Start();
        }

        private static Button MakeButton(string text)
        {
            return new Button
            {
                Text = text,
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                MinimumSize = new Size(0, 30),
                Margin = new Padding(3, 0, 3, 0),
                UseVisualStyleBackColor = true,
            };
        }

        private int CurrentDebounceMs
        {
            get { return Config.SensitivityToDebounce(_sensitivity.Value); }
        }

        private int CurrentReleaseMs
        {
            get { return Config.ReleaseSliderToMs(_shownMode, _releaseSlider.Value); }
        }

        /// <summary>Обновить состояние монитора, текст кнопок и положение слайдера.</summary>
        public void RefreshState()
        {
            if (IsDisposed || Disposing) return;

            _statusLabel.Text = _host.StatusText;
            _statusLabel.ForeColor = _host.IsPaused ? TextAmber
                : _host.IsListening ? TextGreen : TextRed;
            _pauseButton.Text = _host.IsPaused ? "Продолжить" : "Пауза";
            Icon = _host.IsPaused ? AppIcons.Paused : AppIcons.Active;

            int debounce = _host.DebounceMs;
            int percent = Config.DebounceToSensitivity(debounce);
            if (_sensitivity.Value != percent)
            {
                _updating = true;
                _sensitivity.Value = percent;
                _updating = false;
            }
            UpdateSensitivityLabel(debounce);

            CtrlMode mode = _host.Mode;
            int releaseMs = _host.ReleaseTimeoutMs;
            if (mode != _shownMode)
            {
                FlushReleaseSave();
                _shownMode = mode;
                ApplyReleaseSliderRange(mode, releaseMs);
            }
            else
            {
                int slider = Config.ReleaseMsToSlider(mode, releaseMs);
                if (_releaseSlider.Value != slider)
                {
                    _updating = true;
                    _releaseSlider.Value = slider;
                    _updating = false;
                }
                UpdateReleaseLabel(mode, releaseMs);
            }
            UpdateStats();
            UpdateVisualState();
        }

        // ------------------------------------------------------------------ события контроллера (вызываются в UI-потоке)

        public void NotifyCtrlState(bool down)
        {
            if (IsDisposed || Disposing) return;
            DateTime now = DateTime.UtcNow;
            _ctrlDown = down;
            if (down)
            {
                _pressStartTicks = now.Ticks;
                _flashUntilTicks = now.AddMilliseconds(500).Ticks;
                SetStateMessage("Правая Ctrl нажата", TextGreen, 0);
            }
            else
            {
                if (_pressStartTicks != 0)
                {
                    _lastPressMs = (int)Math.Round((now.Ticks - _pressStartTicks) / (double)TimeSpan.TicksPerMillisecond);
                    _pressStartTicks = 0;
                }
                UpdateActionOnCtrlUp();
                SetStateMessage("Правая Ctrl отпущена", TextNeutral, 1500);
            }
            UpdateStats();
            UpdateVisualState();
        }

        public void NotifyTouch(TouchInfo info, TouchResult result)
        {
            if (IsDisposed || Disposing) return;
            _accepted++;
            _lastTouchTime = info.Time;
            _lastAction = ActionTitle(result.Action);
            DateTime now = DateTime.UtcNow;
            bool failed = result.Action != null && result.Action.IndexOf("send-failed", StringComparison.Ordinal) >= 0;
            if (failed)
            {
                _filteredUntilTicks = now.AddMilliseconds(500).Ticks;
                SetStateMessage("SendInput не сработал — подробности в журнале", TextRed, 2500);
            }
            else
            {
                _flashUntilTicks = now.AddMilliseconds(500).Ticks;
                SetStateMessage(result.CtrlDown ? "Правая Ctrl нажата" : "Правая Ctrl отпущена",
                    result.CtrlDown ? TextGreen : TextNeutral, 1500);
            }
            UpdateStats();
            UpdateVisualState();
        }

        public void NotifyDebounced(TouchInfo info, int debounceMs)
        {
            if (IsDisposed || Disposing) return;
            _filtered++;
            _lastTouchTime = info.Time;
            _lastAction = "касание отфильтровано (антидребезг " + debounceMs + " мс)";
            _filteredUntilTicks = DateTime.UtcNow.AddMilliseconds(500).Ticks;
            SetStateMessage("Касание отфильтровано: антидребезг " + debounceMs + " мс", TextAmber, 1800);
            UpdateStats();
            UpdateVisualState();
        }

        // ------------------------------------------------------------------ внутренняя логика окна

        private void OnSensitivityChanged(object sender, EventArgs e)
        {
            if (_updating) return;
            int debounce = CurrentDebounceMs;
            UpdateSensitivityLabel(debounce);
            _host.SetDebounceMs(debounce, false);
            _saveTimer.Stop();
            _saveTimer.Start();
        }

        private void OnReleaseChanged(object sender, EventArgs e)
        {
            if (_updating) return;
            int ms = CurrentReleaseMs;
            UpdateReleaseLabel(_shownMode, ms);
            _releaseDirty = true;
            _releaseDirtyMode = _shownMode;
            _releaseDirtyMs = ms;
            _host.SetReleaseTimeoutMs(_shownMode, ms, false);
            _releaseSaveTimer.Stop();
            _releaseSaveTimer.Start();
        }

        private void FlushReleaseSave()
        {
            if (_releaseSaveTimer != null && _releaseSaveTimer.Enabled) _releaseSaveTimer.Stop();
            if (!_releaseDirty) return;
            _releaseDirty = false;
            _host.SetReleaseTimeoutMs(_releaseDirtyMode, _releaseDirtyMs, true);
        }

        private void ApplyReleaseSliderRange(CtrlMode mode, int ms)
        {
            int min = Config.ReleaseSliderMin(mode);
            int max = Config.ReleaseSliderMax(mode);
            int slider = Config.ReleaseMsToSlider(mode, ms);
            _updating = true;
            _releaseSlider.Minimum = min;
            _releaseSlider.Maximum = max;
            switch (mode)
            {
                case CtrlMode.Tap:
                    _releaseSlider.SmallChange = 5;
                    _releaseSlider.LargeChange = 20;
                    _releaseSlider.TickFrequency = 100;
                    break;
                case CtrlMode.Toggle:
                    _releaseSlider.SmallChange = 1;
                    _releaseSlider.LargeChange = 10;
                    _releaseSlider.TickFrequency = 30;
                    break;
                default:
                    _releaseSlider.SmallChange = 50;
                    _releaseSlider.LargeChange = 500;
                    _releaseSlider.TickFrequency = 5000;
                    break;
            }
            _releaseSlider.Value = slider;
            _updating = false;
            UpdateReleaseLabel(mode, ms);
        }

        private void UpdateReleaseLabel(CtrlMode mode, int ms)
        {
            switch (mode)
            {
                case CtrlMode.Tap:
                    _releaseValue.Text = "Отключение через " + FormatDuration(ms) + " после касания (тап)";
                    _releaseHint.Text = "10–1000 мс: сколько держать правую Ctrl после касания.";
                    break;
                case CtrlMode.Toggle:
                    _releaseValue.Text = "Автоснятие через " + FormatDuration(ms);
                    _releaseHint.Text = "1–300 с: защитное автоснятие, если переключатель забыли выключить.";
                    break;
                default:
                    _releaseValue.Text = "Отключение через " + FormatDuration(ms) + " после последнего касания";
                    _releaseHint.Text = "50 мс – 60 с: через сколько отпустить правую Ctrl после последнего касания; новое касание продлевает.";
                    break;
            }
        }

        private static string FormatDuration(int ms)
        {
            if (ms < 1000) return ms + " мс";
            if (ms % 1000 == 0) return (ms / 1000) + " с";
            return (ms / 1000.0).ToString("0.0", CultureInfo.InvariantCulture).Replace('.', ',') + " с";
        }

        private void OnCheckClick(object sender, EventArgs e)
        {
            bool ok = _host.SendTestCtrl();
            DateTime now = DateTime.UtcNow;
            if (ok)
            {
                _flashUntilTicks = now.AddMilliseconds(500).Ticks;
                SetStateMessage("Правая Ctrl отправлена (down + up)", TextGreen, 1800);
            }
            else
            {
                _filteredUntilTicks = now.AddMilliseconds(500).Ticks;
                SetStateMessage("SendInput не сработал — подробности в журнале", TextRed, 2500);
            }
            UpdateVisualState();
        }

        private void OnResetClick(object sender, EventArgs e)
        {
            _accepted = 0;
            _filtered = 0;
            _lastAction = null;
            _lastTouchTime = default(DateTime);
            _lastPressMs = -1;
            _pressStartTicks = 0;
            UpdateStats();
            SetStateMessage("Счётчики сброшены", TextNeutral, 1200);
            UpdateVisualState();
        }

        private void UpdateSensitivityLabel(int debounceMs)
        {
            int percent = Config.DebounceToSensitivity(debounceMs);
            string debounce = debounceMs <= 0 ? "без антидребезга" : "антидребезг " + debounceMs + " мс";
            _sensitivityValue.Text = "Чувствительность: " + percent + " % · " + debounce;
        }

        private void UpdateStats()
        {
            string press = _lastPressMs >= 0 ? " · нажатие " + _lastPressMs + " мс" : "";
            _statsLabel.Text = "Принято: " + _accepted + " · отфильтровано: " + _filtered + press;
            string last = _lastAction ?? "—";
            if (_lastTouchTime != default(DateTime))
                last += " · " + _lastTouchTime.ToString("HH:mm:ss");
            _lastLabel.Text = "Последнее: " + last;
        }

        private void SetStateMessage(string text, Color color, int holdMs)
        {
            _stateLabel.Text = text;
            _stateLabel.ForeColor = color;
            _messageUntilTicks = holdMs > 0
                ? DateTime.UtcNow.AddMilliseconds(holdMs).Ticks
                : 0;
        }

        private void EnsureStateMessage(string text, Color color)
        {
            if (_stateLabel.Text == text && _stateLabel.ForeColor == color) return;
            _stateLabel.Text = text;
            _stateLabel.ForeColor = color;
        }

        private void UpdateActionOnCtrlUp()
        {
            switch (_lastAction)
            {
                case "тап: нажата":
                case "тап: продлена":
                    _lastAction = "тап: отпущена";
                    break;
                case "удержание: нажата":
                case "удержание: продлена":
                    _lastAction = "удержание: отпущена";
                    break;
                case "переключатель: включена":
                    _lastAction = "переключатель: автоснятие";
                    break;
            }
        }

        private void UpdateVisualState()
        {
            if (IsDisposed || Disposing) return;
            long now = DateTime.UtcNow.Ticks;
            bool flash = now < _flashUntilTicks;
            bool filtered = now < _filteredUntilTicks;

            if (_ctrlDown)
                _indicator.SetState(Green, GreenDark, Color.White, "RCtrl", "нажата");
            else if (flash)
                _indicator.SetState(GreenLight, GreenDark, Color.White, "RCtrl", "нажата");
            else if (filtered)
                _indicator.SetState(Amber, AmberDark, Color.White, "!", "фильтр");
            else if (_host.IsPaused)
                _indicator.SetState(GrayFill, GrayBorder, GrayText, "RCtrl", "пауза");
            else if (!_host.IsListening)
                _indicator.SetState(GrayFill, GrayBorder, GrayText, "RCtrl", "нет связи");
            else
                _indicator.SetState(GrayFill, GrayBorder, GrayText, "RCtrl", "ожидание");

            if (!_ctrlDown && !flash && !filtered && (now >= _messageUntilTicks))
            {
                if (_host.IsPaused) EnsureStateMessage("Пауза: касания не обрабатываются", TextAmber);
                else if (!_host.IsListening) EnsureStateMessage("Нет связи с датчиком", TextRed);
                else EnsureStateMessage("Коснитесь датчика отпечатка", TextNeutral);
            }
        }

        private static string ActionTitle(string action)
        {
            if (string.IsNullOrEmpty(action)) return "касание";
            switch (action)
            {
                case "tap:down": return "тап: нажата";
                case "tap:extend": return "тап: продлена";
                case "tap:up": return "тап: отпущена";
                case "tap:send-failed": return "тап: SendInput не сработал";
                case "sticky:down": return "удержание: нажата";
                case "sticky:extend": return "удержание: продлена";
                case "sticky:up": return "удержание: отпущена";
                case "sticky:send-failed": return "удержание: SendInput не сработал";
                case "toggle:down": return "переключатель: включена";
                case "toggle:up": return "переключатель: выключена";
                case "toggle:timeout-up": return "переключатель: автоснятие";
                case "toggle:send-failed": return "переключатель: SendInput не сработал";
                default: return action;
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_saveTimer != null && _saveTimer.Enabled)
            {
                _saveTimer.Stop();
                _host.SetDebounceMs(CurrentDebounceMs, true);
            }
            FlushReleaseSave();
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (_uiTimer != null) { _uiTimer.Stop(); _uiTimer.Dispose(); }
            if (_saveTimer != null) { _saveTimer.Dispose(); }
            if (_releaseSaveTimer != null) { _releaseSaveTimer.Dispose(); }
            if (_toolTip != null) _toolTip.Dispose();
            base.OnFormClosed(e);
        }

        // ------------------------------------------------------------------ индикатор

        private sealed class IndicatorPanel : Panel
        {
            private Color _fill = GrayFill;
            private Color _border = GrayBorder;
            private Color _text = GrayText;
            private string _caption = "RCtrl";
            private string _sub = "ожидание";

            public IndicatorPanel()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint
                       | ControlStyles.OptimizedDoubleBuffer
                       | ControlStyles.UserPaint
                       | ControlStyles.ResizeRedraw, true);
                BackColor = SystemColors.Window;
            }

            public void SetState(Color fill, Color border, Color text, string caption, string sub)
            {
                if (_fill.ToArgb() == fill.ToArgb()
                    && _border.ToArgb() == border.ToArgb()
                    && _text.ToArgb() == text.ToArgb()
                    && _caption == caption
                    && _sub == sub)
                    return;
                _fill = fill;
                _border = border;
                _text = text;
                _caption = caption;
                _sub = sub;
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

                int d = Math.Min(ClientSize.Width, ClientSize.Height) - 18;
                if (d < 32) return;
                int x = (ClientSize.Width - d) / 2;
                int y = (ClientSize.Height - d) / 2;
                var rect = new Rectangle(x, y, d, d);

                using (var shadow = new SolidBrush(Color.FromArgb(26, 0, 0, 0)))
                    g.FillEllipse(shadow, new Rectangle(x + 2, y + 4, d, d));

                using (var brush = new LinearGradientBrush(rect, Lighten(_fill, 0.18f), _fill, LinearGradientMode.ForwardDiagonal))
                    g.FillEllipse(brush, rect);
                using (var pen = new Pen(_border, Math.Max(2f, d / 55f)))
                    g.DrawEllipse(pen, rect);

                var inner = Rectangle.Inflate(rect, -(int)(d * 0.08f), -(int)(d * 0.08f));
                using (var innerPen = new Pen(Color.FromArgb(60, 255, 255, 255), Math.Max(1f, d / 80f)))
                    g.DrawEllipse(innerPen, inner);

                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    using (var capFont = new Font("Segoe UI", d * 0.23f, FontStyle.Bold, GraphicsUnit.Pixel))
                    using (var capBrush = new SolidBrush(_text))
                    {
                        var capRect = new RectangleF(rect.X, rect.Y - d * 0.06f, rect.Width, rect.Height);
                        g.DrawString(_caption, capFont, capBrush, capRect, sf);
                    }
                    if (!string.IsNullOrEmpty(_sub))
                    {
                        using (var subFont = new Font("Segoe UI", d * 0.085f, FontStyle.Regular, GraphicsUnit.Pixel))
                        using (var subBrush = new SolidBrush(Color.FromArgb(220, _text)))
                        {
                            var subRect = new RectangleF(rect.X, rect.Y + d * 0.21f, rect.Width, rect.Height);
                            g.DrawString(_sub, subFont, subBrush, subRect, sf);
                        }
                    }
                }
            }

            private static Color Lighten(Color c, float amount)
            {
                int r = c.R + (int)((255 - c.R) * amount);
                int g = c.G + (int)((255 - c.G) * amount);
                int b = c.B + (int)((255 - c.B) * amount);
                return Color.FromArgb(c.A, Math.Min(255, r), Math.Min(255, g), Math.Min(255, b));
            }
        }
    }
}
