using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace AudioSwitch;

public sealed partial class Loc
{
    public string BehaviorGroup => IsEnglish ? "Startup and behavior" : "Запуск и поведение";
    public string CommonGroup => IsEnglish ? "Shared settings" : "Общие настройки";
    public string ChangeLegend => IsEnglish ? "A dot or line marks a changed setting." : "Точка или линия отмечает изменённую настройку.";
    public string ScopeGroup => IsEnglish ? "Customize view" : "Настройки режима";
    public string SeekGroup => IsEnglish ? "Seek bar" : "Перемотка";
    public string MixerGroup => IsEnglish ? "Mixer and performance" : "Микшер и нагрузка";
    public string DeviceGroup => IsEnglish ? "Audio devices" : "Звуковые устройства";
    public string AudioToolsGroup => IsEnglish ? "Windows sound tools" : "Звук в Windows";
    public string LayoutGroup => IsEnglish ? "Player layout" : "Расположение плеера";
    public string TrayBehaviorGroup => IsEnglish ? "Tray behavior" : "Поведение трея";
}

public partial class MainWindow
{
    // Editing a view is navigation. Do not switch windows, change scale or save preferences.
    private SurfaceMode _editSurface;
    private readonly List<UniformGrid> _surfacePickers = new();

    private UniformGrid Pills(Panel host, string title, string[] labels, int selected, Action<int> select,
        string id = "", bool wrap = false, bool enabled = true)
    {
        var row = new UniformGrid { Columns = wrap ? 2 : labels.Length };
        var track = new Border { Child = row, Padding = new Thickness(2), CornerRadius = new CornerRadius(8),
            Margin = new Thickness(1, 1, 1, 5) };
        track.SetResourceReference(Border.BackgroundProperty, "PillTrackBgBrush");
        host.Children.Add(track);
        for (int i = 0; i < labels.Length; i++)
        {
            int index = i;
            var name = title + " · " + labels[i];
            var button = new RadioButton
            {
                Style = (Style)FindResource("TabPillStyle"),
                Content = new Viewbox { StretchDirection = StretchDirection.DownOnly,
                    Child = new TextBlock { Text = labels[i], FontSize = 11 } },
                ToolTip = enabled ? name : LockHint,
                IsChecked = i == selected, IsEnabled = enabled, Opacity = enabled ? 1 : .55
            };
            AutomationProperties.SetName(button, name);
            if (id.Length > 0) AutomationProperties.SetAutomationId(button, $"{id}.{i}");
            // Siblings share a radio group. Set the initial value before attaching the handler.
            button.Checked += (_, _) => select(index);
            row.Children.Add(button);
        }
        return row;
    }

    private void BuildSurfacePickers()
    {
        _surfacePickers.Clear();
        string[] labels = L("Window|Tray|Mini player", "Окно|Трей|Мини-плеер").Split('|');
        foreach (StackPanel host in new[] { ScaleScope, WindowScope, AeroScope, PlayerScope })
        {
            host.Children.Clear();
            _surfacePickers.Add(Pills(host, Loc.Instance.ScopeGroup, labels, (int)_editSurface,
                i => SelectSurface((SurfaceMode)i), host.Name));
        }
        BuildSurfaceOptions();
    }

    private void SelectSurface(SurfaceMode next)
    {
        if (_editSurface == next) return;
        _editSurface = next;
        foreach (var row in _surfacePickers)
            ((RadioButton)row.Children[(int)next]).IsChecked = true;
        BuildSurfaceOptions();
    }

    private void UpdateScaleScope()
    {
        bool shared = _settings.UnifiedScale;
        ScaleScope.Visibility = shared ? Visibility.Collapsed : Visibility.Visible;
        ScaleMainBlock.Visibility = shared || _editSurface == SurfaceMode.Main ? Visibility.Visible : Visibility.Collapsed;
        ScaleTrayBlock.Visibility = !shared && _editSurface == SurfaceMode.Tray ? Visibility.Visible : Visibility.Collapsed;
        ScaleMiniBlock.Visibility = !shared && _editSurface == SurfaceMode.Mini ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BuildSurfaceOptions()
    {
        UpdateScaleScope();
        WindowView.Children.Clear();
        AeroOptions.Children.Clear();
        SurfaceOptions.Children.Clear();
        var mode = _editSurface;
        bool mini = mode == SurfaceMode.Mini;
        MiniCard.Visibility = mini ? Visibility.Visible : Visibility.Collapsed;
        BuildWindowView(_editSurface);
        BuildTransparency(_editSurface);
        Range(SurfaceOptions, CoverTitle, mini ? 44 : 32, 72, _settings.Cover(mode),
            i => SetCover(mode, i), mode == SurfaceMode.Tray || !_settings.Frame(mini).Locked, baseline: 60);
        Switch(SurfaceOptions, WideTitle, _settings.WideSeek(mode), v => _settings.SetWideSeek(mode, v), baseline: true);
        BuildPlayers();
    }
}
