using System.Text.Json;
using System.Xml.Linq;

namespace AudioSwitch;

internal static class ReleaseChecks
{
    private static void CheckWindowAndPlayer(Action<bool,string> check)
    {
        var settings=new AppSettings();
        check(settings.LastWindowVisible==null && settings.LoudnessButton==LoudnessPosition.Right,"First start");
        check(WindowStartup.Show(null,false,false,false,false,false) &&
            !WindowStartup.Show(null,false,true,false,false,false) &&
            !WindowStartup.Show(null,true,false,true,false,false),"First manual and login launches");
        foreach(bool visible in new[]{false,true})
        foreach(bool mini in new[]{false,true})
        {
            settings.LastWindowVisible=visible;
            settings.MiniPlayer=mini;
            var local=SettingsStore.Parse(JsonSerializer.SerializeToUtf8Bytes(settings),false);
            check(local.LastWindowVisible==visible && local.MiniPlayer==mini,"Window state persists separately from the player mode");
            check(WindowStartup.Show(local.LastWindowVisible,false,false,false,false,false)==visible &&
                WindowStartup.Show(local.LastWindowVisible,false,true,false,false,false)==visible &&
                WindowStartup.Show(local.LastWindowVisible,true,false,true,false,false)==visible,
                "Restore on manual launch, login and legacy login");
            check(!WindowStartup.Show(visible,true,false,false,false,false) &&
                WindowStartup.Show(visible,false,false,false,false,true) &&
                !WindowStartup.Show(visible,false,false,false,true,true),"Tray, show and device-task precedence");
        }
        foreach(var date in new[]{new DateTime(2026,12,14,23,59,59),new DateTime(2026,12,15),new DateTime(2026,12,31),
            new DateTime(2027,1,1),new DateTime(2027,1,15,23,59,59),new DateTime(2027,1,16),new DateTime(2027,7,1)})
        {
            bool winter=date>=new DateTime(2026,12,15) && date<new DateTime(2027,1,16);
            check(TimelinePalette.Resolve(TimelineColor.Auto,date)==(winter?"ScarletSeekBrush":"SeekBrush"),"Inclusive seek boundaries");
            check(TimelinePalette.Resolve(TimelineColor.Neutral,date)=="SeekBrush" &&
                TimelinePalette.Resolve(TimelineColor.Scarlet,date)=="ScarletSeekBrush" &&
                TimelinePalette.Resolve(TimelineColor.Accent,date)=="AccentBrush","Explicit colors override the season");
        }
        foreach(int color in new[]{0,1,2})
        {
            var previous=SettingsStore.Parse(JsonSerializer.SerializeToUtf8Bytes(new {SeekColor=color,GarlandMotion=2,BackgroundSnow=2,HolidaySnow=0}),false);
            check(previous.SeekColor==new[]{TimelineColor.Neutral,TimelineColor.Scarlet,TimelineColor.Accent}[color] &&
                previous.GarlandMotion==DecorationMode.Off && previous.BackgroundSnow==DecorationMode.Off &&
                previous.HolidaySnow==DecorationMode.Auto,"Existing explicit colors and decorations survive");
        }
        var invalid=SettingsStore.Parse("""{"SeekColor":999,"LoudnessButton":-4}"""u8.ToArray(),false);
        check(invalid.SeekColor==TimelineColor.Auto && invalid.LoudnessButton==LoudnessPosition.Right,"Invalid choices normalize");
        foreach(var position in Enum.GetValues<LoudnessPosition>())
        {
            var original=new AppSettings { LoudnessButton=position };
            var s=SettingsStore.Parse(JsonSerializer.SerializeToUtf8Bytes(original),false);
            check(s.LoudnessButton==position,"Loudness choice saved");
            foreach(var place in new[]{PlayerPlace.Mixer,PlayerPlace.Audio,PlayerPlace.Mini,
                PlayerPlace.TrayMixer,PlayerPlace.TrayAudio,PlayerPlace.TrayMini})
            {
                s.MediaCommands=true;
                s.Layout(place).Hidden=false;
                check(s.LoudnessSlot(true,false,place)==position,"No session on "+place);
                check(s.LoudnessSlot(true,true,place)==(position==LoudnessPosition.Hidden?position:LoudnessPosition.Below),
                    "Visible player on "+place);
                check(s.LoudnessSlot(false,false,place)==LoudnessPosition.Hidden &&
                    s.LoudnessSlot(false,true,place)==LoudnessPosition.Hidden,"Missing output on "+place);
                s.Layout(place).Hidden=true;
                check(s.LoudnessSlot(true,true,place)==position,"Hidden player on "+place);
                s.Layout(place).Hidden=false;
                s.MediaCommands=false;
                check(s.LoudnessSlot(true,true,place)==position,"Disabled transport on "+place);
            }
        }
    }

    private static void CheckLiveHeight(Action<bool,string> check)
    {
        foreach(double dpi in new[]{1,1.25,1.5,1.75,2})
        foreach(int origin in new[]{-1440,0,181})
        foreach(bool reverse in new[]{false,true})
        {
            double workTop=origin/dpi, workBottom=(origin+1440)/dpi;
            int top=origin+303,bottom=top+566;
            int anchor=reverse?bottom:top;
            // No tab change. A session loses its timeline, disappears and returns in stages.
            foreach(double height in new[]{431d,389,287,277,356,439,448,432,306,302,411,395})
            {
                var fit=LayoutOrder.FitLive(reverse,top/dpi,bottom/dpi,null,height,112,workTop,workBottom,dpi);
                (top,bottom)=LayoutOrder.VerticalPixels(fit.Top,fit.Height,dpi);
                check((reverse?bottom:top)==anchor,"Live content keeps the tab bar on the same physical pixel");
            }
            int moved=origin+952;
            var movedFit=LayoutOrder.FitLive(reverse,(moved-540)/dpi,moved/dpi,null,190,90,workTop,workBottom,dpi);
            var movedPixels=LayoutOrder.VerticalPixels(movedFit.Top,movedFit.Height,dpi);
            check(reverse?movedPixels.Bottom==moved:movedPixels.Top==moved-540,"Respect a new position after dragging");
            if (!reverse) continue;
            var coerced=LayoutOrder.FitLive(true,(moved-150)/dpi,(moved+75)/dpi,moved/dpi,221,210,workTop,workBottom,dpi);
            check(LayoutOrder.VerticalPixels(coerced.Top,coerced.Height,dpi).Bottom==moved,
                "An increased minimum height uses the edge before WPF coercion");
            var full=LayoutOrder.FitLive(true,workTop+15,moved/dpi,null,3000,160,workTop,workBottom,dpi);
            check(full.Top>=workTop && LayoutOrder.VerticalPixels(full.Top,full.Height,dpi).Bottom==moved,
                "Overflow scrolls above a fixed reverse bar");
            var flush=LayoutOrder.FitLive(true,workBottom-310,workBottom,null,180,110,workTop,workBottom,dpi);
            check(LayoutOrder.VerticalPixels(flush.Top,flush.Height,dpi).Bottom==origin+1440,
                "No artificial bottom gap on a flush window");
        }
    }

    internal static void Run(Action<bool,string> check)
    {
        CheckLiveHeight(check);
        var defaults=new AppSettings();
        var upgrade=SettingsStore.Parse("""{"UiScale":1.4,"ReverseOrder":true}"""u8.ToArray(),false);
        check(defaults.HideDeviceCards && !defaults.HideAppCards && upgrade.HideDeviceCards &&
            !upgrade.HideAppCards && upgrade.ReverseOrder && upgrade.UiScale==1.4,"Independent shared card defaults");
        foreach(bool devices in new[]{false,true})
        foreach(bool apps in new[]{false,true})
        {
            var cards=new AppSettings { HideDeviceCards=devices,HideAppCards=apps };
            var imported=SettingsStore.Parse(SettingsStore.ExportBytes(cards),true);
            check(imported.HideDeviceCards==devices && imported.HideAppCards==apps,"Both card choices survive JSON export");
            imported.Reset(false);
            check(imported.HideDeviceCards && !imported.HideAppCards,"Restore the two card defaults");
        }
        foreach(var json in new[]{"{}","{\"DesktopFrame\":{},\"PlayerFrame\":{}}","{\"LastTab\":\"Output\",\"UiScale\":1.6}"})
        {
            var fresh=SettingsStore.Parse(System.Text.Encoding.UTF8.GetBytes(json),false);
            foreach(bool mini in new[]{false,true})
                check(fresh.Frame(mini).Sizing==WindowSizing.Content && fresh.Frame(mini).Stretch &&
                    fresh.BrightGarlands,"Missing preferences enable both size defaults and brighter garlands");
        }
        var prior=SettingsStore.Parse("""{"BrightGarlands":false,"DesktopFrame":{"Sizing":0,"Stretch":false},"PlayerFrame":{"Sizing":2,"Height":1}}"""u8.ToArray(),false);
        var saved=SettingsStore.Parse(SettingsStore.ExportBytes(prior),true);
        check(!saved.DesktopFrame.Stretch && saved.DesktopFrame.Sizing==WindowSizing.Free && saved.PlayerFrame.Stretch &&
            saved.PlayerFrame.Sizing==WindowSizing.Custom && saved.PlayerFrame.Height==AxisRule.Maximum &&
            !saved.BrightGarlands,"Import preserves both choices independently of missing fields");
        saved.Reset(false);
        check(saved.BrightGarlands && saved.DesktopFrame.Stretch && saved.PlayerFrame.Stretch &&
            saved.DesktopFrame.Sizing==WindowSizing.Content && saved.PlayerFrame.Sizing==WindowSizing.Content,
            "Restore default size, stretch and brightness");
        check(defaults.PrioritizePlayingApps && defaults.HideProvider && !defaults.HideListProvider &&
            !defaults.HideMenuProvider,"Mixer and provider defaults");
        foreach(bool mini in new[]{false,true})
            check(defaults.Frame(mini).Sizing==WindowSizing.Content &&
                defaults.Frame(mini).Rule(true)==AxisRule.Exact && defaults.Frame(mini).Rule(false)==AxisRule.Exact,"Fit new windows");
        foreach(var mode in Enum.GetValues<SurfaceMode>())
            check(defaults.Cover(mode)==60 && !defaults.Glass(mode).Enabled,"Artwork defaults");

        foreach(bool below in new[]{false,true})
        {
            string[] ids=["app1","video","silent","paused","app2","app3"];
            int Rank(string key)=>MixerOrder.Rank(below,key switch
                {"video"=>TransportRank.Playing,"paused"=>TransportRank.Paused,_=>TransportRank.None},key.StartsWith("app"));
            var ordered=ids.OrderBy(Rank).ToArray();
            check(ordered.SequenceEqual(below?new[]{"silent","app1","app2","app3","paused","video"}:
                new[]{"video","paused","silent","app1","app2","app3"}),"Media nearest output and stable ties");
            check(ids[0]=="app1","Saved manual order never changes");
        }
        var recent=new MixerOrder();
        check(recent.Audible(4,.15f,false,100) && recent.Audible(4,0,false,2600) &&
            !recent.Audible(5,0,false,2600),"Keep speech near the same controls through pauses");
        recent.Prune(2700);
        check(!recent.Audible(4,0,false,2700) && !recent.Audible(4,.8f,true,2800),"Muted and idle streams");
        foreach(bool muted in new[]{true,false})
        {
            bool actual=muted;
            int writes=0;
            bool ok=OutputMute.Toggle(()=>actual,v=>{writes++;actual=v;return 0;});
            check(ok && actual!=muted && writes==1,"Toggle the live state once");
            check(OutputMute.Toggle(()=>actual,v=>{actual=v;return 1;}) && actual==muted,"Positive HRESULT accepted after readback");
        }
        check(!OutputMute.Toggle(()=>null,_=>throw new Exception("Must not write")),"Mute read failed");
        check(!OutputMute.Toggle(()=>true,_=>-1),"Mute write failure reported");
        int retries=0;
        check(!OutputMute.Toggle(()=>false,state=>{check(state,"Retry the same state");retries++;return 0;}) &&
            retries==2,"Mute verification failure");
        foreach(bool constant in new[]{false,true})
        foreach(bool hover in new[]{false,true})
        foreach(bool held in new[]{false,true})
        foreach(bool capture in new[]{false,true})
        foreach(bool uniform in new[]{false,true})
        {
            var values=GlassPolicy.Target(constant,held,hover,capture,.9,.72,uniform);
            bool full=!constant && (hover||held||capture);
            check(values.Background==(full?1:.9) &&
                Math.Abs(values.Content*(uniform?values.Background:1)-(full?1:.72))<.0001,"Native and per-pixel opacity");
        }
        foreach(int build in new[]{17763,18362,19041,19045,22000,22621,22631,26100,26200})
            check(GlassPolicy.PerPixelDesktop(build)==(build<22621),"Desktop surface policy for build "+build);
        var independent=GlassPolicy.Target(true,false,true,true,.37,.88,false);
        check(independent==(.37,.88),"Per-pixel desktop keeps controls brighter than the background");
        check(GlassPolicy.Alpha(1)==255 && GlassPolicy.Alpha(.25)==64 && GlassPolicy.Alpha(.9)==230,"Native opacity byte");
        foreach(var date in new[]{new DateTime(2026,12,14),new DateTime(2026,12,15),new DateTime(2027,1,15),new DateTime(2027,1,16)})
        {
            check(SeasonalPolicy.Enabled(DecorationMode.Auto,date)==(date.Day==15) &&
                SeasonalPolicy.Enabled(DecorationMode.On,date) && !SeasonalPolicy.Enabled(DecorationMode.Off,date),
                "Local holiday boundaries");
        }
        check(defaults.GarlandMotion==DecorationMode.Auto && defaults.BackgroundSnow==DecorationMode.Auto &&
            defaults.HolidaySnow==DecorationMode.Off && defaults.SeekColor==TimelineColor.Auto,
            "Seasonal motion and timeline, with static snow off");
        CheckWindowAndPlayer(check);
        var paused=new AppSettings { PauseHolidayMotion=true, ReduceLoad=false, GarlandMotion=DecorationMode.On,
            BackgroundSnow=DecorationMode.Auto, ScrollMediaTitle=true, SignalMeters=true };
        check(!defaults.PauseHolidayMotion && HolidayMotionPolicy.Paused(paused) && !paused.ReduceLoad &&
            paused.ScrollMediaTitle && paused.SignalMeters && paused.GarlandMotion==DecorationMode.On &&
            paused.BackgroundSnow==DecorationMode.Auto, "Manual pause works independently from load and audio settings");
        paused.PauseHolidayMotion=false;
        check(!HolidayMotionPolicy.Paused(paused),"Resume without changing the selected effects");
        paused.ReduceLoad=true;
        check(HolidayMotionPolicy.Paused(paused) && !paused.PauseHolidayMotion,"Automatic pause does not replace manual preference");
        check(HolidayMotionPolicy.ShowSnow(DecorationMode.On,DateTime.Today,false) &&
            !HolidayMotionPolicy.ShowSnow(DecorationMode.On,DateTime.Today,true) &&
            !HolidayMotionPolicy.ShowSnow(DecorationMode.Off,DateTime.Today,false),"Static snow only when requested");
        var invalidModes=new AppSettings {GarlandMotion=(DecorationMode)900,BackgroundSnow=(DecorationMode)(-1)};
        invalidModes.NormalizeDecorations();
        check(invalidModes.GarlandMotion==DecorationMode.Auto && invalidModes.BackgroundSnow==DecorationMode.Auto,
            "Invalid settings use the seasonal defaults");
        foreach(var date in new[]{new DateTime(2026,12,14),new DateTime(2026,12,15),new DateTime(2027,1,15),new DateTime(2027,1,16)})
        {
            var motion=HolidayMotionPolicy.Resolve(DecorationMode.Auto,DecorationMode.Auto,date,true,false,false,false,true);
            check(motion.Lights==(date.Day==15) && motion.Snow==(date.Day==15),"Animation uses the local season");
        }
        foreach(var (top,bottom) in new[]{(true,false),(false,true),(true,true),(false,false)})
        {
            var date=new DateTime(2027,7,1);
            var glow=HolidayMotionPolicy.Resolve(DecorationMode.On,DecorationMode.Off,date,top,bottom,false,false,true);
            check(glow==(top || bottom,false),"Animate either existing strand without forcing a hidden strand on");
            var snowfall=HolidayMotionPolicy.Resolve(DecorationMode.Off,DecorationMode.On,date,top,bottom,false,false,true);
            check(snowfall==(false,true),"Background snow works year-round without lights or trim");
        }
        foreach(var d in new[]{new DateTime(2026,12,29),new DateTime(2027,6,1)})
        foreach(bool windows in new[]{false,true})
        foreach(bool pause in new[]{false,true})
        foreach(bool contrast in new[]{false,true})
        foreach(var glow in Enum.GetValues<DecorationMode>())
        foreach(var snowMode in Enum.GetValues<DecorationMode>())
        {
            bool Expected(DecorationMode m)=>!pause && !contrast &&
                (m==DecorationMode.On || (m==DecorationMode.Auto && d.Month==12 && windows));
            check(HolidayMotionPolicy.Resolve(glow,snowMode,d,true,false,pause,contrast,windows)==
                (Expected(glow),Expected(snowMode)),"Explicit On overrides the system animation switch only for the chosen effect");
        }
        for(int phase=0;phase<HolidayMotionPolicy.Phases;phase++)
        {
            var samples=Enumerable.Range(0,HolidayMotionPolicy.Samples+1)
                .Select(i=>HolidayMotionPolicy.Brightness(phase,i)).ToArray();
            var bright=Enumerable.Range(0,HolidayMotionPolicy.Samples+1)
                .Select(i=>HolidayMotionPolicy.Brightness(phase,i,true)).ToArray();
            check(bright.Min()>=.5 && bright.Max()<=1 && Math.Abs(bright[0]-bright[^1])<1e-9 &&
                bright.Average()>samples.Average() && bright.Zip(samples,(a,b)=>a+1e-12>=b).All(v=>v) &&
                bright.Zip(bright.Skip(1),(a,b)=>Math.Abs(a-b)).Max()<.06,"Brighter mode keeps a smooth wave and brighter lows");
            check(samples.Min()>=.33 && samples.Max()<=1 && samples.Max()-samples.Min()>.6 &&
                Math.Abs(samples[0]-samples[^1])<1e-9 &&
                samples.Zip(samples.Skip(1),(a,b)=>Math.Abs(a-b)).Max()<.07,"Steady glow with no flash on wrap");
        }
        var layers=HolidayMotionPolicy.Snow;
        check(layers.Count==3 && layers.Sum(l=>l.Count)<=128 && layers.All(l=>l.Width>0 && l.Height>0 &&
            l.Speed>0 && l.Opacity is >0 and <.3 && l.DriftSeconds>=5 && l.Height/l.Speed>12),
            "Bounded snowfall density, travel time and opacity");
        check(layers.Zip(layers.Skip(1),(a,b)=>a.Speed<b.Speed && a.Radius<b.Radius).All(ok=>ok),
            "Distant flakes are smaller and slower");
        foreach(string name in new[]{"MainWindow","TrayFlyoutWindow"})
        {
            var doc=XDocument.Load(name+".xaml");
            var volumeCards=doc.Descendants().Where(e=>e.Attribute("Style")?.Value=="{StaticResource CurrentDeviceCard}").ToArray();
            var appCards=doc.Descendants().Where(e=>e.Attributes().Any(a=>a.Name.LocalName=="Name" && a.Value=="AppCard")).ToArray();
            check(volumeCards.Length==2 && appCards.Length==2 &&
                appCards.Select(e=>e.Attribute("Style")?.Value).SequenceEqual(new[]{"{StaticResource MixerAppCard}","{StaticResource HiddenMixerAppCard}"}),
                "Only output, microphone and app cards use background preferences");
            foreach(var card in volumeCards.Concat(appCards))
                check(card.Attribute("BorderThickness")?.Value=="1" && card.Attribute("Background")==null &&
                    card.Attribute("BorderBrush")==null && card.Attribute("IsHitTestVisible")==null,"Preserve geometry and interaction");
            var snow=doc.Descendants().Single(e=>e.Name.LocalName=="BackgroundSnow");
            var trim=doc.Descendants().Single(e=>e.Name.LocalName=="HolidayTrim");
            check((string?)snow.Attribute("Panel.ZIndex")=="-1" && (string?)snow.Attribute("IsHitTestVisible")=="False" &&
                (string?)snow.Attribute("Focusable")=="False" && (string?)snow.Attribute("MotionEnabled")=="{DynamicResource BackgroundSnowEnabled}" &&
                (string?)trim.Attribute("MotionEnabled")=="{DynamicResource GarlandMotionEnabled}","Background and trim stay clear of input");
            check((string?)trim.Attribute("Bright")=="{DynamicResource BrightGarlands}","Shared garland brightness resource");
            var trees=doc.Descendants().Single(e=>e.Name.LocalName=="HolidayPines");
            check(trees.Parent!.Elements().Last()==trees && trees.Ancestors().Any(e=>e.Attributes().Any(a=>
                a.Name.LocalName=="Name" && a.Value=="NavHost")),"Trees right of tabs");
            var speaker=doc.Descendants().Single(e=>(string?)e.Attribute("Click")=="MasterMute_Click");
            check(speaker.Name.LocalName=="Button" && File.ReadAllText(name+".xaml.cs").Contains("TogglePlaybackMute(_masterDeviceId)"),
                "Mute button uses visible output device");
        }
        var media=XDocument.Load("MediaStrip.xaml");
        var wheel=media.Descendants().Single(e=>e.Attribute("PreviewMouseWheel")?.Value=="SourceWheel");
        check(wheel.Attributes().Any(a=>a.Name.LocalName=="Name" && a.Value=="SourceKey") &&
            wheel.Attribute("Click")?.Value=="ChooseSource","Only the source button cycles apps and retains its click menu");
        var ui=XDocument.Load("MainWindow.xaml");
        IEnumerable<XElement> Children(string id)=>ui.Descendants().Single(e=>e.Attributes().Any(a=>
            a.Name.LocalName=="Name" && a.Value==id)).Elements();
        var labels=new[]{"GeneralTab","AppearanceGroup","ScaleTab","WindowOptions","AeroOptions","AudioTab","PlayerTab","TrayTab","DiagnosticsTitle"};
        int page=0;
        foreach(var tab in Children("PageButtons"))
        {
            check((string?)tab.Attribute("Tag")==page.ToString() && tab.Attribute("ToolTip")!.Value.Contains(labels[page]),
                "Settings order and indices");
            page++;
        }
        check(page==9 && Children("Pages").Count()==page,"Settings page consistency");
        var pages=Children("Pages").ToArray();
        XElement Named(string id) => ui.Descendants().Single(e=>e.Attributes().Any(a=>a.Name.LocalName=="Name" && a.Value==id));
        check(pages[^1]==Named("ServicePage"),"Service page must remain last");
        check(Named("CardOptions").Ancestors().Contains(pages[1]) &&
            Named("CardOptions").ElementsAfterSelf().Contains(Named("HolidayOptions")),
            "One shared background group before holiday preferences");
        foreach(string id in new[]{"AppVersionText","ProfileCommands","DiagnosticOptions","ResetCommands"})
            check(Named(id).Ancestors().Contains(pages[^1]),id+" belongs only on the last page");
        check(Named("ProfileCommands").ElementsAfterSelf().Last()==Named("ResetCommands"),"Separate reset from export/import");
        foreach(var (number,scope,content) in new[]{
            (2,"ScaleScope","ScaleMainBlock"),(3,"WindowScope","WindowView"),(4,"AeroScope","AeroOptions"),
            (6,"PlayerScope","SurfaceOptions"),(6,"PlaceScope","PlayerLayoutsPanel")})
        {
            var picker=Named(scope);
            check(picker.Ancestors().Contains(pages[number]) && picker.ElementsAfterSelf().Contains(Named(content)),
                scope+" controls its own group");
        }
        check(Named("DeviceOptions").Ancestors().Contains(pages[5]) && Named("MiniOptions").Parent==Named("MiniCard"),
            "Device names and mini controls stay in their own sections");
        check(Named("SeekOptions").Parent==Named("MediaSeekCheck").Parent &&
            Named("TransportOptions").Descendants().Contains(Named("SharedPlayerOptions")),"Seek and transport controls grouped by function");
        var profileTest=new AppSettings{MiniTitleAbove=false};
        var assigned=new HashSet<PlayerPlace>();
        foreach(var mode in Enum.GetValues<SurfaceMode>())
        {
            var places=PlayerCategories.Places(mode);
            check(places.Count==(mode==SurfaceMode.Mini?2:3),"Placement count by view");
            for(int i=0;i<places.Count;i++)
            {
                var place=places[i];
                check(assigned.Add(place) && PlayerCategories.Locate(place)==(mode,i),"Direct navigation to "+place);
                check(profileTest.PreviewLayout(place).Above==(mode!=SurfaceMode.Mini),"Read legacy title preferences for "+place);
            }
        }
        check(assigned.SetEquals(Enum.GetValues<PlayerPlace>()) && profileTest.PlayerLayouts.Count==0,
            "Browsing all layouts must leave the profile unchanged");
        profileTest.Layout(PlayerPlace.TrayMini).Hidden=true;
        check(assigned.All(p=>profileTest.PreviewLayout(p).Hidden==(p==PlayerPlace.TrayMini)) &&
            profileTest.PlayerLayouts.Count==1,"Independent window and tray mini players");
        var files=Path.Combine(Path.GetTempPath(),"AudioSwitch-profile-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(files);
        try
        {
            var path=Path.Combine(files,"profile.json");
            var source=new AppSettings{UiScale=1.4,Theme="NewYear",Language="RU",HolidaySnow=DecorationMode.Off,
                GarlandMotion=DecorationMode.On,BackgroundSnow=DecorationMode.Auto,PauseHolidayMotion=true,
                ExtraLights=DecorationMode.On,OrnamentThumbs=DecorationMode.Off,HideProvider=false,HideListProvider=true,
                HideMenuProvider=true,MainCover=47,TrayCover=58,PrioritizePlayingApps=false,
                FavoriteApps=["firefox","firefox"],HiddenApps=["player"],AppOrder=["music","video"],LaunchOnLogin=true,
                LogErrors=true,DetailedDiagnostics=true};
            source.DesktopFrame.Sizing=WindowSizing.Free;
            source.MiniGlass.Constant=true;
            source.Layout(PlayerPlace.Apps).Hidden=true;
            source.LoudnessButton=LoudnessPosition.Above;
            source.LastWindowVisible=false;
            source.SeekColor=TimelineColor.Accent;
            SettingsStore.Export(path,source);
            var loaded=SettingsStore.Import(path,new AppSettings { LastWindowVisible=true });
            check(loaded.LastWindowVisible==true && !File.ReadAllText(path).Contains("LastWindowVisible") &&
                loaded.LoudnessButton==LoudnessPosition.Above && loaded.SeekColor==TimelineColor.Accent,
                "Transfer button and color but preserve local window visibility");
            check(loaded.UiScale==1.4 && loaded.Language=="RU" && loaded.Theme=="NewYear" &&
                loaded.DesktopFrame.Sizing==WindowSizing.Free && loaded.PlayerFrame.Sizing==WindowSizing.Content,"Import profiles");
            check(!loaded.PrioritizePlayingApps && loaded.MiniGlass.Constant && loaded.Layout(PlayerPlace.Apps).Hidden &&
                !loaded.HideProvider && loaded.HideListProvider && loaded.HideMenuProvider && loaded.MainCover==47 &&
                loaded.TrayCover==58 && loaded.ExtraLights==DecorationMode.On && loaded.HolidaySnow==DecorationMode.Off &&
                loaded.OrnamentThumbs==DecorationMode.Off,"Preference round trip");
            check(loaded.FavoriteApps.Count==1 && loaded.AppOrder.SequenceEqual(source.AppOrder) &&
                loaded.HiddenApps.SequenceEqual(source.HiddenApps),"Import order and sanitize lists");
            check(!loaded.LogErrors && !loaded.DetailedDiagnostics && loaded.LaunchOnLogin==defaults.LaunchOnLogin,
                "Preserve local privacy and startup");
            var dest=new AppSettings();dest.CopyFrom(loaded);
            check(dest.PauseHolidayMotion && dest.GarlandMotion==DecorationMode.On && dest.BackgroundSnow==DecorationMode.Auto,
                "Both motion settings survive export, import and live profile replacement");
            dest.Reset(false);
            check(!dest.PauseHolidayMotion && dest.GarlandMotion==DecorationMode.Auto && dest.BackgroundSnow==DecorationMode.Auto &&
                dest.HolidaySnow==DecorationMode.Off && dest.SeekColor==TimelineColor.Auto && dest.LoudnessButton==LoudnessPosition.Right,
                "Reset restores seasonal motion, automatic color and right-side loudness");
            dest.CopyFrom(loaded);
            check(dest.MiniGlass.Constant && dest.HideMenuProvider && !dest.PrioritizePlayingApps,"Copy into shared settings");
            File.WriteAllText(path,"""{"Theme":"Light","UiScale":1.1,"Language":"EN","MainCover":40,"HideProvider":false,"DesktopFrame":{"Sizing":0},"MainGlass":{"Opacity":70}}""");
            var old=SettingsStore.Import(path,defaults);
            check(!old.PauseHolidayMotion && old.GarlandMotion==DecorationMode.Auto && old.BackgroundSnow==DecorationMode.Auto,
                "Missing preferences use the new defaults");
            check(old.MainCover==40 && old.TrayCover==60 && old.MainGlass.Opacity==70 && !old.HideProvider &&
                old.DesktopFrame.Sizing==WindowSizing.Free && old.PrioritizePlayingApps,"Legacy settings preserved");
            foreach(string invalid in new[]{"{}","null","[]","{\"Format\":\"Other\"}","{","""{"Format":"AudioSwitch.Settings","Schema":22}""",
                """{"Theme":"Dark","Theme":"Light","UiScale":1,"Language":"EN"}""",new string('x',524289)})
            {
                File.WriteAllText(path,invalid);
                bool rejected=false;
                try{SettingsStore.Import(path,defaults);}
                catch(Exception e) when(e is JsonException or InvalidDataException or InvalidOperationException or KeyNotFoundException)
                {rejected=true;}
                check(rejected && defaults.Theme=="Auto" && defaults.HideProvider,"No mutation after invalid input");
            }
            SettingsStore.Export(path,loaded);
            check(Directory.GetFiles(files).Length==1 && SettingsStore.Import(path,defaults).Theme=="NewYear",
                "Atomic export overwrites an existing file");
        }
        finally{Directory.Delete(files,true);}
    }
}
