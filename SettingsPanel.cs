using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace AudioSwitch;

public partial class MainWindow
{
    private DisplayInfo? _trayDisplay;
    internal double FlyoutScale(TrayFlyoutMode mode) => _settings.ScaleFor(
        mode==TrayFlyoutMode.Mini ? SurfaceMode.Mini : SurfaceMode.Tray, _trayDisplay?.Key ?? "");
    private double TrayScale => FlyoutScale(_trayFlyout?.LastMode ?? TrayFlyoutMode.Mixer);
    private string _editDisplay = "";
    private bool _syncScale;

    private void PageChanged(object sender,RoutedEventArgs e)
    {
        if (sender is not RadioButton {Tag:string value} || !int.TryParse(value,out int page)) return;
        for(int i=0;i<Pages.Children.Count;i++)
            Pages.Children[i].Visibility=i==page ? Visibility.Visible : Visibility.Collapsed;
        PageTitle.SetBinding(TextBlock.TextProperty,new Binding("ToolTip"){Source=sender});
        SettingsScroll.ScrollToTop();
    }

    private void SyncFeatures()
    {
        UnifiedScaleCheck.IsChecked=_settings.UnifiedScale;
        ScaleByDisplayCheck.IsChecked=_settings.ScaleByDisplay;
        RememberTrayCheck.IsChecked=_settings.RememberTray;
        SignalMetersCheck.IsChecked=_settings.SignalMeters;
        HighlightActivityCheck.IsChecked=_settings.HighlightActivity;
        ReduceLoadCheck.IsChecked=_settings.ReduceLoad;
        MiniShowDeviceNameCheck.IsChecked=_settings.MiniShowDeviceName;
        MiniSignalMeterCheck.IsChecked=_settings.MiniSignalMeter;
        MiniTitleAboveCheck.IsChecked=_settings.MiniTitleAbove;
        StandardTitleAboveCheck.IsChecked=_settings.StandardTitleAbove;
        ScrollMediaTitleCheck.IsChecked=_settings.ScrollMediaTitle;
        HideSeekUntilHoverCheck.IsChecked=_settings.HideSeekUntilHover;
        MediaSeekCheck.IsChecked=_settings.MediaSeek;
        if (!PageButtons.Children.OfType<RadioButton>().Any(b=>b.IsChecked==true))
            ((RadioButton)PageButtons.Children[0]).IsChecked=true;
        SyncScale();
    }

    private void FeatureChanged(object sender,RoutedEventArgs e)
    {
        if (_isUpdatingUi || !IsInitialized) return;
        _settings.UnifiedScale=UnifiedScaleCheck.IsChecked==true;
        _settings.ScaleByDisplay=ScaleByDisplayCheck.IsChecked==true;
        _settings.RememberTray=RememberTrayCheck.IsChecked==true;
        _settings.HighlightActivity=HighlightActivityCheck.IsChecked==true;
        _settings.SignalMeters=SignalMetersCheck.IsChecked==true;
        _settings.ReduceLoad=ReduceLoadCheck.IsChecked==true;
        _settings.MiniShowDeviceName=MiniShowDeviceNameCheck.IsChecked==true;
        _settings.MiniSignalMeter=MiniSignalMeterCheck.IsChecked==true;
        _settings.MiniTitleAbove=MiniTitleAboveCheck.IsChecked==true;
        _settings.StandardTitleAbove=StandardTitleAboveCheck.IsChecked==true;
        _settings.ScrollMediaTitle=ScrollMediaTitleCheck.IsChecked==true;
        _settings.HideSeekUntilHover=HideSeekUntilHoverCheck.IsChecked==true;
        _settings.MediaSeek=MediaSeekCheck.IsChecked==true;
        if (sender==UnifiedScaleCheck || sender==ScaleByDisplayCheck)
        {
            SyncScale();
            CommitScale();
        }
        else
        {
            ApplyNewSettings();
            if(sender==ReduceLoadCheck) BuildOptionPages();
            UpdateMainTimers();
            if (!_settings.NeedPeaks) _audioManager?.ReleaseMeterCache();
            if (IsVisible && WindowState!=WindowState.Minimized) RefreshCurrentView();
            _trayFlyout?.RefreshIfVisible(TrayScale);
            SettingsStore.Save(_settings);
        }
    }

    private void SyncScale()
    {
        _syncScale=true;
        try
        {
            var unified=_settings.UnifiedScale;
            ScaleTitle.SetBinding(TextBlock.TextProperty,new Binding(unified ? "ScaleLabel" : "MainScale"){Source=Loc.Instance});
            TrayScaleTitle.Opacity=MiniScaleTitle.Opacity=TrayScaleSlider.Opacity=MiniScaleSlider.Opacity=unified ? .55 : 1;
            SyncValue(ScaleSlider,ScaleResetBtn,SurfaceMode.Main);
            SyncValue(TrayScaleSlider,TrayScaleResetBtn,SurfaceMode.Tray);
            SyncValue(MiniScaleSlider,MiniScaleResetBtn,SurfaceMode.Mini);
        }
        finally { _syncScale=false; }
        UnifiedScaleCheck.IsEnabled=ScaleByDisplayCheck.IsEnabled=!_settings.DesktopFrame.Locked && !_settings.PlayerFrame.Locked;
        ScaleSlider.IsEnabled=ScaleResetBtn.IsEnabled=_settings.MayScale(SurfaceMode.Main);
        TrayScaleSlider.IsEnabled=TrayScaleResetBtn.IsEnabled=_settings.MayScale(SurfaceMode.Tray);
        MiniScaleSlider.IsEnabled=MiniScaleResetBtn.IsEnabled=_settings.MayScale(SurfaceMode.Mini);

        void SyncValue(VolumeSlider slider,Button button,SurfaceMode surface)
        {
            slider.Value=Math.Round(100*_settings.ScaleFor(surface,_editDisplay));
            button.Content=Mark($"{slider.Value:0}%",slider.Value!=120);
        }
    }

    private void ScaleSlider_ValueChanged(object sender,RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncScale || _isUpdatingUi || !IsInitialized || sender is not VolumeSlider slider) return;
        var mode=slider==TrayScaleSlider ? SurfaceMode.Tray : slider==MiniScaleSlider ? SurfaceMode.Mini : SurfaceMode.Main;
        if(!_settings.MayScale(mode)){SyncScale();return;}
        _settings.SetScale(mode,_editDisplay,e.NewValue/100);
        SyncScale();
        if (slider.IsMouseCaptured) _pendingPopupScaleUpdate=true;
        else CommitScale();
    }

    private void CommitScale()
    {
        var view=IsVisible ? DisplayInfo.For(this) : ModeDisplay();
        if (!Locked && _settings.ScaleFor(Mode,view.Key)!=_uiScale)
        {
            _manualHeightOverride=false;
            ApplyUiScale(_settings.ScaleFor(Mode,view.Key), IsVisible);
            if (IsVisible) KeepOnMonitor(_miniActive && ModePoint?.HasTile==true);
        }
        _trayFlyout?.RefreshIfVisible(TrayScale);
        ApplySettingsPopupScale();
        SaveWindowPosition();
        SettingsStore.Save(_settings);
    }

    private void ScaleSlider_DragFinished(object? sender,EventArgs e) => CommitDeferredPopupScale();
    private void CommitDeferredPopupScale() { if (_pendingPopupScaleUpdate) CommitScale(); }
    private void ScaleReset_Click(object sender,RoutedEventArgs e)
    {
        var slider=sender==TrayScaleResetBtn ? TrayScaleSlider : sender==MiniScaleResetBtn ? MiniScaleSlider : ScaleSlider;
        slider.Value=120;
    }
}
