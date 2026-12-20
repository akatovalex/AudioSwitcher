using AudioSwitch;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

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
            if (args is ["--perf"])
            {
                app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
                MeterRun.Run();
                return;
            }
            var main = new MainWindow(new AppSettings { LastTab = "Input" });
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
            if (styles.Children.Count != 5 || styles.Children.Cast<RadioButton>().Any(b => b.Content is not Image { Source: not null }))
                throw new InvalidOperationException("Incomplete icon picker.");
            if (flyout.FindName("TrayFooter") == null || main.Icon == null)
                throw new InvalidOperationException("Missing tray footer or application icon.");
            if (main.ResizeMode != ResizeMode.CanResize || main.AllowsTransparency ||
                System.Windows.Shell.WindowChrome.GetWindowChrome(main) == null ||
                main.FindName("MaximizeButton") is not Button)
                throw new InvalidOperationException("Resizable shell window is incomplete.");
            var contentGrid = (Grid)main.FindName("RootContentGrid");
            var frame = (FrameworkElement)main.Content;
            frame.Measure(new Size(900, 700));
            frame.Arrange(new Rect(0, 0, 900, 700));
            if (contentGrid.ActualWidth > contentGrid.MaxWidth + 1)
                throw new InvalidOperationException("Wide window stretches compact content.");
            if (main.CanDragFrom(main.MasterSlider) || main.CanDragFrom(main.PinButton) ||
                main.CanDragFrom(main.MiniToggle) || main.CanDragFrom(main.MediaButtons.Toggle) ||
                !main.CanDragFrom(main.AudioBody) || !main.CanDragFrom(main.MasterDeviceName))
                throw new InvalidOperationException("Window drag target classification failed.");
            if (main.Settings.ReverseOrder || main.MasterSlider.RailHeight != 7 ||
                main.MainMicSlider.RailHeight != 7 || flyout.TrayMasterSlider.RailHeight != 7)
                throw new InvalidOperationException("Incorrect layout defaults or slider metrics.");
            CheckTabSizing(main, flyout);
            CheckMiniAndMedia(main);
            if (args is ["--screenshots", var path]) Screenshots.Write(path);
            Console.WriteLine("WPF windows, settings, icons and scale template loaded.");
        }
        finally { ThemeManager.Shutdown(); }
    }

    // Exercise production settings application without sending system media commands.
    private static void CheckMiniAndMedia(MainWindow main)
    {
        static FrameworkElement Element(MainWindow window, string name) =>
            (FrameworkElement)window.FindName(name);
        var settings = main.Settings;
        if (!settings.MediaCommands || !settings.MediaArtwork || !settings.TrayQuickMenu || !settings.ShowMiniButton || settings.MiniPlayer)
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
        if (!media.Commands.Children.OfType<Button>().Select(b => b.Tag as string).SequenceEqual(new[] { "177", "179", "176" }))
            throw new InvalidOperationException("Unexpected media command layout.");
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
        settings.ShowMiniButton = false;
        settings.MiniPlayer = false;
        main.ApplyNewSettings();
        if (main.Width != 384 || settings.MiniPlayer || main.MiniToggle.Visibility != Visibility.Collapsed ||
            main.NavHost.Visibility != Visibility.Visible || main.TabInput.IsChecked != true)
            throw new InvalidOperationException("Disabling mini mode lost the previous tab.");
        for (int loop=0;loop<30;loop++)
        {
            settings.MiniPlayer=true;
            settings.MediaSeek=loop%2==0;
            main.ApplyNewSettings();
            if(main.MiniMicButton.Visibility!=Visibility.Visible || main.MiniBack.Visibility!=Visibility.Visible ||
                (main.MediaButtons.SeekSpace.Visibility==Visibility.Visible)!=settings.MediaSeek)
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
            if (expanded < audio + 100)
                throw new InvalidOperationException($"Missing expanded rows. Collapsed={audio}, expanded={expanded}.");
            VerifyList(main, main.DeviceStack, main.Width, expanded);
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
                Arrange(main, 800, 212);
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
            double small = flyout.MeasureTabHeight(width, 1100);
            Arrange(flyout, width, small);
            flyout.ApplyTabLayout(TrayFlyoutMode.Audio);
            flyout.TrayActiveDevicesList.ItemsSource = Rows(7);
            double audio = flyout.MeasureTabHeight(width, 1100);
            if (audio <= small) throw new InvalidOperationException("Tray did not expand.");
            VerifyList(flyout, flyout.TrayDeviceStack, width, audio);
            flyout.ApplyTabLayout(TrayFlyoutMode.Microphones);
            flyout.TrayActiveDevicesList.ItemsSource = Rows(32, true);
            if (flyout.MeasureTabHeight(width, 600) != 600)
                throw new InvalidOperationException("Tray work area cap.");
            flyout.ApplyTabLayout(TrayFlyoutMode.Mixer);
            if (flyout.MeasureTabHeight(width, 1100) != small)
                throw new InvalidOperationException("Tray mixer gap.");
        }
        Console.WriteLine("Tab sizing verified for main window and tray.");
    }
}
