using System;
using System.Runtime.InteropServices;
using System.Threading;

static class Probe
{
    const uint WINBIO_TYPE_FINGERPRINT = 0x00000008;
    const uint WINBIO_POOL_SYSTEM = 1;
    const uint WINBIO_FLAG_DEFAULT = 0;
    const uint WINBIO_FLAG_RAW = 0x0001;
    const uint WINBIO_EVENT_FP_UNCLAIMED = 0x00000001;
    const uint WINBIO_EVENT_FP_UNCLAIMED_IDENTIFY = 0x00000002;
    const uint WINBIO_EVENT_ERROR = 0xFFFFFFFF;

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    delegate void EventCallback(IntPtr context, int operationStatus, IntPtr winbioEvent);

    [DllImport("winbio.dll", CallingConvention = CallingConvention.Winapi)]
    static extern int WinBioEnumBiometricUnits(uint factor, out IntPtr unitSchemaArray, out UIntPtr unitCount);

    [DllImport("winbio.dll", CallingConvention = CallingConvention.Winapi)]
    static extern int WinBioOpenSession(uint factor, uint poolType, uint flags, IntPtr unitArray, UIntPtr unitCount, IntPtr databaseId, out uint sessionHandle);

    [DllImport("winbio.dll", CallingConvention = CallingConvention.Winapi)]
    static extern int WinBioCloseSession(uint sessionHandle);

    [DllImport("winbio.dll", CallingConvention = CallingConvention.Winapi)]
    static extern int WinBioRegisterEventMonitor(uint sessionHandle, uint eventMask, EventCallback callback, IntPtr context);

    [DllImport("winbio.dll", CallingConvention = CallingConvention.Winapi)]
    static extern int WinBioUnregisterEventMonitor(uint sessionHandle);

    [DllImport("winbio.dll", CallingConvention = CallingConvention.Winapi)]
    static extern int WinBioFree(IntPtr address);

    [DllImport("winbio.dll", CallingConvention = CallingConvention.Winapi)]
    static extern int WinBioCaptureSample(uint sessionHandle, uint purpose, uint flags, out uint unitId, out IntPtr sample, out UIntPtr sampleSize, out uint rejectDetail);

    [DllImport("winbio.dll", CallingConvention = CallingConvention.Winapi)]
    static extern int WinBioMonitorPresence(uint sessionHandle, uint unitId);

    static EventCallback _cb;
    static int _eventCount;

    static string Hr(int hr) { return string.Format("0x{0:X8}", hr); }

    static void OnEvent(IntPtr ctx, int status, IntPtr evPtr)
    {
        try
        {
            int n = Interlocked.Increment(ref _eventCount);
            Console.WriteLine("[{0:HH:mm:ss.fff}] CALLBACK #{1} status={2}", DateTime.Now, n, Hr(status));
            if (evPtr == IntPtr.Zero) { Console.WriteLine("  event=NULL"); return; }
            uint type = (uint)Marshal.ReadInt32(evPtr, 0);
            if (type == WINBIO_EVENT_FP_UNCLAIMED)
            {
                uint unit = (uint)Marshal.ReadInt32(evPtr, 4);
                uint reject = (uint)Marshal.ReadInt32(evPtr, 8);
                Console.WriteLine("  type=UNCLAIMED unit={0} reject={1}", unit, reject);
            }
            else if (type == WINBIO_EVENT_FP_UNCLAIMED_IDENTIFY)
            {
                uint unit = (uint)Marshal.ReadInt32(evPtr, 4);
                uint idType = (uint)Marshal.ReadInt32(evPtr, 8);
                uint reject = (uint)Marshal.ReadInt32(evPtr, 88);
                byte sub = Marshal.ReadByte(evPtr, 84);
                Console.WriteLine("  type=UNCLAIMED_IDENTIFY unit={0} idType={1} sub={2} reject={3}", unit, idType, sub, reject);
            }
            else if (type == WINBIO_EVENT_ERROR)
            {
                int err = Marshal.ReadInt32(evPtr, 4);
                Console.WriteLine("  type=ERROR code={0}", Hr(err));
            }
            else
            {
                Console.WriteLine("  type=0x{0:X8}", type);
            }
            WinBioFree(evPtr);
        }
        catch (Exception ex) { Console.WriteLine("callback exception: " + ex); }
    }

    static void Main(string[] args)
    {
        int seconds = args.Length > 0 ? int.Parse(args[0]) : 30;
        bool doCapture = args.Length > 1 && args[1] == "capture";
        bool identify = args.Length > 2 && args[2] == "identify";
        uint mask = identify ? WINBIO_EVENT_FP_UNCLAIMED_IDENTIFY : WINBIO_EVENT_FP_UNCLAIMED;
        Console.OutputEncoding = System.Text.Encoding.UTF8;

        Console.WriteLine("=== Open session (SYSTEM, DEFAULT) ===");
        uint session;
        int hr = WinBioOpenSession(WINBIO_TYPE_FINGERPRINT, WINBIO_POOL_SYSTEM, WINBIO_FLAG_DEFAULT, IntPtr.Zero, UIntPtr.Zero, IntPtr.Zero, out session);
        Console.WriteLine("WinBioOpenSession hr={0} session=0x{1:X}", Hr(hr), session);
        if (hr != 0) return;

        Console.WriteLine("=== Register event monitor mask=0x{0:X} ===", mask);
        _cb = OnEvent;
        hr = WinBioRegisterEventMonitor(session, mask, _cb, IntPtr.Zero);
        Console.WriteLine("WinBioRegisterEventMonitor hr={0}", Hr(hr));
        if (hr != 0) { WinBioCloseSession(session); return; }

        if (doCapture)
        {
            Console.WriteLine("=== Trying WinBioCaptureSample on a RAW session in background ===");
            Thread t = new Thread(() =>
            {
                try
                {
                    uint s2;
                    int h = WinBioOpenSession(WINBIO_TYPE_FINGERPRINT, WINBIO_POOL_SYSTEM, WINBIO_FLAG_RAW, IntPtr.Zero, UIntPtr.Zero, IntPtr.Zero, out s2);
                    Console.WriteLine("[{0:HH:mm:ss.fff}] RAW open hr={1} session=0x{2:X}", DateTime.Now, Hr(h), s2);
                    if (h != 0) return;
                    uint unit; IntPtr sample; UIntPtr size; uint reject;
                    Console.WriteLine("[{0:HH:mm:ss.fff}] CaptureSample calling...", DateTime.Now);
                    h = WinBioCaptureSample(s2, 0 /*NO_PURPOSE*/, 0x20 /*DATA_FLAG_RAW*/, out unit, out sample, out size, out reject);
                    Console.WriteLine("[{0:HH:mm:ss.fff}] CaptureSample hr={1} unit={2} size={3} reject={4}", DateTime.Now, Hr(h), unit, size.ToUInt64(), reject);
                    if (sample != IntPtr.Zero) WinBioFree(sample);
                    WinBioCloseSession(s2);
                }
                catch (Exception ex) { Console.WriteLine("capture thread ex: " + ex); }
            });
            t.IsBackground = true;
            t.Start();
        }

        Console.WriteLine("Listening {0}s. TOUCH THE FINGERPRINT SENSOR NOW...", seconds);
        for (int i = 0; i < seconds; i++)
        {
            Thread.Sleep(1000);
            if (i % 5 == 4) Console.WriteLine("[{0:HH:mm:ss}] ... waiting, events={1}", DateTime.Now, _eventCount);
        }

        Console.WriteLine("Unregister hr={0}", Hr(WinBioUnregisterEventMonitor(session)));
        Console.WriteLine("Close hr={0}", Hr(WinBioCloseSession(session)));
        Console.WriteLine("Done, events={0}", _eventCount);
    }
}
