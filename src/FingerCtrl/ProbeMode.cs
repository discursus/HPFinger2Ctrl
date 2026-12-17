using System;
using System.Threading;

namespace FingerCtrl
{
    /// <summary>Консольный режим --probe: печатает события касаний датчика (без инъекции клавиш).</summary>
    public static class ProbeMode
    {
        public static int Run(int seconds)
        {
            if (seconds < 1) seconds = 30;
            Console.WriteLine("FingerCtrl --probe: слушаю датчик {0} с. Приложите палец к датчику отпечатка...", seconds);
            Console.WriteLine(WinBioMonitor.DescribeUnits());
            Console.WriteLine();

            int count = 0;
            using (var monitor = new WinBioMonitor())
            {
                monitor.StateChanged += (active, err) =>
                {
                    Console.WriteLine("[{0:HH:mm:ss.fff}] монитор: {1}{2}", DateTime.Now,
                        active ? "АКТИВЕН" : "ОСТАНОВЛЕН", err != null ? " (" + err + ")" : "");
                };
                monitor.Touch += t =>
                {
                    int n = Interlocked.Increment(ref count);
                    Console.WriteLine("[{0:HH:mm:ss.fff}] КАСАНИЕ #{1}: unit={2} reject={3}", t.Time, n, t.UnitId, t.RejectDetail);
                };

                monitor.Start();
                DateTime until = DateTime.UtcNow.AddSeconds(seconds);
                while (DateTime.UtcNow < until) Thread.Sleep(100);
                monitor.Stop();
            }
            Console.WriteLine("Итого касаний: {0}", count);
            return 0;
        }
    }
}
