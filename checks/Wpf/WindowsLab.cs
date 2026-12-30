using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using AudioSwitch;

// Opt-in lab. The real application never runs this code or starts a sampler.
internal static class WindowsLab
{
    [DllImport("user32.dll")] private static extern uint GetGuiResources(nint process,uint flags);

    // Compare only the isolated decorative visuals. Do not capture the desktop,
    // save pixels to disk or rely on the number of allocated animation clocks.
    private static byte[] Pixels(FrameworkElement element)
    {
        const int width=360,height=240;
        var visual=new DrawingVisual();
        using(var dc=visual.RenderOpen())
        {
            var brush=new VisualBrush(element){Stretch=Stretch.Fill,AutoLayoutContent=false};
            dc.DrawRectangle(brush,null,new Rect(0,0,width,height));
        }
        var frame=new System.Windows.Media.Imaging.RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
        frame.Render(visual);
        var bytes=new byte[width*height*4];
        frame.CopyPixels(bytes,width*4,0);
        return bytes;
    }

    public static void Run(bool soak,bool effectsOnly=false)
    {
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        var folder=Path.GetFullPath("artifacts");
        Directory.CreateDirectory(folder);
        var report=Path.Combine(folder,"windows-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".csv");
        using var log=new StreamWriter(report){AutoFlush=true};
        log.WriteLine("case,seconds,cpu_mean_pct,cpu_peak_pct,working_set_mb,peak_sample_mb,gdi_start,gdi_end,user_start,user_end,max_tick_late_ms,blur");
        using var process=Process.GetCurrentProcess();
        var settings=new AppSettings { MediaSeek=true,HideSeekUntilHover=false };
        var source=new MainWindow(settings);
        var strip=source.MediaButtons;
        strip.Suspend(true);
        var root=(FrameworkElement)source.Content;
        source.Content=null;
        root.IsHitTestVisible=false;
        var window=new Window { Title="AudioSwitch | Windows lab", Width=400,Height=400,
            WindowStyle=WindowStyle.None, AllowsTransparency=GlassEffect.PerPixelDesktop,
            Background=ThemeManager.GetBrush("WindowBgBrush"),
            Content=root, WindowStartupLocation=WindowStartupLocation.CenterScreen, TaskbarItemInfo=new TaskbarItemInfo() };
        WindowChrome.SetWindowChrome(window,new WindowChrome{CaptionHeight=0,ResizeBorderThickness=new Thickness(6),
            GlassFrameThickness=new Thickness(0),CornerRadius=new CornerRadius(0),UseAeroCaptionButtons=false});
        Console.WriteLine($"OS {Environment.OSVersion.Version}, per-pixel {window.AllowsTransparency}, Windows animations {SystemParameters.ClientAreaAnimation}, high contrast {SystemParameters.HighContrast}");
        var frames=Enumerable.Range(0,11).Select(i=>AppIcons.Image(IconKind.Ring,Colors.White,32,i*10,i==0,i%2==0)).ToArray();
        window.Icon=frames[7];
        bool quit=false;
        window.Closed+=(_,_)=>quit=true;
        GlassEffect? glass=null;
        var interval=TimeSpan.FromMilliseconds(150);
        void Series(string name,int ticks,Action<int>? step=null)
        {
            if(quit) return;
            Console.WriteLine("Measuring "+name);
            var loop=new DispatcherFrame();
            var timer=new DispatcherTimer(DispatcherPriority.Background){Interval=interval};
            int i=0;
            uint gdi=GetGuiResources(process.Handle,0), user=GetGuiResources(process.Handle,1);
            process.Refresh();
            long peakRam=process.WorkingSet64;
            var cpu0=process.TotalProcessorTime;
            var previousCpu=cpu0;
            var watch=Stopwatch.StartNew();
            double last=0,peak=0,stutter=0;
            timer.Tick+=(_,_)=>{
                if(quit){loop.Continue=false;return;}
                double now=watch.Elapsed.TotalSeconds;
                process.Refresh();
                var cpu=process.TotalProcessorTime;
                peak=Math.Max(peak,100*(cpu-previousCpu).TotalSeconds/((now-last)*Environment.ProcessorCount));
                peakRam=Math.Max(peakRam,process.WorkingSet64);
                stutter=Math.Max(stutter,1000*(now-last-interval.TotalSeconds));
                previousCpu=cpu;
                last=now;
                step?.Invoke(i);
                if(++i>=ticks)loop.Continue=false;
            };
            timer.Start();
            try{ Dispatcher.PushFrame(loop); }
            finally{ timer.Stop(); }
            double seconds=watch.Elapsed.TotalSeconds;
            process.Refresh();
            double mean=100*(process.TotalProcessorTime-cpu0).TotalSeconds/(seconds*Environment.ProcessorCount);
            log.WriteLine($"{name},{seconds:F2},{mean:F3},{peak:F3},{process.WorkingSet64/1048576d:F2},{peakRam/1048576d:F2},{gdi},{GetGuiResources(process.Handle,0)},{user},{GetGuiResources(process.Handle,1)},{stutter:F2},{glass?.NativeBlur==true}");
        }
        try
        {
            window.Show();
            if(effectsOnly)
            {
                if(SystemParameters.HighContrast)
                {
                    Console.WriteLine("Skipped. High contrast intentionally disables transparency and decorations.");
                    return;
                }
                settings.HolidayLights=settings.ExtraLights=DecorationMode.On;
                settings.GarlandMotion=settings.BackgroundSnow=DecorationMode.On;
                ThemeManager.SetDecorations(settings);
                var option=new GlassOptions{Enabled=true,Constant=true,Blur=0,Opacity=64,Controls=89};
                GlassEffect.Update(ref glass,window,source.MainCardBorder,option,false,true);
                Series("effects-warmup",6);
                if(quit)return;
                var lights=Pixels(source.FestiveTrim);
                var flakes=Pixels(source.FallingSnow);
                Series("effects-motion",7);
                if(quit)return;
                bool moved=!lights.SequenceEqual(Pixels(source.FestiveTrim));
                bool fell=!flakes.SequenceEqual(Pixels(source.FallingSnow));
                Console.WriteLine($"Garland frames changed = {moved}, snow frames changed = {fell}");
                window.Width+=32;
                Series("effects-resize",5);
                if(quit)return;
                bool faded=glass?.AlphaIsApplied(64)==true;
                bool controls=source.MainCardBorder.Child is { } child &&
                    Math.Abs(child.Opacity-(window.AllowsTransparency?.89:1))<.002;
                Console.WriteLine($"64% background after resize = {faded}, control opacity = {controls}");
                option.Constant=false;
                settings.PauseHolidayMotion=true;
                ThemeManager.SetDecorations(settings);
                GlassEffect.Update(ref glass,window,source.MainCardBorder,option,false,true);
                Series("effects-hold",5);
                if(quit)return;
                bool held=glass?.AlphaIsApplied(100)==true;
                bool still=!source.FestiveTrim.Running && !source.FallingSnow.Running;
                Console.WriteLine($"100% during menu interaction = {held}, paused effects = {still}");
                if(!moved || !fell || !faded || !controls || !held || !still)
                    throw new InvalidOperationException("At least one window effect failed. Check the reported values.");
                Console.WriteLine("Effects passed.");
                return;
            }
            Series("warmup",10);
            window.Hide();
            Series("hidden-view",30);
            if(quit)return;
            window.Show();
            Series("main",40);
            if(quit)return;
            void VerifyMotion(bool running)
            {
                if(quit)return;
                bool allowed=running && !SystemParameters.HighContrast;
                if(source.FestiveTrim.Running!=allowed || source.FallingSnow.Running!=allowed ||
                    source.FestiveTrim.AnimatedBrushCount!=(allowed?HolidayMotionPolicy.Phases:0) ||
                    source.FallingSnow.LayerCount!=(allowed?HolidayMotionPolicy.Snow.Count:0))
                    throw new InvalidOperationException("Unexpected animation state for "+window.WindowState);
            }
            settings.HolidayLights=settings.ExtraLights=DecorationMode.On;
            settings.GarlandMotion=settings.BackgroundSnow=DecorationMode.Off;
            ThemeManager.SetDecorations(settings);
            Series("festive-static",32);
            VerifyMotion(false);
            settings.GarlandMotion=settings.BackgroundSnow=DecorationMode.On;
            ThemeManager.SetDecorations(settings);
            Series("festive-motion",48);
            VerifyMotion(true);
            if(quit)return;
            settings.PauseHolidayMotion=true;
            ThemeManager.SetDecorations(settings);
            Series("festive-paused",24);
            VerifyMotion(false);
            if(quit)return;
            settings.PauseHolidayMotion=false;
            ThemeManager.SetDecorations(settings);
            Series("festive-resumed",16);
            VerifyMotion(true);
            if(quit)return;
            window.WindowState=WindowState.Minimized;
            Series("festive-minimized",12);
            VerifyMotion(false);
            if(quit)return;
            window.WindowState=WindowState.Normal;
            Series("festive-restored",12);
            VerifyMotion(true);
            if(quit)return;
            window.Hide();
            Series("festive-hidden",12);
            VerifyMotion(false);
            if(quit)return;
            window.Show();
            Series("festive-reopened",12);
            VerifyMotion(true);
            settings.GarlandMotion=settings.BackgroundSnow=DecorationMode.Off;
            ThemeManager.SetDecorations(settings);
            Series("festive-stopped",8);
            VerifyMotion(false);
            if(quit)return;
            settings.MiniPlayer=true;
            source.ApplyNewSettings();
            window.Width=272;window.Height=224;
            Series("mini-idle",32);
            strip.Display("A long demonstration title for the audio panel","Demo",true,null,true);
            strip.ShowTimeline(true,true);
            strip.PositionText.Text="0:30";strip.DurationText.Text="4:00";
            Series("mini-media",40,i=>strip.SeekBar.Value=i*20);
            Series("static-taskbar",40);
            Series("main-icon-6.7Hz",60,i=>window.Icon=frames[i%11]);
            if(quit)return;
            window.Icon=frames[7];
            Series("overlay-6.7Hz",60,i=>window.TaskbarItemInfo.Overlay=frames[i%11]);
            window.TaskbarItemInfo.Overlay=null;
            Series("icons-restored",32);
            if(!SystemParameters.HighContrast)
            {
                var option=new GlassOptions{Enabled=true,Constant=true,Opacity=73,Controls=90,Blur=0};
                GlassEffect.Update(ref glass,window,source.MainCardBorder,option,false,true);
                Series("opacity-without-blur",12,i=>{if(i==5)window.Width+=8;});
                if(quit)return;
                if(glass?.AlphaIsApplied(73)!=true)throw new InvalidOperationException("Window opacity did not survive resize.");
                option.Constant=false;
                GlassEffect.Update(ref glass,window,source.MainCardBorder,option,false,true);
                Series("opacity-held",8);
                if(quit)return;
                if(glass?.AlphaIsApplied(100)!=true)throw new InvalidOperationException("Opaque menu state was not restored.");
                Console.WriteLine("Verified 73% opacity, resize and return to 100% without blur.");
            }
            foreach(var mode in new[]{"glass-off","transparent","system-blur","reduced"})
            {
                var opt=new GlassOptions{Enabled=mode!="glass-off",Blur=mode=="transparent"?0:30};
                GlassEffect.Update(ref glass,window,source.MainCardBorder,opt,mode=="reduced",false);
                Series(mode,40,i=>{if(i%8==0)glass?.Hold(i%16==0);});
                if(quit)return;
            }
            glass?.Dispose();glass=null;
            Series("show-hide",60,i=>{if(i%2==0)window.Hide();else window.Show();});
            Series("settled",32);
            if(soak)for(int i=1;i<=60 && !quit;i++) Series("soak-"+i,200);
        }
        finally
        {
            glass?.Dispose();
            source.Media.Dispose();
            if(!quit)window.Close();
            Console.WriteLine(report);
        }
    }
}
