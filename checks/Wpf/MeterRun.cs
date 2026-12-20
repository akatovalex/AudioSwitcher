using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using AudioSwitch;

// Optional Windows comparison with identical deterministic audio samples.
// Only this explicit benchmark opens a window. No microphone or player is used.
internal static class MeterRun
{
    internal static void Run()
    {
        var window=new Window { Title="AudioSwitch • Meter test",Width=600,Height=540,
            WindowStartupLocation=WindowStartupLocation.CenterScreen,Background=Brushes.Black };
        var process=Process.GetCurrentProcess();
        var rows=new AppSessionVm[32];
        var tick=new DispatcherTimer(DispatcherPriority.Background);
        int sample=0,frames=0;
        void Count(object? s,EventArgs e)=>frames++;
        tick.Tick+=(_,_)=>{
            sample++;
            for(int i=0;i<rows.Length;i++)
                rows[i].UpdatePeakLevel(((sample*31+i*73)%100)/100f);
        };
        void Wait(int seconds)
        {
            var frame=new DispatcherFrame();
            var timer=new DispatcherTimer { Interval=TimeSpan.FromSeconds(seconds) };
            timer.Tick+=(_,_)=>{timer.Stop();frame.Continue=false;};
            timer.Start();
            Dispatcher.PushFrame(frame);
        }
        try
        {
            window.Show();
            foreach(var mode in new[]{"1.2.7","1.2.8","reduced","hidden"})
            {
                var stack=new StackPanel();
                var options=new AppSettings{ReduceLoad=mode=="reduced"};
                for(int i=0;i<rows.Length;i++)
                {
                    rows[i]=new AppSessionVm(new AppSessionSnapshot((uint)i+1,"test","test",68,false,false,
                        false,false,null,null,null,0),(_,_)=>{});
                    rows[i].SetMeterMode(options);
                    Border bar;
                    if (mode=="1.2.7")
                    {
                        var scale=new ScaleTransform(0,1);
                        BindingOperations.SetBinding(scale,ScaleTransform.ScaleXProperty,
                            new Binding("PeakLevel"){Source=rows[i]});
                        bar=new Border{RenderTransform=scale};
                    }
                    else
                    {
                        var level=new SignalBar();
                        level.SetBinding(SignalBar.LevelProperty,"PeakLevel");
                        bar=level;
                    }
                    bar.DataContext=rows[i];
                    bar.Background=Brushes.MediumAquamarine;
                    bar.Height=7;
                    bar.Margin=new Thickness(12,4,12,4);
                    stack.Children.Add(bar);
                }
                window.Content=stack;
                window.Title="AudioSwitch • "+mode;
                sample=0;
                tick.Interval=TimeSpan.FromMilliseconds(options.ReduceLoad ? 150 : 75);
                if(mode=="hidden") window.Hide();
                else tick.Start();
                Wait(2);
                if(mode!="hidden") CompositionTarget.Rendering+=Count;
                try
                {
                    sample=frames=0;
                    var start=process.TotalProcessorTime;
                    long alloc=GC.GetTotalAllocatedBytes();
                    var elapsed=Stopwatch.StartNew();
                    Wait(8);
                    elapsed.Stop();
                    double cpu=(process.TotalProcessorTime-start).TotalSeconds;
                    process.Refresh();
                    Console.WriteLine($"{mode}: {elapsed.Elapsed.TotalSeconds:F2}s, CPU one core {100*cpu/elapsed.Elapsed.TotalSeconds:F2}%, working set {process.WorkingSet64/1048576d:F1} MiB, allocated {(GC.GetTotalAllocatedBytes()-alloc)/1048576d:F2} MiB, samples {sample}, frames {frames}");
                }
                finally { CompositionTarget.Rendering-=Count; tick.Stop(); }
            }
        }
        finally { tick.Stop(); window.Close(); process.Dispose(); }
    }
}
