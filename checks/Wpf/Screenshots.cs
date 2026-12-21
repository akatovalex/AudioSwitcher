using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AudioSwitch;

// Capture the WPF visuals without recording desktop content or real audio sessions.
internal static class Screenshots
{
    internal static void Write(string directory)
    {
        Directory.CreateDirectory(directory);
        var main = new MainWindow(new AppSettings());
        var tray = new TrayFlyoutWindow(main);
        var output = new AudioDeviceInfo {
            Id = "demo-1", Title = "Наушники", Subtitle = "USB Audio", IsFavorite = true,
            IsDefault = true, IsDefaultCommunications = true, Status = DeviceStatus.Active
        };
        var speakers = new AudioDeviceInfo {
            Id = "demo-2", Title = "Динамики", Subtitle = "Realtek Audio", Status = DeviceStatus.Active
        };
        static AppSessionVm Session(uint id, string title, int volume) =>
            new(new AppSessionSnapshot(id, title, title, volume, false, false, id == 1,
                false, null, null, null, .25f), (_, _) => { });

        var cover = new DrawingGroup();
        using (var dc = cover.Open())
        {
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(36,29,91), Color.FromRgb(250,129,106), 65), null, new Rect(0,0,40,40));
            dc.DrawEllipse(Brushes.PeachPuff, null, new Point(27,14), 6,6);
            dc.DrawGeometry(Brushes.MidnightBlue, null, Geometry.Parse("M0,26 L9,19 21,27 31,22 40,26 40,40 0,40Z"));
        }
        var image = new DrawingImage(cover);
        main.ApplyTabSelection("Mixer");
        main.MediaButtons.Display("Сумерки", "Аудио · демо", true, image, true);
        tray.TrayMedia.Display("Сумерки", "Аудио · демо", true, image, true);
        main.MasterDeviceName.Text = "Наушники · USB Audio";
        main.MasterSlider.Value = 64;
        main.MasterPercentText.Text = "64%";
        main.MasterMuteIcon.Data = IconAssets.SpeakerOnGeometry;
        main.MasterFillClip.Rect = IconAssets.CreateSpeakerFillClipRect(64, false);
        main.MasterMeterTransform.ScaleX = .4;
        main.MainMicSection.Visibility = Visibility.Visible;
        main.MainMicDeviceName.Text = "Микрофон · USB Audio";
        main.MainMicSlider.Value = 82;
        main.MainMicPercentText.Text = "82%";
        main.MainMicMuteIcon.Data = IconAssets.MicOnGeometry;
        main.MainMicFillClip.Rect = IconAssets.CreateMicFillClipRect(82, false);
        main.MainMicMeterTransform.ScaleX = .22;
        main.AppsList.ItemsSource = new[] { Session(1, "Музыка", 78), Session(2, "Браузер", 36) };
        Capture(main, "mixer", main.Width, () => main.MeasureTabHeight(1000));

        main.Settings.MiniPlayer = true;
        main.ApplyNewSettings();
        // Demonstration of the hover state, entirely synthetic.
        main.MediaButtons.ShowTimeline(true,true);
        main.MediaButtons.SeekBar.Value=333;
        main.MediaButtons.PositionText.Text="1:08";
        main.MediaButtons.DurationText.Text="3:24";
        Capture(main, "mini", main.Width, () => main.MeasureTabHeight(1000));

        tray.RefreshIfVisible(1);
        tray.ApplyTabLayout(TrayFlyoutMode.Audio);
        tray.NavAudio.IsChecked = true;
        tray.TrayActiveDevicesList.ItemsSource = new[] { output, speakers };
        tray.TrayDisabledExpander.Visibility = Visibility.Visible;
        tray.TrayDisabledHeaderText.Text = Loc.Instance.FormatDisabledHeader(1);
        tray.TrayMasterDeviceName.Text = "Наушники · USB Audio";
        tray.TrayMasterSlider.Value = 64;
        tray.TrayMasterPercentText.Text = "64%";
        tray.TrayMasterMuteIcon.Data = IconAssets.SpeakerOnGeometry;
        tray.TrayMasterFillClip.Rect = IconAssets.CreateSpeakerFillClipRect(64, false);
        tray.TrayMasterMeterTransform.ScaleX = .4;
        Capture(tray, "tray", 358, () => tray.MeasureTabHeight(358, 1000));

        void Capture(Window view, string name, double width, Func<double> measure)
        {
            var root = (FrameworkElement)view.Content;
            double height = 900;
            for (int pass = 0; pass < 3; pass++)
            {
                root.Dispatcher.Invoke(DispatcherPriority.ContextIdle, new Action(() => { }));
                root.Measure(new Size(width, height));
                root.Arrange(new Rect(0, 0, width, height));
                root.UpdateLayout();
                height = Math.Ceiling(measure());
            }
            var drawing = new DrawingVisual();
            using (var dc = drawing.RenderOpen())
            {
                dc.DrawRectangle(ThemeManager.GetBrush("WindowBgBrush"), null, new Rect(0,0,width,height));
                var brush = new VisualBrush(root) { Stretch = Stretch.Fill, AutoLayoutContent = false };
                dc.DrawRectangle(brush, null, new Rect(root.Margin.Left, root.Margin.Top, root.ActualWidth, root.ActualHeight));
            }
            var image = new RenderTargetBitmap((int)width * 2, (int)height * 2, 192, 192, PixelFormats.Pbgra32);
            image.Render(drawing);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var file = File.Create(Path.Combine(directory, name + ".png"));
            encoder.Save(file);
            Console.WriteLine($"WPF screenshot {name}: {image.PixelWidth} x {image.PixelHeight}");
        }
    }
}
