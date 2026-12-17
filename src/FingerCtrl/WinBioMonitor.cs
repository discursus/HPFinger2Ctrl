using System;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace FingerCtrl
{
    /// <summary>Одно событие касания датчика отпечатка (WinBio UNCLAIMED).</summary>
    public sealed class TouchInfo
    {
        public uint UnitId;
        public uint RejectDetail;
        public DateTime Time;
    }

    /// <summary>
    /// Слушает датчик отпечатка через Windows Biometric Framework (winbio.dll).
    ///
    /// Используется событие WINBIO_EVENT_FP_UNCLAIMED: оно приходит при каждом касании
    /// датчика, когда его не запросил другой клиент (например, Windows Hello), и НЕ
    /// зависит от того, совпал ли отпечаток с зарегистрированным.
    ///
    /// Проверено на HP ENVY x360 15-ee0xxx (ELAN WBF Fingerprint Sensor, USB\VID_04F3&amp;PID_0C4C):
    /// одно касание (в т.ч. удержание) даёт ровно одно событие; события «отпускания» WinBio не даёт.
    ///
    /// Потоки: супервизор открывает/переоткрывает сессию и следит за ошибками;
    /// callback WinBio только разбирает событие и кладёт его в очередь;
    /// отдельный потребитель вызывает подписчиков Touch.
    /// </summary>
    public sealed class WinBioMonitor : IDisposable
    {
        public const uint WINBIO_TYPE_FINGERPRINT = 0x00000008;
        public const uint WINBIO_POOL_SYSTEM = 1;
        public const uint WINBIO_FLAG_DEFAULT = 0;
        public const uint WINBIO_EVENT_FP_UNCLAIMED = 0x00000001;
        public const uint WINBIO_EVENT_FP_UNCLAIMED_IDENTIFY = 0x00000002;
        public const uint WINBIO_EVENT_ERROR = 0xFFFFFFFF;

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate void WinBioEventCallback(IntPtr context, int operationStatus, IntPtr winbioEvent);

        [DllImport("winbio.dll", CallingConvention = CallingConvention.Winapi)]
        private static extern int WinBioOpenSession(uint factor, uint poolType, uint flags,
            IntPtr unitArray, UIntPtr unitCount, IntPtr databaseId, out uint sessionHandle);

        [DllImport("winbio.dll", CallingConvention = CallingConvention.Winapi)]
        private static extern int WinBioCloseSession(uint sessionHandle);

        [DllImport("winbio.dll", CallingConvention = CallingConvention.Winapi)]
        private static extern int WinBioRegisterEventMonitor(uint sessionHandle, uint eventMask,
            WinBioEventCallback callback, IntPtr context);

        [DllImport("winbio.dll", CallingConvention = CallingConvention.Winapi)]
        private static extern int WinBioUnregisterEventMonitor(uint sessionHandle);

        [DllImport("winbio.dll", CallingConvention = CallingConvention.Winapi)]
        private static extern int WinBioEnumBiometricUnits(uint factor, out IntPtr unitSchemaArray, out UIntPtr unitCount);

        [DllImport("winbio.dll", CallingConvention = CallingConvention.Winapi)]
        private static extern int WinBioFree(IntPtr address);

        /// <summary>Касание датчика (вызывается из потока-потребителя, не из потока WinBio).</summary>
        public event Action<TouchInfo> Touch;

        /// <summary>Состояние монитора: active=true — слушаем; false — остановлен или ошибка (error != null).</summary>
        public event Action<bool, string> StateChanged;

        private readonly object _lifecycleGate = new object();
        private readonly ManualResetEvent _stopSignal = new ManualResetEvent(false);
        private readonly AutoResetEvent _faultSignal = new AutoResetEvent(false);
        private readonly BlockingCollection<TouchInfo> _queue =
            new BlockingCollection<TouchInfo>(new ConcurrentQueue<TouchInfo>());
        private readonly WinBioEventCallback _callback; // держим ссылку, чтобы делегат не собрал GC

        private Thread _supervisor;
        private readonly Thread _consumer;
        private bool _running;
        private bool _disposed;
        private volatile bool _active;
        private uint _session;

        public WinBioMonitor()
        {
            _callback = OnWinBioEvent;
            _consumer = new Thread(ConsumerLoop) { IsBackground = true, Name = "FingerCtrl.TouchConsumer" };
            _consumer.Start();
        }

        /// <summary>Монитор сейчас зарегистрирован и получает события.</summary>
        public bool IsActive { get { return _active; } }

        public static string Hr(int hr)
        {
            return "0x" + ((uint)hr).ToString("X8");
        }

        /// <summary>Запускает монитор (неблокирующе). Повторный вызов безопасен.</summary>
        public void Start()
        {
            lock (_lifecycleGate)
            {
                if (_disposed || _running) return;
                _running = true;
                _stopSignal.Reset();
                _supervisor = new Thread(SupervisorLoop) { IsBackground = true, Name = "FingerCtrl.WinBioSupervisor" };
                _supervisor.Start();
            }
        }

        /// <summary>Останавливает монитор и дожидается завершения потока-супервизора.</summary>
        public void Stop()
        {
            Thread t;
            lock (_lifecycleGate)
            {
                if (!_running) return;
                _running = false;
                _stopSignal.Set();
                t = _supervisor;
            }
            if (t != null && t != Thread.CurrentThread)
            {
                if (!t.Join(4000)) AppLog.Warn("WinBio: поток-супервизор не завершился за 4 с");
            }
        }

        private void SupervisorLoop()
        {
            int attempt = 0;
            while (true)
            {
                lock (_lifecycleGate) { if (!_running) break; }

                _faultSignal.Reset();
                uint session;
                int hr = WinBioOpenSession(WINBIO_TYPE_FINGERPRINT, WINBIO_POOL_SYSTEM, WINBIO_FLAG_DEFAULT,
                    IntPtr.Zero, UIntPtr.Zero, IntPtr.Zero, out session);
                if (hr != 0)
                {
                    attempt++;
                    string msg = "WinBioOpenSession: " + Hr(hr);
                    if (attempt == 1 || attempt % 10 == 0)
                        AppLog.Warn(msg + " (попытка " + attempt + ", повторим через 2 с)");
                    RaiseState(false, msg);
                    if (_stopSignal.WaitOne(2000)) break;
                    continue;
                }

                hr = WinBioRegisterEventMonitor(session, WINBIO_EVENT_FP_UNCLAIMED, _callback, IntPtr.Zero);
                if (hr != 0)
                {
                    WinBioCloseSession(session);
                    attempt++;
                    string msg = "WinBioRegisterEventMonitor: " + Hr(hr);
                    if (attempt == 1 || attempt % 10 == 0)
                        AppLog.Warn(msg + " (попытка " + attempt + ", повторим через 2 с)");
                    RaiseState(false, msg);
                    if (_stopSignal.WaitOne(2000)) break;
                    continue;
                }

                attempt = 0;
                _session = session;
                _active = true;
                AppLog.Info("WinBio: монитор событий запущен (system pool, WINBIO_EVENT_FP_UNCLAIMED)");
                RaiseState(true, null);

                int idx = WaitHandle.WaitAny(new WaitHandle[] { _stopSignal, _faultSignal });

                _active = false;
                int uhr = WinBioUnregisterEventMonitor(session);
                int chr = WinBioCloseSession(session);
                _session = 0;
                AppLog.Info(string.Format("WinBio: монитор остановлен (unregister={0}, close={1})", Hr(uhr), Hr(chr)));
                RaiseState(false, null);

                if (idx == 1)
                {
                    // Ошибка пришла из callback: небольшая пауза и переоткрываем сессию.
                    if (_stopSignal.WaitOne(1000)) break;
                    continue;
                }
                break;
            }
        }

        private void OnWinBioEvent(IntPtr context, int operationStatus, IntPtr evPtr)
        {
            uint type = 0, unit = 0, reject = 0;
            int status = operationStatus;
            try
            {
                if (evPtr != IntPtr.Zero)
                {
                    type = (uint)Marshal.ReadInt32(evPtr, 0);
                    if (type == WINBIO_EVENT_FP_UNCLAIMED)
                    {
                        unit = (uint)Marshal.ReadInt32(evPtr, 4);
                        reject = (uint)Marshal.ReadInt32(evPtr, 8);
                    }
                    else if (type == WINBIO_EVENT_ERROR)
                    {
                        int code = Marshal.ReadInt32(evPtr, 4);
                        if (status == 0) status = code;
                    }
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("WinBio: ошибка разбора события: " + ex.Message);
            }
            finally
            {
                if (evPtr != IntPtr.Zero)
                {
                    try { WinBioFree(evPtr); } catch { }
                }
            }

            if (status != 0 || type == WINBIO_EVENT_ERROR)
            {
                AppLog.Error(string.Format("WinBio: ошибка события status={0} type=0x{1:X8}", Hr(status), type));
                try { _faultSignal.Set(); } catch { }
                return;
            }

            if (type == WINBIO_EVENT_FP_UNCLAIMED)
            {
                var info = new TouchInfo { UnitId = unit, RejectDetail = reject, Time = DateTime.Now };
                try { _queue.Add(info); }
                catch (InvalidOperationException) { /* очередь закрыта при Dispose */ }
            }
            else if (evPtr != IntPtr.Zero)
            {
                AppLog.Warn(string.Format("WinBio: неожиданный тип события 0x{0:X8} — игнорируем", type));
            }
        }

        private void ConsumerLoop()
        {
            foreach (TouchInfo info in _queue.GetConsumingEnumerable())
            {
                Action<TouchInfo> handler = Touch;
                if (handler == null) continue;
                try { handler(info); }
                catch (Exception ex) { AppLog.Error("Обработчик касания упал: " + ex); }
            }
        }

        private void RaiseState(bool active, string error)
        {
            Action<bool, string> handler = StateChanged;
            if (handler == null) return;
            try { handler(active, error); }
            catch (Exception ex) { AppLog.Error("Обработчик состояния монитора упал: " + ex); }
        }

        /// <summary>Текстовое описание биометрических устройств (для «О программе» и --probe).</summary>
        public static string DescribeUnits()
        {
            var sb = new StringBuilder();
            IntPtr arr;
            UIntPtr count;
            int hr = WinBioEnumBiometricUnits(WINBIO_TYPE_FINGERPRINT, out arr, out count);
            if (hr != 0) return "WinBioEnumBiometricUnits: " + Hr(hr);
            try
            {
                int n = (int)count.ToUInt64();
                if (n == 0) return "Биометрические датчики отпечатка не найдены.";
                const int structSize = 20 + 5 * 256 * 2 + 8; // WINBIO_UNIT_SCHEMA (x64)
                for (int i = 0; i < n; i++)
                {
                    IntPtr p = IntPtr.Add(arr, i * structSize);
                    uint unitId = (uint)Marshal.ReadInt32(p, 0);
                    uint pool = (uint)Marshal.ReadInt32(p, 4);
                    uint factor = (uint)Marshal.ReadInt32(p, 8);
                    uint subtype = (uint)Marshal.ReadInt32(p, 12);
                    uint caps = (uint)Marshal.ReadInt32(p, 16);

                    string desc = ReadInlineString(p, 20 + 1 * 512);
                    string manuf = ReadInlineString(p, 20 + 2 * 512);
                    string model = ReadInlineString(p, 20 + 3 * 512);
                    string instance = ReadInlineString(p, 20 + 0 * 512);

                    sb.AppendFormat("Unit {0}: {1} ({2}){3}", unitId, desc, manuf, Environment.NewLine);
                    sb.AppendFormat("  DeviceInstanceId: {0}{1}", instance, Environment.NewLine);
                    sb.AppendFormat("  Model: {0}; Pool: {1}; Factor: 0x{2:X}; Subtype: {3} ({4}); Capabilities: 0x{5:X} [{6}]{7}",
                        model, pool, factor, subtype, SubtypeName(subtype), caps, CapsName(caps), Environment.NewLine);
                }
            }
            finally
            {
                if (arr != IntPtr.Zero) WinBioFree(arr);
            }
            return sb.ToString().TrimEnd();
        }

        private static string ReadInlineString(IntPtr basePtr, int offset)
        {
            try
            {
                string s = Marshal.PtrToStringUni(IntPtr.Add(basePtr, offset));
                return s ?? string.Empty;
            }
            catch { return string.Empty; }
        }

        private static string SubtypeName(uint subtype)
        {
            switch (subtype)
            {
                case 0: return "unknown";
                case 1: return "swipe";
                case 2: return "touch";
                default: return "0x" + subtype.ToString("X");
            }
        }

        private static string CapsName(uint caps)
        {
            string[] names = { "SENSOR", "MATCHING", "DATABASE", "PROCESSING", "ENCRYPTION", "NAVIGATION", "INDICATOR", "VIRTUAL_SENSOR", "SECURE_SENSOR", "SCP_V1", "WAKE" };
            var sb = new StringBuilder();
            for (int i = 0; i < names.Length; i++)
            {
                if ((caps & (1u << i)) == 0) continue;
                if (sb.Length > 0) sb.Append("|");
                sb.Append(names[i]);
            }
            return sb.Length == 0 ? "-" : sb.ToString();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Stop();
            try { _queue.CompleteAdding(); } catch { }
            try { if (_consumer != null && _consumer.IsAlive) _consumer.Join(1000); } catch { }
            try { _stopSignal.Dispose(); } catch { }
            try { _faultSignal.Dispose(); } catch { }
        }
    }
}
