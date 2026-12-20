using System.Diagnostics;
using AudioSwitch;

// Portable calculation benchmark. Deliberately excludes drivers, window
// management, WPF dependency properties and the compositor.
internal static class MeterBench
{
    internal static void Run()
    {
        Console.WriteLine("Microseconds per simulated second (median of 7), bytes in loop");
        foreach (int count in new[]{12,64})
        foreach (int hz in new[]{60,144})
        foreach (string mode in new[]{"1.2.7","1.2.8","reduced"})
        {
            var tests=new List<double>();
            var from = new double[count];
            var target = new double[count];
            var shown = new double[count];
            long allocated=0;
            const int seconds=600;
            for(int trial=-2;trial<7;trial++)
            {
                double next=0, latest=0;
                bool smooth=mode=="1.2.8";
                double period=mode=="reduced" ? 150 : 75;
                long before=GC.GetAllocatedBytesForCurrentThread(), start=Stopwatch.GetTimestamp();
                for(int frame=0;frame<hz*seconds;frame++)
                {
                    double now=frame*1000d/hz;
                    if(now>=next)
                    {
                        latest=next;
                        next+=period;
                        for(int i=0;i<count;i++)
                        {
                            double sample=((frame*73+i*37)%101)/100d;
                            from[i]=shown[i];
                            target[i]=sample>=target[i] ? sample : target[i]*.68;
                            if (!smooth) shown[i]=target[i];
                        }
                    }
                    if (smooth)
                        for(int i=0;i<count;i++) shown[i]=SignalMath.Blend(from[i],target[i],now-latest);
                }
                double us=Stopwatch.GetElapsedTime(start).TotalMicroseconds/seconds;
                allocated=GC.GetAllocatedBytesForCurrentThread()-before;
                if (trial>=0) tests.Add(us);
                GC.KeepAlive(shown);
            }
            tests.Sort();
            Console.WriteLine($"{count,2} {hz,3} {mode,8} {tests[3],9:F2} us {allocated} B");
        }
    }
}
