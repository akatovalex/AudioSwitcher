using AudioSwitch;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

internal static class Smoke
{
    [STAThread]
    public static void Main()
    {
        // Load compiled XAML and templates without starting the audio service or mouse hook.
        var app = new App(startRuntime: false);
        app.InitializeComponent();
        ThemeManager.Initialize("Dark");
        try
        {
            var main = new MainWindow(new AppSettings { LastTab = "Input" });
            var flyout = new TrayFlyoutWindow(main);
            foreach (var window in new Window[] { main, flyout })
            {
                var root = (FrameworkElement)window.Content;
                root.Measure(new Size(358, 600));
                root.Arrange(new Rect(0, 0, 358, 600));
            }
            var popup = (Popup)main.FindName("SettingsPopup");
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
            CheckTabSizing(main, flyout);
            Console.WriteLine("WPF windows, settings, icons and scale template loaded.");
        }
        finally { ThemeManager.Shutdown(); }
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
