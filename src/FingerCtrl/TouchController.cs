using System;
using System.Diagnostics;
using System.Threading;

namespace FingerCtrl
{
    public sealed class TouchResult
    {
        public bool Accepted;
        public string Action;
        public bool CtrlDown;
    }

    /// <summary>
    /// Превращает касания датчика в нажатия правой Ctrl с учётом выбранного режима.
    ///
    /// WinBio сообщает только факт касания (без «отпускания»), поэтому режимы:
    ///  - Tap:    keydown + keyup через TapHoldMs;
    ///  - Sticky: keydown, keyup через StickyMs после последнего касания (касания продлевают);
    ///  - Toggle: касание вкл/выкл, защитное автоснятие через ToggleTimeoutMs.
    /// </summary>
    public sealed class TouchController : IDisposable
    {
        private readonly object _gate = new object();
        private readonly IKeyEmitter _emit;
        private readonly Timer _timer;
        private Config _cfg;
        private bool _ctrlDown;
        private long _lastTouchTicks;
        private bool _disposed;

        /// <summary>Изменение состояния правой Ctrl: true — нажата, false — отпущена.</summary>
        public event Action<bool> CtrlStateChanged;

        /// <summary>Принятое (не отброшенное антидребезгом) касание.</summary>
        public event Action<TouchInfo, TouchResult> TouchHandled;

        /// <summary>Касание отброшено антидребезгом; второй параметр — текущий порог в мс.</summary>
        public event Action<TouchInfo, int> TouchDebounced;

        public TouchController(IKeyEmitter emitter, Config config)
        {
            if (emitter == null) throw new ArgumentNullException("emitter");
            if (config == null) throw new ArgumentNullException("config");
            _emit = emitter;
            _cfg = config.Clone();
            _timer = new Timer(OnTimer, null, Timeout.Infinite, Timeout.Infinite);
        }

        public bool IsCtrlDown
        {
            get { lock (_gate) return _ctrlDown; }
        }

        public void HandleTouch(TouchInfo info)
        {
            var result = new TouchResult();
            bool? ctrlChange = null;
            bool debounced = false;
            int debounceMs;

            lock (_gate)
            {
                if (_disposed) return;
                debounceMs = _cfg.DebounceMs;
                long now = Stopwatch.GetTimestamp();
                double sinceMs = _lastTouchTicks == 0
                    ? double.MaxValue
                    : (now - _lastTouchTicks) * 1000.0 / Stopwatch.Frequency;

                if (sinceMs < _cfg.DebounceMs)
                {
                    debounced = true;
                }
                else
                {
                    _lastTouchTicks = now;
                    result.Accepted = true;

                    switch (_cfg.Mode)
                    {
                        case CtrlMode.Tap:
                        {
                            bool newly = TryDownLocked();
                            if (newly || _ctrlDown)
                                _timer.Change(Math.Max(1, _cfg.TapHoldMs), Timeout.Infinite);
                            if (newly) ctrlChange = true;
                            result.Action = newly ? "tap:down" : (_ctrlDown ? "tap:extend" : "tap:send-failed");
                            break;
                        }
                        case CtrlMode.Sticky:
                        {
                            bool newly = TryDownLocked();
                            if (newly || _ctrlDown)
                                _timer.Change(Math.Max(1, _cfg.StickyMs), Timeout.Infinite);
                            if (newly) ctrlChange = true;
                            result.Action = newly ? "sticky:down" : (_ctrlDown ? "sticky:extend" : "sticky:send-failed");
                            break;
                        }
                        case CtrlMode.Toggle:
                        {
                            if (!_ctrlDown)
                            {
                                if (TryDownLocked())
                                {
                                    _timer.Change(Math.Max(1, _cfg.ToggleTimeoutMs), Timeout.Infinite);
                                    ctrlChange = true;
                                    result.Action = "toggle:down";
                                }
                                else
                                {
                                    result.Action = "toggle:send-failed";
                                }
                            }
                            else
                            {
                                _timer.Change(Timeout.Infinite, Timeout.Infinite);
                                _emit.Send(false);
                                _ctrlDown = false;
                                ctrlChange = false;
                                result.Action = "toggle:up";
                            }
                            break;
                        }
                    }

                    result.CtrlDown = _ctrlDown;
                }
            }

            if (debounced)
            {
                AppLog.Info(string.Format("Касание unit={0} reject={1} -> пропущено (антидребезг {2} мс)",
                    info.UnitId, info.RejectDetail, debounceMs));
                RaiseDebounced(info, debounceMs);
                return;
            }

            if (result.Accepted)
            {
                AppLog.Info(string.Format("Касание unit={0} reject={1} -> {2} (RCtrl {3})",
                    info.UnitId, info.RejectDetail, result.Action,
                    result.CtrlDown ? "нажата" : "отпущена"));
                if (ctrlChange.HasValue) RaiseCtrl(ctrlChange.Value);
                RaiseTouch(info, result);
            }
        }

        private bool TryDownLocked()
        {
            if (_ctrlDown) return false;
            if (!_emit.Send(true)) return false;
            _ctrlDown = true;
            return true;
        }

        private void OnTimer(object state)
        {
            string action;
            lock (_gate)
            {
                if (_disposed || !_ctrlDown) return;
                CtrlMode mode = _cfg.Mode;
                _emit.Send(false);
                _ctrlDown = false;
                action = mode == CtrlMode.Tap ? "tap:up"
                    : (mode == CtrlMode.Sticky ? "sticky:up" : "toggle:timeout-up");
            }
            AppLog.Info("Автоотпускание правой Ctrl (" + action + ")");
            RaiseCtrl(false);
        }

        /// <summary>Принудительно отпустить правую Ctrl (пауза, блокировка, сон, выход).</summary>
        public void ReleaseCtrl(string reason)
        {
            bool changed = false;
            lock (_gate)
            {
                if (_disposed) return;
                if (_ctrlDown)
                {
                    _timer.Change(Timeout.Infinite, Timeout.Infinite);
                    _emit.Send(false);
                    _ctrlDown = false;
                    changed = true;
                }
            }
            if (changed)
            {
                AppLog.Info("Правая Ctrl принудительно отпущена: " + reason);
                RaiseCtrl(false);
            }
        }

        /// <summary>Применить новые настройки; если Ctrl была нажата — сначала отпустить.</summary>
        public void ApplyConfig(Config cfg)
        {
            if (cfg == null) throw new ArgumentNullException("cfg");
            bool changed = false;
            lock (_gate)
            {
                if (_disposed) return;
                if (_ctrlDown)
                {
                    _timer.Change(Timeout.Infinite, Timeout.Infinite);
                    _emit.Send(false);
                    _ctrlDown = false;
                    changed = true;
                }
                _cfg = cfg.Clone();
                _lastTouchTicks = 0;
            }
            if (changed)
            {
                AppLog.Info("Правая Ctrl отпущена перед сменой настроек");
                RaiseCtrl(false);
            }
        }

        private void RaiseCtrl(bool down)
        {
            Action<bool> handler = CtrlStateChanged;
            if (handler == null) return;
            try { handler(down); }
            catch (Exception ex) { AppLog.Error("Обработчик CtrlStateChanged упал: " + ex); }
        }

        private void RaiseTouch(TouchInfo info, TouchResult result)
        {
            Action<TouchInfo, TouchResult> handler = TouchHandled;
            if (handler == null) return;
            try { handler(info, result); }
            catch (Exception ex) { AppLog.Error("Обработчик TouchHandled упал: " + ex); }
        }

        private void RaiseDebounced(TouchInfo info, int debounceMs)
        {
            Action<TouchInfo, int> handler = TouchDebounced;
            if (handler == null) return;
            try { handler(info, debounceMs); }
            catch (Exception ex) { AppLog.Error("Обработчик TouchDebounced упал: " + ex); }
        }

        public void Dispose()
        {
            ReleaseCtrl("остановка приложения");
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
            }
            _timer.Dispose();
        }
    }
}
