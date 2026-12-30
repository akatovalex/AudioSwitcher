using AudioSwitch;
using Status = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using System.Windows.Media.Animation;

internal static class Smoke
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Load compiled XAML and templates without starting the audio service or mouse hook.
        var app = new App(startRuntime: false);
        app.InitializeComponent();
        ThemeManager.Initialize("Dark");
        try
        {
            if (args is ["--windows-lab"] or ["--windows-lab","--soak" or "--effects"])
            {
                app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
                WindowsLab.Run(args.Contains("--soak"),args.Contains("--effects"));
                return;
            }
            if (args is ["--perf"])
            {
                app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
                MeterRun.Run();
                return;
            }
            var main = new MainWindow(new AppSettings { LastTab = "Input", UiScale=1 });
            var flyout = new TrayFlyoutWindow(main);
            foreach (var window in new Window[] { main, flyout })
            {
                var root = (FrameworkElement)window.Content;
                root.Measure(new Size(window.Width, 600));
                root.Arrange(new Rect(0, 0, window.Width, 600));
            }
            var popup = (Popup)main.FindName("SettingsPopup");
            for (int i=0;i<main.PageButtons.Children.Count;i++)
            {
                ((RadioButton)main.PageButtons.Children[i]).IsChecked=true;
                if (main.Pages.Children.Cast<UIElement>().Count(x=>x.Visibility==Visibility.Visible)!=1 ||
                    main.Pages.Children[i].Visibility!=Visibility.Visible)
                    throw new InvalidOperationException("Settings page mismatch.");
            }
            ((RadioButton)main.PageButtons.Children[2]).IsChecked=true;
            popup.Child.Measure(new Size(300, 700));
            var scale = (VolumeSlider)main.FindName("ScaleSlider");
            scale.ApplyTemplate();
            if (scale.Template.FindName("PART_Track", scale) is not Track { Thumb: not null })
                throw new InvalidOperationException("Scale slider has no usable track.");
            if (((TextBlock)main.FindName("MainMicHeading")).Visibility != Visibility.Collapsed)
                throw new InvalidOperationException("Extra microphone heading.");
            var styles = (UniformGrid)main.FindName("IconChoices");
            if (styles.Children.Count != Enum.GetValues<IconKind>().Length || styles.Children.Cast<RadioButton>().Any(b => b.Content is not Image { Source: not null }))
                throw new InvalidOperationException("Incomplete icon picker.");
            if (flyout.FindName("TrayFooter") == null || main.Icon == null)
                throw new InvalidOperationException("Missing tray footer or application icon.");
            if (main.ResizeMode != ResizeMode.CanResize || main.AllowsTransparency != GlassEffect.PerPixelDesktop ||
                main.WindowStyle != WindowStyle.None || !flyout.AllowsTransparency ||
                System.Windows.Shell.WindowChrome.GetWindowChrome(main) == null ||
                main.FindName("MaximizeButton") is not Button)
                throw new InvalidOperationException("Resizable shell window is incomplete.");
            var contentGrid = (Grid)main.FindName("RootContentGrid");
            var frame = (FrameworkElement)main.Content;
            frame.Measure(new Size(900, 700));
            frame.Arrange(new Rect(0, 0, 900, 700));
            if (!double.IsPositiveInfinity(contentGrid.MaxWidth) || contentGrid.ActualWidth < 850)
                throw new InvalidOperationException("New windows should use the available width.");
            var limited=new AppSettings { UiScale=1 };
            limited.DesktopFrame.Stretch=false;
            var compactWindow=new MainWindow(limited);
            var limitedFrame=(FrameworkElement)compactWindow.Content;
            limitedFrame.Measure(new Size(900,700));
            limitedFrame.Arrange(new Rect(0,0,900,700));
            if(compactWindow.RootContentGrid.ActualWidth>377 || compactWindow.RootContentGrid.MaxWidth!=376)
                throw new InvalidOperationException("Explicit compact width was lost.");
            compactWindow.Media.Dispose();
            if (main.CanDragFrom(main.MasterSlider) || main.CanDragFrom(main.PinButton) ||
                main.CanDragFrom(main.MasterMuteBtn) || main.CanDragFrom(main.MasterMuteIcon) ||
                main.CanDragFrom(main.MiniToggle) || main.CanDragFrom(main.MediaButtons.Toggle) ||
                !main.CanDragFrom(main.AudioBody) || !main.CanDragFrom(main.MasterDeviceName))
                throw new InvalidOperationException("Window drag target classification failed.");
            if (main.Settings.ReverseOrder || main.MasterSlider.RailHeight != 7 ||
                main.MainMicSlider.RailHeight != 7 || flyout.TrayMasterSlider.RailHeight != 7)
                throw new InvalidOperationException("Incorrect layout defaults or slider metrics.");
            CheckPriorities();
            CheckTabSizing(main, flyout);
            CheckMiniAndMedia(main);
            CheckTransportLayout();
            CheckLoudnessPositions();
            CheckSettingsCategories(main);
            CheckPlayerProfiles();
            CheckEmbeddedPlayers(main, flyout);
            CheckCardBackgrounds();
            if (args is ["--screenshots", var path]) Screenshots.Write(path);
            Console.WriteLine("WPF windows, settings, icons and scale template loaded.");
        }
        finally { ThemeManager.Shutdown(); }
    }

    private static void CheckSettingsCategories(MainWindow existing)
    {
        if (existing.ScaleScope.Visibility!=Visibility.Collapsed ||
            existing.ScaleMainBlock.Visibility!=Visibility.Visible ||
            existing.ScaleMiniBlock.Visibility!=Visibility.Collapsed ||
            existing.ScaleTrayBlock.Visibility!=Visibility.Collapsed)
            throw new InvalidOperationException("Shared scaling must show exactly one slider.");

        var settings=new AppSettings { UnifiedScale=false, MainCover=47, TrayCover=59, CoverSize=71 };
        foreach(var place in Enum.GetValues<PlayerPlace>())
        {
            var layout=settings.Layout(place);
            layout.Hidden=((int)place&1)!=0;
            layout.Above=((int)place&2)!=0;
            layout.OneLine=((int)place&4)!=0;
        }
        var window=new MainWindow(settings);
        static RadioButton[] Choices(StackPanel host) =>
            ((UniformGrid)((Border)host.Children[0]).Child).Children.Cast<RadioButton>().ToArray();
        static string State(AppSettings model) => System.Text.Json.JsonSerializer.Serialize(model);
        var old=State(settings);
        var selectors=new[]{window.ScaleScope,window.WindowScope,window.AeroScope,window.PlayerScope};
        var scales=new[]{window.ScaleMainBlock,window.ScaleTrayBlock,window.ScaleMiniBlock};
        foreach(var selector in selectors)
        foreach(var view in new[]{SurfaceMode.Tray,SurfaceMode.Mini,SurfaceMode.Main})
        {
            Choices(selector)[(int)view].IsChecked=true;
            foreach(var host in selectors)
            {
                var buttons=Choices(host);
                if(buttons.Length!=3 || buttons.Count(b=>b.IsChecked==true)!=1 || buttons[(int)view].IsChecked!=true)
                    throw new InvalidOperationException("Settings view mismatch in "+host.Name);
            }
            if(scales.Count(p=>p.Visibility==Visibility.Visible)!=1 || scales[(int)view].Visibility!=Visibility.Visible ||
                (window.MiniCard.Visibility==Visibility.Visible)!=(view==SurfaceMode.Mini) ||
                window.SurfaceOptions.Children.OfType<VolumeSlider>().Single().Value!=settings.Cover(view) ||
                window.AeroOptions.Children.OfType<VolumeSlider>().Count()!=2)
                throw new InvalidOperationException("Unexpected settings in "+view);
            var places=PlayerCategories.Places(view);
            var slots=Choices(window.PlaceScope);
            if (slots.Length!=places.Count) throw new InvalidOperationException("Wrong player layout choices.");
            for(int i=0;i<slots.Length;i++)
            {
                slots[i].IsChecked=true;
                var layout=settings.Layout(places[i]);
                var switches=window.PlayerLayoutsPanel.Children.OfType<CheckBox>().Select(x=>x.IsChecked==true);
                if(!switches.SequenceEqual(new[]{layout.Hidden,layout.Above,layout.OneLine}))
                    throw new InvalidOperationException("Incorrect layout for "+places[i]);
            }
        }
        if(old!=State(settings)) throw new InvalidOperationException("Browsing settings changed the profile.");
        string[] Actions(StackPanel host) => ((StackPanel)((Border)host.Children[0]).Child)
            .Children.OfType<Button>().Select(b=>System.Windows.Automation.AutomationProperties.GetAutomationId(b)).ToArray();
        if(!Actions(window.ProfileCommands).SequenceEqual(new[]{"ExportPreferences","ImportPreferences"}) ||
            !Actions(window.DiagnosticOptions).SequenceEqual(new[]{"ViewLog"}) ||
            !Actions(window.ResetCommands).SequenceEqual(new[]{"RestoreDefaults","FullReset"}) ||
            !window.AppVersionText.Text.Contains(typeof(MainWindow).Assembly.GetName().Version!.ToString(3)))
            throw new InvalidOperationException("Missing service action or version.");
        Console.WriteLine("Settings navigation and eight player layouts verified.");
    }

    private static void CheckCardBackgrounds()
    {
        var settings=new AppSettings { UiScale=1 };
        var window=new MainWindow(settings);
        var tray=new TrayFlyoutWindow(window);
        static void Check(Border card,bool flat,string name)
        {
            if (card.Background is not System.Windows.Media.SolidColorBrush fill ||
                card.BorderBrush is not System.Windows.Media.SolidColorBrush border ||
                (fill.Color.A==0)!=flat || (border.Color.A==0)!=flat || card.BorderThickness!=new Thickness(1))
                throw new InvalidOperationException("Unexpected card brushes or border thickness for "+name);
        }
        foreach (bool flat in new[]{true,false,true})
        {
            settings.HideDeviceCards=flat;
            settings.HideAppCards=!flat;
            window.ApplyNewSettings();
            tray.ApplyMediaSettings();
            foreach(var card in new[]{window.MasterCard,window.MainMicCard,tray.TrayMasterCard,tray.TrayMicCard})
            {
                Check(card,flat,card.Name);
                CardAppearance.Highlight(card,true,"AccentSoftBorderBrush");
                CardAppearance.Highlight(card,false,"AccentSoftBorderBrush");
                Check(card,flat,card.Name);
            }
            if (CardAppearance.GetFlatApps(window)==flat || CardAppearance.GetFlatApps(tray)==flat)
                throw new InvalidOperationException("App preferences are not shared between window and tray.");
        }
        foreach (var (owner,key) in new (Window,string)[]{(window,"VisibleAppTemplate"),(window,"HiddenAppTemplate"),
            (tray,"TrayVisibleAppTemplate"),(tray,"TrayHiddenAppTemplate")})
        {
            var card=(Border)((DataTemplate)owner.Resources[key]).LoadContent();
            var parent=new Border { Child=card };
            parent.Measure(new Size(320,double.PositiveInfinity));
            var size=parent.DesiredSize;
            foreach(bool flat in new[]{false,true,false})
            {
                CardAppearance.SetFlatApps(parent,flat);
                parent.Measure(new Size(320,double.PositiveInfinity));
                Check(card,flat,key);
                if (parent.DesiredSize!=size)throw new InvalidOperationException("Card paint changed the layout of "+key);
            }
        }
        settings.HideDeviceCards=false;
        settings.MiniPlayer=true;
        window.ApplyNewSettings();
        if (window.MasterCard.Background is not System.Windows.Media.SolidColorBrush { Color.A:0 } ||
            window.MasterCard.BorderThickness!=new Thickness(0))
            throw new InvalidOperationException("Mini lost its original transparent surface.");
        settings.MiniPlayer=false;
        window.ApplyNewSettings();
        Check(window.MasterCard,false,"window after mini");
        Console.WriteLine("Shared card styling, geometry and activity reset verified.");
    }

    private static void CheckEmbeddedPlayers(MainWindow main, TrayFlyoutWindow tray)
    {
        foreach (var (window, key) in new (Window, string)[] {
            (main, "VisibleAppTemplate"), (main, "HiddenAppTemplate"),
            (tray, "TrayVisibleAppTemplate"), (tray, "TrayHiddenAppTemplate") })
        {
            var template = (DataTemplate)window.Resources[key];
            if (template.LoadContent() is not Border { Child: StackPanel panel } ||
                panel.Children.Count < 2 ||
                panel.Children[panel.Children.Count - 1] is not MixerPlayers players ||
                panel.Children.OfType<MixerPlayers>().Count() != 1)
                throw new InvalidOperationException("Player must be inside the application card: " + key);
            players.Measure(new Size(300, double.PositiveInfinity));
            if (players.DesiredSize.Height != 0)
                throw new InvalidOperationException("Empty player host consumes space: " + key);
        }
    }

    // Use detached visuals so no real media session or registry mutation is needed.
    private static void CheckPlayerProfiles()
    {
        var settings=new AppSettings{UiScale=1};
        var main=new MainWindow(settings);
        var tray=new TrayFlyoutWindow(main);
        main.ApplyTabSelection("Mixer");
        tray.ApplyTabLayout(TrayFlyoutMode.Mixer);
        if(main.MainMicSection.Parent!=main.AppStack || main.MicPicker.Visibility!=Visibility.Visible ||
           main.OutputPicker.Visibility!=Visibility.Visible || tray.TrayMicPicker.Visibility!=Visibility.Visible)
            throw new InvalidOperationException("Mixer must scroll the microphone and expose device menus.");
        settings.Layout(PlayerPlace.Mixer).Hidden=true;
        settings.MixerSelectors=false;
        main.ApplyNewSettings();
        if(main.MediaButtons.Visibility!=Visibility.Collapsed || main.MicPicker.Visibility!=Visibility.Collapsed ||
           tray.TrayMedia.Visibility!=Visibility.Visible)
            throw new InvalidOperationException("Main and tray mixer settings were coupled.");
        main.ApplyTabSelection("Output");
        if(main.MediaButtons.Visibility!=Visibility.Visible)throw new InvalidOperationException("Output player incorrectly hidden.");
        main.ApplyTabSelection("Input");
        if(main.MainMicSection.Parent!=main.InputDock || main.InputDock.Visibility!=Visibility.Visible)
            throw new InvalidOperationException("Input device card was not restored.");
        foreach(var preset in Enum.GetValues<PlayerWidthPreset>())
        {
            settings.MiniWidthPreset=preset;
            settings.MiniPlayer=true;
            main.ApplyNewSettings();
            if(main.Width!=settings.MiniInnerWidth+8)throw new InvalidOperationException("Unexpected preset width.");
            settings.MiniPlayer=false;
            main.ApplyNewSettings();
        }
        foreach (var (date, expected) in new[] { (new DateTime(2026,12,14),false), (new DateTime(2026,12,15),true), (new DateTime(2027,1,15),true), (new DateTime(2027,1,16),false) })
            if (ThemeManager.DecorationEnabled(DecorationMode.Auto,date)!=expected || !ThemeManager.DecorationEnabled(DecorationMode.On,date) || ThemeManager.DecorationEnabled(DecorationMode.Off,date))
                throw new InvalidOperationException("Decoration season boundary mismatch.");
        ThemeManager.SetDecorations(DecorationMode.On,DecorationMode.Off);
        foreach (var theme in new[]{"NewYear","Dark","Light","Auto"})
        {
            ThemeManager.SetTheme(theme);
            if (!Equals(Application.Current.Resources["HolidayTreesEnabled"],true) || !Equals(Application.Current.Resources["HolidayLightsEnabled"],false))
                throw new InvalidOperationException("Decorations depend on theme.");
        }
        ThemeManager.SetDecorations(DecorationMode.Off,DecorationMode.On);
        if (!Equals(Application.Current.Resources["HolidayTreesEnabled"],false) || !Equals(Application.Current.Resources["HolidayLightsEnabled"],true))
            throw new InvalidOperationException("Decoration modes are not independent.");
        settings.HolidayTrees=DecorationMode.On;
        settings.HolidaySnow=DecorationMode.Off;
        settings.ExtraLights=DecorationMode.On;
        settings.OrnamentThumbs=DecorationMode.Off;
        ThemeManager.SetDecorations(settings);
        var resources=Application.Current.Resources;
        if(!Equals(resources["HolidaySnowEnabled"],false) || !Equals(resources["ExtraLightsEnabled"],true))
            throw new InvalidOperationException("Snow and extra strand are coupled.");
        if(!SystemParameters.HighContrast && (!Equals(resources["HolidayTreeVisibility"],Visibility.Visible) ||
            !Equals(resources["PlainThumbVisibility"],Visibility.Visible) || !Equals(resources["OrnamentVisibility"],Visibility.Collapsed)))
            throw new InvalidOperationException("Seasonal controls do not follow the profile.");
        settings.HolidaySnow=DecorationMode.On;
        settings.OrnamentThumbs=DecorationMode.On;
        ThemeManager.SetDecorations(settings);
        if(!SystemParameters.HighContrast && (!Equals(resources["OrnamentVisibility"],Visibility.Visible) ||
            !Equals(resources["HolidaySnowEnabled"],true)))throw new InvalidOperationException("Ornament or snow did not activate.");
        settings.GarlandMotion=settings.BackgroundSnow=DecorationMode.On;
        settings.HolidaySnow=DecorationMode.Off;
        settings.HolidayLights=DecorationMode.Off;
        settings.ExtraLights=DecorationMode.On;
        settings.ReduceLoad=false;
        ThemeManager.SetDecorations(settings);
        bool allowed=!SystemParameters.HighContrast;
        if(!main.FestiveTrim.Bright || !tray.FestiveTrim.Bright)throw new InvalidOperationException("Garland brightness default.");
        settings.BrightGarlands=false;
        ThemeManager.SetDecorations(settings);
        if(main.FestiveTrim.Bright || tray.FestiveTrim.Bright)throw new InvalidOperationException("Garland brightness setting.");
        settings.BrightGarlands=true;
        ThemeManager.SetDecorations(settings);
        if(!Equals(resources["GarlandMotionEnabled"],allowed) || !Equals(resources["BackgroundSnowEnabled"],allowed)
            || main.FestiveTrim.Running || main.FallingSnow.Running || tray.FestiveTrim.Running || tray.FallingSnow.Running)
            throw new InvalidOperationException("Hidden visuals must not start motion.");
        settings.PauseHolidayMotion=true;
        ThemeManager.SetDecorations(settings);
        if(!Equals(resources["GarlandMotionEnabled"],false) || !Equals(resources["BackgroundSnowEnabled"],false) ||
            !Equals(resources["BackgroundSnowVisibility"],SystemParameters.HighContrast ? Visibility.Collapsed : Visibility.Visible)
            || settings.ReduceLoad || settings.GarlandMotion!=DecorationMode.On || settings.BackgroundSnow!=DecorationMode.On)
            throw new InvalidOperationException("Manual pause changed other preferences or removed the decorations.");
        settings.PauseHolidayMotion=false;
        ThemeManager.SetDecorations(settings);
        if(!Equals(resources["GarlandMotionEnabled"],allowed) || !Equals(resources["BackgroundSnowEnabled"],allowed))
            throw new InvalidOperationException("Manual resume did not restore the requested effects.");
        settings.ReduceLoad=true;
        ThemeManager.SetDecorations(settings);
        if(!Equals(resources["GarlandMotionEnabled"],false) || !Equals(resources["BackgroundSnowEnabled"],false) ||
            settings.GarlandMotion!=DecorationMode.On || settings.BackgroundSnow!=DecorationMode.On)
            throw new InvalidOperationException("Reduced load should suspend both effects without erasing preferences.");
        ThemeManager.SetDecorations(DecorationMode.Auto,DecorationMode.Auto);
        ThemeManager.SetTheme("Dark");
        Console.WriteLine("Per-surface players, device selectors, mini widths and holiday theme verified.");
    }

    private static void CheckLoudnessPositions()
    {
        // Measure the actual card without attaching to an audio endpoint or writing a profile.
        var s=new AppSettings { UiScale=1, MiniPercent=PercentMode.Off, EmptyHeight=EmptyPlayer.Dynamic };
        var main=new MainWindow(s);
        var tray=new TrayFlyoutWindow(main);
        foreach (var mode in new[]{TrayFlyoutMode.Mixer,TrayFlyoutMode.Audio,TrayFlyoutMode.Mini})
        {
            bool mini=mode==TrayFlyoutMode.Mini;
            s.MiniPlayer=mini;
            main.ApplyNewSettings();
            main.ApplyTabSelection(mode==TrayFlyoutMode.Audio?"Output":"Mixer");
            tray.ApplyTabLayout(mode);
            foreach (var position in Enum.GetValues<LoudnessPosition>())
            {
                s.LoudnessButton=position;
                main.ApplyNewSettings();
                tray.ApplyMediaSettings();
                foreach (var strip in new[]{main.MediaButtons,tray.TrayMedia})
                {
                    bool desktop=strip==main.MediaButtons;
                    var action=desktop?main.MasterLoudnessButton:tray.TrayMasterLoudnessBtn;
                    var picker=desktop?main.OutputPicker:tray.TrayOutputPicker;
                    var volume=desktop?main.MasterVolumeRow:tray.TrayMasterVolumeRow;
                    var host=(Grid)strip.Parent;
                    double width=desktop && mini?222:306;
                    void Expect(LoudnessPosition expected)
                    {
                        ContentHeight.InvalidatePath(action,host);
                        host.Measure(new Size(width,double.PositiveInfinity));
                        host.Arrange(new Rect(0,0,width,host.DesiredSize.Height));
                        host.UpdateLayout();
                        if ((action.Visibility==Visibility.Collapsed)!=(expected==LoudnessPosition.Hidden))
                            throw new InvalidOperationException($"Loudness visibility in {strip.Place} for {expected}");
                        if (expected==LoudnessPosition.Hidden)
                        {
                            if (volume.Margin.Right!=0 || strip.Surface.Margin.Right!=0)
                                throw new InvalidOperationException("Hidden loudness leaves a gap.");
                            return;
                        }
                        int row=expected==LoudnessPosition.Above?0:expected==LoudnessPosition.Right?1:2;
                        var p=action.TranslatePoint(new Point(),host);
                        var v=volume.TranslatePoint(new Point(),host);
                        if (Grid.GetRow(action)!=row || action.ActualWidth<=0 || action.ActualHeight<=0 ||
                            p.X< -1 || p.X+action.ActualWidth>width+1 || p.Y< -1 || p.Y+action.ActualHeight>host.ActualHeight+1)
                            throw new InvalidOperationException($"Loudness bounds in {strip.Place} for {expected}");
                        if ((row==0 && (p.Y+action.ActualHeight>v.Y+1 || (picker.Visibility==Visibility.Visible &&
                                p.X+action.ActualWidth>picker.TranslatePoint(new Point(),host).X+1))) ||
                            (row==1 && p.X+1<v.X+volume.ActualWidth) || (row==2 && p.Y+1<v.Y+volume.ActualHeight))
                            throw new InvalidOperationException($"Loudness overlaps output controls in {strip.Place} for {expected}");
                    }
                    strip.Display("","",null,null,false);
                    Expect(position);
                    strip.Display("Track","Artist",false,null,true);
                    Expect(position==LoudnessPosition.Hidden?position:LoudnessPosition.Below);
                    strip.SetActionAvailable(false);
                    Expect(LoudnessPosition.Hidden);
                    strip.SetActionAvailable(true);
                    s.Layout(strip.Place).Hidden=true;
                    strip.SetPlace(strip.Place);
                    Expect(position);
                    s.Layout(strip.Place).Hidden=false;
                    strip.SetPlace(strip.Place);
                    strip.Display("","",null,null,false);
                }
            }
        }
        Console.WriteLine("Loudness positioning verified across window, tray and mini views.");
    }

    private static void CheckTransportLayout()
    {
        // A detached visual has no presentation source driving its next measure.
        // Size the actual card row explicitly and process invalidations synchronously.
        static void Layout(Grid host,MediaStrip strip,double width)
        {
            host.Width=width;
            ContentHeight.InvalidatePath(strip.TitleText,host);
            ContentHeight.InvalidatePath(strip.DurationText,host);
            host.Measure(new Size(width,double.PositiveInfinity));
            host.Arrange(new Rect(0,0,width,host.DesiredSize.Height));
            host.UpdateLayout();
        }

        var options=new AppSettings();
        var window=new MainWindow(options);
        var tray=new TrayFlyoutWindow(window);
        foreach (bool compact in new[]{false,true})
        foreach (bool above in new[]{false,true})
        foreach (bool inline in new[]{true,false})
        foreach (bool wide in new[]{true,false})
        {
            options.MainWideSeek=options.TrayWideSeek=options.MiniWideSeek=wide;
            options.MiniPlayer=compact;
            foreach(var place in Enum.GetValues<PlayerPlace>())
            {
                options.Layout(place).Above=above;
                options.Layout(place).OneLine=inline;
            }
            window.ApplyNewSettings();
            tray.ApplyMediaSettings();
            tray.ApplyTabLayout(compact ? TrayFlyoutMode.Mini : TrayFlyoutMode.Audio);
            foreach (var strip in new[]{window.MediaButtons,tray.TrayMedia})
            {
                var host=(Grid)strip.Parent;
                bool main=strip==window.MediaButtons;
                double width=main && compact ? 222 : 306;
                string label=$"{(main ? "Window" : "Tray")} mini={compact}, above={above}";
                strip.Display(new string('W',80),"Test artist",true,null,true);
                strip.ShowTimeline(true,true);
                strip.PositionText.Text="1:02";
                strip.DurationText.Text="3:57";
                Layout(host,strip,width);
                strip.AlignTransport();
                Layout(host,strip,width);
                if((strip.TitleLine.Orientation==Orientation.Horizontal)!=inline ||
                   (strip.ArtistSeparator.Visibility==Visibility.Visible)!=inline)
                    throw new InvalidOperationException("Artist layout did not follow the selected player.");
                var action=main?window.MasterLoudnessButton:tray.TrayMasterLoudnessBtn;
                if(action.Visibility==Visibility.Visible)
                {
                    double commandY=strip.Commands.TranslatePoint(new Point(0,strip.Commands.ActualHeight/2),host).Y;
                    double actionY=action.TranslatePoint(new Point(0,action.ActualHeight/2),host).Y;
                    if(Math.Abs(commandY-actionY)>1.5)
                        throw new InvalidOperationException($"Loudness offset {actionY-commandY:F2} in {label}");
                }

                double viewport=strip.TitleClip.ActualWidth;
                double line=strip.TitleLine.ActualWidth;
                double track=strip.TitleTrack.ActualWidth;
                double right=strip.DurationText.TranslatePoint(new Point(strip.DurationText.ActualWidth,0),host).X;
                string sizes=$"{label}, host={host.ActualWidth:F2}, viewport={viewport:F2}, text={line:F2}, track={track:F2}, end={right:F2}";
                Console.WriteLine(sizes);
                if (Grid.GetRow(strip.Commands)!=(above ? 1 : 0) || viewport<20 ||
                    strip.Commands.ActualWidth<=0 || strip.Artwork.ActualWidth<=0)
                    throw new InvalidOperationException("Transport layout. "+sizes);
                double distance=TitleMotion.Distance(true,line,viewport);
                if (distance<=0 || line<=viewport || viewport>=width || track+1<line || !strip.TitleClip.ClipToBounds)
                    throw new InvalidOperationException("Long title or viewport measured incorrectly. "+sizes);
                if (Math.Abs(host.ActualWidth-width)>1 || Math.Abs(host.ActualWidth-right)>1 || Math.Abs(strip.SeekSpace.ActualWidth+(wide?0:options.Cover(main?(compact?SurfaceMode.Mini:SurfaceMode.Main):(compact?SurfaceMode.Mini:SurfaceMode.Tray))+8)-host.ActualWidth)>1)
                    throw new InvalidOperationException("Seek row does not span the card. "+sizes);

                var animation=MediaStrip.CreateTitleAnimation(distance);
                if (Timeline.GetDesiredFrameRate(animation).HasValue ||
                    animation.KeyFrames.Count!=2 || animation.KeyFrames[1] is not LinearDoubleKeyFrame slide ||
                    slide.Value!=-distance || animation.KeyFrames[0].KeyTime.TimeSpan!=TimeSpan.FromSeconds(5) ||
                    Math.Abs((slide.KeyTime.TimeSpan.TotalSeconds-5)*TitleMotion.Speed-distance)>.001)
                    throw new InvalidOperationException("Title animation pace or endpoint changed. "+sizes);

                double start=strip.SeekSpace.TranslatePoint(new Point(0,0),host).X;
                if (Math.Abs(start-(wide?0:options.Cover(main?(compact?SurfaceMode.Mini:SurfaceMode.Main):(compact?SurfaceMode.Mini:SurfaceMode.Tray))+8))>1 ||
                    (compact && strip.Artwork.ActualWidth!=options.CoverSize))
                    throw new InvalidOperationException("Cover and seek intersection. "+sizes);
                strip.Display("Hi","",true,null,true);
                Layout(host,strip,width);
                double shortWidth=strip.TitleLine.ActualWidth;
                if (shortWidth<=0 || shortWidth>=viewport || Math.Abs(strip.TitleClip.ActualWidth-viewport)>1 ||
                    TitleMotion.Distance(true,shortWidth,strip.TitleClip.ActualWidth)!=0)
                    throw new InvalidOperationException($"Short title shifted viewport. Text={shortWidth:F2}, now={strip.TitleClip.ActualWidth:F2}. "+sizes);
                strip.Display("","",null,null,false);
                if (strip.SeekSpace.Visibility!=Visibility.Collapsed || Grid.GetRow(strip.Commands)!=0)
                    throw new InvalidOperationException("Idle transport reserved a caption row. "+sizes);
            }
        }
        Console.WriteLine("Mini and normal caption positions and full-width seek row verified.");
    }

    // Reserve all 3 app rows before allocating space to the secondary mic.
    private static void CheckPriorities()
    {
        foreach (bool reverse in new[]{false,true})
        {
            var panel=new PriorityBody();
            var output=new Border { Height=100 };
            var mic=new Border { Height=80 };
            var rows=new Border { Height=150 };
            var heading=new Border { Height=20 };
            var list=new StackPanel();
            list.Children.Add(heading);
            list.Children.Add(rows);
            panel.AppHeading=heading;
            panel.AppRows=rows;
            panel.Children.Add(output);
            panel.Children.Add(mic);
            panel.Children.Add(list);
            Grid.SetRow(output,reverse ? 2 : 0);
            Grid.SetRow(mic,reverse ? 0 : 2);
            foreach (int height in new[]{350,285,250,350})
            {
                panel.Measure(new Size(340,height));
                panel.Arrange(new Rect(0,0,340,height));
                var slot=LayoutInformation.GetLayoutSlot(list);
                var second=LayoutInformation.GetLayoutSlot(mic);
                if (slot.Height<Math.Min(170,height-100) || (height<300 && second.Height>0) ||
                    (height==350 && second.Height<80))
                    throw new InvalidOperationException("Microphone reduced the available application height.");
            }
        }
    }

    // Exercise production settings application without sending system media commands.
    private static void CheckMiniAndMedia(MainWindow main)
    {
        static FrameworkElement Element(MainWindow window, string name) =>
            (FrameworkElement)window.FindName(name);
        var settings = main.Settings;
        if (!settings.MediaCommands || !settings.MediaArtwork || !settings.TrayQuickMenu || !settings.MediaSeek || !settings.HideSeekUntilHover || settings.HighlightActivity || settings.MiniPlayer)
            throw new InvalidOperationException("Unexpected defaults for new settings.");
        settings.LastTab = "Input";
        main.ApplyTabSelection("Input");
        settings.MiniPlayer = true;
        main.ApplyNewSettings();
        foreach (var name in new[] { "NavigationPills", "MixerView", "DevicesView", "MainMicSection" })
            if (Element(main, name).Visibility != Visibility.Collapsed)
                throw new InvalidOperationException("Mini player exposes " + name);
        foreach (var name in new[] { "MasterCard", "MiniDevicesButton" })
            if (Element(main, name).Visibility != Visibility.Visible)
                throw new InvalidOperationException("Mini player missing " + name);
        if (main.Width != 256 || main.MaximizeButton.Visibility != Visibility.Collapsed ||
            main.MiniToggle.Visibility != Visibility.Visible || main.MediaButtons.Visibility != Visibility.Visible)
            throw new InvalidOperationException("Mini controls did not compact.");
        var media = main.MediaButtons;
        if (!media.TransportKeys.Children.OfType<Button>().Where(b=>b.Tag!=null).Select(b => b.Tag as string).SequenceEqual(new[] { "177", "179", "176" }))
            throw new InvalidOperationException("Unexpected media command layout.");
        if (MediaSession.HasMedia(Status.Closed,"stale","artist",true) || MediaSession.HasMedia(Status.Stopped,"stale","artist",false) ||
            !MediaSession.HasMedia(Status.Paused,"","",false) || !MediaSession.HasMedia(Status.Playing,"","",false))
            throw new InvalidOperationException("Incorrect media presence.");
        media.Display("","",null,null,false);
        if (media.Artwork.Visibility!=Visibility.Collapsed || media.SeekSpace.Visibility!=Visibility.Collapsed ||
            main.MasterHeader.Visibility!=Visibility.Visible || main.MasterInlinePercent.Visibility!=Visibility.Collapsed)
            throw new InvalidOperationException("Idle player must hide artwork and seek and keep the default top percentage.");
        media.Display("Track","Artist",true,null,true);
        if (media.Artwork.Visibility!=Visibility.Visible || media.Surface.Height!=PlayerMetrics.Row(true,true,false,false) || Grid.GetRow(media.Commands)!=1 ||
            media.TitleLine.Orientation!=Orientation.Vertical || media.ArtistSeparator.Visibility!=Visibility.Collapsed)
            throw new InvalidOperationException("Missing mini cover or caption above commands.");
        var logo=new System.Windows.Media.DrawingImage();
        media.Display("Track","Artist",true,null,true,logo);
        if(media.FallbackLogo.Source!=logo || media.FallbackLogo.Visibility!=Visibility.Visible ||
            media.FallbackLogo.Width!=16 || media.FallbackLogo.Height!=16 || media.Artwork.Width!=settings.CoverSize)
            throw new InvalidOperationException("The player icon must stay small inside the artwork slot.");
        media.Display("Track","Artist",true,logo,true,logo);
        if(media.FallbackLogo.Visibility!=Visibility.Collapsed || media.Artwork.Background is not System.Windows.Media.ImageBrush)
            throw new InvalidOperationException("Artwork must replace the application icon.");
        media.Display("","",null,null,false,logo);
        if(media.FallbackLogo.Source!=null || media.Artwork.Visibility!=Visibility.Collapsed)
            throw new InvalidOperationException("The artwork slot is visible without media.");
        media.Display("Track","Artist",true,null,true);
        if (!Equals(media.TitleClip.ToolTip,"Track · Artist"))
            throw new InvalidOperationException("Media tooltip lacks a title or artist.");
        foreach(var m in Enum.GetValues<EmptyPlayer>())
        foreach(bool edge in new[]{true,false})
        {
            settings.EmptyHeight=m;
            media.SetEdge(edge);
            media.Display("Track","Artist",true,null,true);
            media.ShowTimeline(true,true);
            var full=media.Height;
            media.Display("","",null,null,false);
            if(media.Artwork.Visibility!=Visibility.Collapsed || media.Commands.IsEnabled ||
                (ViewPolicy.Reserve(m,edge)?media.Height!=full:media.Height!=0))
                throw new InvalidOperationException($"Idle height {m}, edge={edge}.");
        }
        settings.EmptyHeight=EmptyPlayer.Auto;
        media.SetEdge(false);
        media.Display("Track","Artist",true,null,true);
        settings.Layout(PlayerPlace.Mini).Above=false;
        settings.Layout(PlayerPlace.Mini).OneLine=true;
        settings.MiniSignalMeter=false;
        settings.ScrollMediaTitle=false;
        main.MasterMeterTransform.ScaleX=.75;
        main.ApplyNewSettings();
        if (media.Surface.Height!=34 || Grid.GetRow(media.Commands)!=0 || main.MasterMeterTransform.ScaleX!=0 ||
            media.TitleRepeat.Visibility!=Visibility.Collapsed)
            throw new InvalidOperationException("Compact line, static caption or disabled mini meter.");
        settings.Layout(PlayerPlace.Mini).Above=settings.MiniSignalMeter=settings.ScrollMediaTitle=true;
        main.ApplyNewSettings();
        if (Grid.GetRow(media.Commands)!=1) throw new InvalidOperationException("Mini caption setting not restored.");
        var demo=new System.Windows.Media.DrawingImage();
        media.Display("Song","Channel",false,demo,true);
        if (media.Artwork.Background is not System.Windows.Media.ImageBrush)
            throw new InvalidOperationException("Received album art not shown.");
        media.Display("Song","Channel",false,null,true);
        if (media.Artwork.Background is System.Windows.Media.ImageBrush || media.Artwork.Visibility!=Visibility.Visible)
            throw new InvalidOperationException("Stale artwork or missing placeholder on pause.");
        settings.MediaArtwork=false;
        settings.MiniPercent=PercentMode.Right;
        main.ApplyNewSettings();
        if (media.Artwork.Visibility!=Visibility.Collapsed || main.MasterHeader.Visibility!=Visibility.Collapsed ||
            main.MasterInlinePercent.Visibility!=Visibility.Visible)
            throw new InvalidOperationException("Percent alone should be beside slider.");
        settings.MiniShowDeviceName=true;
        settings.MiniPercent=PercentMode.Above;
        main.ApplyNewSettings();
        if (main.MasterHeader.Visibility!=Visibility.Visible || main.MasterPercentText.Visibility!=Visibility.Visible ||
            main.MasterInlinePercent.Visibility!=Visibility.Collapsed)
            throw new InvalidOperationException("Output caption and percentage.");
        settings.MiniShowDeviceName=false;
        settings.MiniPercent=PercentMode.Off;
        settings.MediaArtwork=true;
        media.Display("","",null,null,false);
        settings.MediaCommands = false;
        main.ApplyNewSettings();
        if (media.Visibility != Visibility.Collapsed || Element(main, "ArtworkCheck").IsEnabled)
            throw new InvalidOperationException("Media settings not applied.");
        settings.MediaCommands = true;
        settings.MiniPlayer = false;
        main.ApplyNewSettings();
        if (media.Visibility != Visibility.Visible || !Element(main, "ArtworkCheck").IsEnabled ||
            Element(main, "NavigationPills").Visibility != Visibility.Visible ||
            Element(main, "MiniDevicesButton").Visibility != Visibility.Collapsed ||
            Element(main, "MasterCard").Visibility != Visibility.Collapsed ||
            Element(main, "DevicesView").Visibility != Visibility.Visible ||
            ((RadioButton)Element(main, "TabInput")).IsChecked != true)
            throw new InvalidOperationException("Input tab or media controls not restored.");
        settings.MiniPlayer = true;
        main.ApplyNewSettings();
        settings.MiniPlayer = false;
        main.ApplyNewSettings();
        if (main.Width != 384 || settings.MiniPlayer || main.MiniToggle.Visibility != Visibility.Visible ||
            main.NavHost.Visibility != Visibility.Visible || main.TabInput.IsChecked != true)
            throw new InvalidOperationException("Disabling mini mode lost the previous tab.");
        for (int loop=0;loop<30;loop++)
        {
            settings.DesktopFrame.Locked=loop%2==0;
            settings.PlayerFrame.Locked=loop%3==0;
            settings.MiniPlayer=true;
            settings.MediaSeek=loop%2==0;
            main.ApplyNewSettings();
            if(!main.MiniBack.IsEnabled || !main.MiniToggle.IsEnabled || main.MiniMicButton.Visibility!=Visibility.Visible || main.MiniBack.Visibility!=Visibility.Visible ||
                main.MediaButtons.SeekSpace.Visibility!=Visibility.Collapsed || main.MasterHeader.Visibility!=Visibility.Collapsed)
                throw new InvalidOperationException("Mini controls not restored.");
            settings.MiniPlayer=false;
            main.ApplyNewSettings();
            if(main.TabInput.IsChecked!=true || main.MiniMicButton.Visibility!=Visibility.Collapsed)
                throw new InvalidOperationException("Repeated mini switch.");
        }
        Console.WriteLine("Mini player and media settings verified.");
    }

    // Use the actual data templates without needing sound hardware on the runner.
    private static void CheckTabSizing(MainWindow main, TrayFlyoutWindow flyout)
    {
        static AudioDeviceInfo[] Rows(int count, bool mic = false) =>
            Enumerable.Range(1, count).Select(i => new AudioDeviceInfo {
                Id = i.ToString(), Title = $"Endpoint {i}", Subtitle = i % 2 == 0 ? "Audio" : "",
                IsInput = mic, Status = DeviceStatus.Active
            }).ToArray();

        static void Arrange(Window window, double width, double height)
        {
            var root = (FrameworkElement)window.Content;
            // Run queued binding and template work just as a real tab switch does.
            // Height has already been calculated from the new endpoints at this point.
            for (int pass = 0; pass < 2; pass++)
            {
                root.Dispatcher.Invoke(DispatcherPriority.ContextIdle, new Action(() => { }));
                root.InvalidateMeasure();
                root.Measure(new Size(width, height));
                root.Arrange(new Rect(0, 0, width, height));
                root.UpdateLayout();
            }
        }

        static void VerifyList(Window window, StackPanel rows, double width, double height)
        {
            Arrange(window, width, height);
            var viewport = (ScrollViewer)rows.Parent;
            var active = rows.Children.OfType<ItemsControl>().Single();
            int count = active.Items.Count;
            int realized = Enumerable.Range(0, count).Count(i =>
                active.ItemContainerGenerator.ContainerFromIndex(i) is FrameworkElement { ActualHeight: > 0 });
            string report = $"{window.Title}: window={height:F1}, viewport={viewport.ActualHeight:F1}, " +
                $"list={rows.DesiredSize.Height:F1}, cards={realized}/{count}, scroll={viewport.ScrollableHeight:F1}";
            Console.WriteLine(report);
            if (count == 0 || realized != count || rows.DesiredSize.Height < 100 ||
                viewport.ActualHeight + .5 < rows.DesiredSize.Height || viewport.ScrollableHeight > .5)
                throw new InvalidOperationException("Device list clipped. " + report);
        }

        foreach (var reverse in new[] { false, true })
        {
            main.Settings.ReverseOrder = reverse;
            main.DisabledExpander.IsExpanded = false;
            main.ApplyTabSelection("Mixer");
            if (main.AppsHeading.Visibility != Visibility.Collapsed || main.MainMicHeading.Visibility != Visibility.Collapsed)
                throw new InvalidOperationException("Unexpected mixer headings.");
            double small = main.MeasureTabHeight(1000);
            Arrange(main, main.Width, small);
            main.ApplyTabSelection("Output");
            main.ActiveDevicesList.ItemsSource = Rows(7);
            main.DisabledExpander.Visibility = Visibility.Visible;
            main.OtherDisabledList.ItemsSource = Rows(2);
            double audio = main.MeasureTabHeight(1000);
            if (audio <= small || audio < 480)
                throw new InvalidOperationException($"Seven endpoints need more space. Mixer={small}, Audio={audio}.");
            VerifyList(main, main.DeviceStack, main.Width, audio);
            main.DisabledExpander.IsExpanded = true;
            double expanded = main.MeasureTabHeight(1000);
            if (expanded <= audio)
                throw new InvalidOperationException($"Missing expanded rows. Collapsed={audio}, expanded={expanded}.");
            VerifyList(main, main.DeviceStack, main.Width, expanded);
            // Verify the actual expanded rows, not an arbitrary height increment.
            var offline = main.OtherDisabledList;
            var viewport = (ScrollViewer)main.DeviceStack.Parent;
            if (offline.Items.Count != 2 || !main.DisabledExpander.IsExpanded)
                throw new InvalidOperationException("Missing expanded device items.");
            for (int i = 0; i < offline.Items.Count; i++)
            {
                if (offline.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement row ||
                    row.Visibility != Visibility.Visible || row.ActualHeight <= 0)
                    throw new InvalidOperationException($"Missing expanded device row {i}.");
                double y = row.TranslatePoint(new Point(), viewport).Y;
                if (y < -1 || y + row.ActualHeight > viewport.ActualHeight + 1)
                    throw new InvalidOperationException($"Clipped expanded device row {i}: y={y}, height={row.ActualHeight}.");
            }
            main.ApplyTabSelection("Input");
            main.ActiveDevicesList.ItemsSource = Rows(3, true);
            double inputs = main.MeasureTabHeight(1000);
            if (inputs >= audio) throw new InvalidOperationException("Microphone list did not shrink.");
            VerifyList(main, main.DeviceStack, main.Width, inputs);
            main.ApplyTabSelection("Mixer");
            if (main.MeasureTabHeight(1000) != small) throw new InvalidOperationException("Mixer gap.");
            foreach (var tab in new[] { "Mixer", "Output", "Input" })
            {
                main.ApplyTabSelection(tab);
                if (tab == "Mixer") main.MainMicSection.Visibility = Visibility.Visible;
                Arrange(main, 800, Math.Max(main.MinHeight,230));
                FrameworkElement card = tab == "Input" ? main.MainMicSection : main.MasterCard;
                var y = card.TranslatePoint(new Point(), main.AudioBody).Y;
                if (card.Visibility != Visibility.Visible || card.ActualHeight <= 0 ||
                    y < -1 || y + card.ActualHeight > main.AudioBody.ActualHeight + 1)
                    throw new InvalidOperationException($"Clipped {tab} primary control, reverse={reverse}, y={y}, height={card.ActualHeight}, available={main.AudioBody.ActualHeight}");
            }
            main.ApplyTabSelection("Mixer");
        }

        foreach (double zoom in new[] { .8, 1, 1.8 })
        {
            flyout.RefreshIfVisible(zoom);
            double width = 350 * zoom + 8;
            flyout.ApplyTabLayout(TrayFlyoutMode.Mixer);
            if (flyout.TrayAppsHeading.Visibility != Visibility.Collapsed || flyout.TrayMicHeading.Visibility != Visibility.Collapsed)
                throw new InvalidOperationException("Unexpected tray mixer headings.");
            // Compare settled layout at the same scale and content, including at 80%.
            double MeasureMixer(string phase)
            {
                double initial=flyout.MeasureTabHeight(width,1100);
                Arrange(flyout,width,initial);
                double settled=flyout.MeasureTabHeight(width,1100);
                if (initial!=settled) Arrange(flyout,width,settled);
                double gap=(flyout.TrayAppsPanel.ActualHeight-flyout.TrayAppStack.DesiredSize.Height)*zoom;
                double final=flyout.MeasureTabHeight(width,1100);
                string info=$"{phase} x{zoom:F2}, initial={initial:F2}, settled={settled:F2}, final={final:F2}, gap={gap:F2}, master={flyout.TrayMasterCard.ActualHeight:F2}, mic={flyout.TrayMicSection.ActualHeight:F2}, media={flyout.TrayMedia.ActualHeight:F2}";
                Console.WriteLine(info);
                // FitHeight rounds up and reserves one DIP. Neither an empty row
                // nor a clipped card is allowed after WPF has applied the templates.
                if (settled!=final || gap < -.5 || gap > 2.1 ||
                    flyout.TrayMasterHeader.Visibility!=Visibility.Visible || flyout.TrayMedia.Surface.Height!=42)
                    throw new InvalidOperationException("Tray mixer geometry. "+info);
                return settled;
            }
            double small=MeasureMixer("Initial mixer");
            var playerProbe = new MixerPlayers();
            flyout.TrayAppStack.Children.Add(playerProbe);
            try
            {
                playerProbe.Children.Add(new Border { Height = 42 });
                flyout.ApplicationPlayerHeightChanged(playerProbe);
                double one = MeasureMixer("One embedded player");
                if (one <= small) throw new InvalidOperationException("Tray did not grow for one player.");
                playerProbe.Children.Add(new Border { Height = 42 });
                flyout.ApplicationPlayerHeightChanged(playerProbe);
                if (MeasureMixer("Two embedded players") <= one)
                    throw new InvalidOperationException("Tray did not grow for two players.");
                playerProbe.Children.Clear();
                flyout.ApplicationPlayerHeightChanged(playerProbe);
                if (MeasureMixer("Players removed") != small)
                    throw new InvalidOperationException("Tray did not shrink after players disappeared.");
            }
            finally { flyout.TrayAppStack.Children.Remove(playerProbe); }
            flyout.ApplyTabLayout(TrayFlyoutMode.Audio);
            flyout.TrayActiveDevicesList.ItemsSource = Rows(7);
            double audio = flyout.MeasureTabHeight(width, 1100);
            if (audio <= small) throw new InvalidOperationException("Tray did not expand.");
            VerifyList(flyout, flyout.TrayDeviceStack, width, audio);
            flyout.ApplyTabLayout(TrayFlyoutMode.Microphones);
            flyout.TrayActiveDevicesList.ItemsSource = Rows(32, true);
            if (flyout.MeasureTabHeight(width, 600) != 600)
                throw new InvalidOperationException("Tray work area cap.");
            flyout.ApplyTabLayout(TrayFlyoutMode.Mini);
            double mini=flyout.MeasureTabHeight(width,1100);
            Arrange(flyout,width,mini);
            if (flyout.TrayMasterCard.Visibility!=Visibility.Visible || flyout.TrayMicSection.Visibility!=Visibility.Collapsed ||
                flyout.DeviceScroll.Visibility!=Visibility.Collapsed || flyout.TrayAppsPanel.Visibility!=Visibility.Collapsed ||
                flyout.TrayMasterHeader.Visibility!=Visibility.Visible || flyout.TrayMedia.Surface.Height!=34 || mini>=audio || main.Settings.MiniPlayer)
                throw new InvalidOperationException("Tray mini tab should only show primary audio and transport.");
            flyout.ApplyTabLayout(TrayFlyoutMode.Mixer);
            double restored=MeasureMixer("After mini");
            if (restored!=small) throw new InvalidOperationException($"Tray mixer height changed at {zoom}: {small} -> {restored}.");
            flyout.ApplyTabLayout(TrayFlyoutMode.Mini);
            Arrange(flyout,width,flyout.MeasureTabHeight(width,1100));
            flyout.ApplyTabLayout(TrayFlyoutMode.Mixer);
            if (MeasureMixer("Repeated mini")!=small)
                throw new InvalidOperationException($"Tray mixer accumulated space at {zoom}.");
        }
        Console.WriteLine("Tab sizing verified for main window and tray.");
    }
}
