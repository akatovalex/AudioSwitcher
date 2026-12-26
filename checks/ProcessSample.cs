using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

// An optional, read-only sampler for an already running release. No dependency
// on its internal data structures or on a specific version of the application.
internal static class ProcessSample
{
    [DllImport("user32.dll")] private static extern uint GetGuiResources(nint process,uint kind);
    internal static int Run(string[] args)
    {
        if (!OperatingSystem.IsWindows() || args.Length != 3 || args[1].Length is <1 or >48 ||
            !args[1].All(c=>char.IsAsciiLetterOrDigit(c) || c=='-') ||
            !int.TryParse(args[2],out int seconds) || seconds is <5 or >86400)
        {
            Console.Error.WriteLine("Windows only. Use MeasureWindows.bat process <case-name> <seconds, 5..86400>.");
            return 2;
        }
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        var apps=Process.GetProcessesByName("AudioSwitch");
        try
        {
            if(apps.Length!=1)
            {
                Console.Error.WriteLine("Start exactly one instance of AudioSwitch first.");
                return 2;
            }
            var p=apps[0];
            var version=p.MainModule?.FileVersionInfo.FileVersion;
            Directory.CreateDirectory("artifacts");
            string file=Path.GetFullPath($"artifacts/{args[1]}-{DateTime.Now:yyyyMMdd-HHmmss}-{p.Id}.csv");
            using var writer=new StreamWriter(new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.Read)){AutoFlush=true};
            Console.WriteLine(file);
            writer.WriteLine("case,version,elapsed_sec,cpu_pct,working_set_mib,private_mib,gdi,user,handles");
            var cpu0=p.TotalProcessorTime;
            var lastCpu=cpu0;
            var watch=Stopwatch.StartNew();
            double previous=0,peak=0;
            long maxBytes=0;
            while(previous<seconds)
            {
                if(previous>0) Thread.Sleep(1000);
                p.Refresh();
                if(p.HasExited) {Console.Error.WriteLine("Application exited during the sample.");return 1;}
                double now=watch.Elapsed.TotalSeconds;
                var current=p.TotalProcessorTime;
                double cpu=previous==0?0:100*(current-lastCpu).TotalSeconds/((now-previous)*Environment.ProcessorCount);
                peak=Math.Max(peak,cpu);
                maxBytes=Math.Max(maxBytes,p.WorkingSet64);
                writer.WriteLine($"{args[1]},{version},{now:F3},{cpu:F3},{p.WorkingSet64/1048576d:F2},{p.PrivateMemorySize64/1048576d:F2},{GetGuiResources(p.Handle,0)},{GetGuiResources(p.Handle,1)},{p.HandleCount}");
                previous=now;
                lastCpu=current;
            }
            Console.WriteLine($"Mean CPU {100*(lastCpu-cpu0).TotalSeconds/(previous*Environment.ProcessorCount):F3}%, peak CPU {peak:F3}%, peak working set {maxBytes/1048576d:F2} MiB.");
            return 0;
        }
        catch(Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
        finally { foreach(var p in apps)p.Dispose(); }
    }
}
