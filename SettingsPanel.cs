using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace AudioSwitch;

public partial class MainWindow
{
    private DisplayInfo? _trayDisplay;
    private double TrayScale => _settings.ScaleFor(SurfaceMode.Tray,_trayDisplay?.Key ?? "");
    private SurfaceMode _editing;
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
        MiniVolumeCheck.IsChecked=_settings.MiniVolume;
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
        _settings.MiniVolume=MiniVolumeCheck.IsChecked==true;
        _settings.MediaSeek=MediaSeekCheck.IsChecked==true;
        if (sender==UnifiedScaleCheck || sender==ScaleByDisplayCheck)
        {
            SyncScale();
            CommitScale();
        }
        else
        {
            ApplyNewSettings();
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
        ScaleModes.Visibility=_settings.UnifiedScale ? Visibility.Collapsed : Visibility.Visible;
        ((RadioButton)ScaleModes.Children[(int)_editing]).IsChecked=true;
        ScaleSlider.Value=Math.Round(100*_settings.ScaleFor(_editing,_editDisplay));
        ScaleResetBtn.Content=$"{ScaleSlider.Value:0}%";
        _syncScale=false;
    }

    private void ScaleSurfaceChanged(object sender,RoutedEventArgs e)
    {
        if (_syncScale || sender is not RadioButton { Tag:string tag } || !int.TryParse(tag,out int index)) return;
        _editing=(SurfaceMode)index;
        SyncScale();
    }

    private void ScaleSlider_ValueChanged(object sender,RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncScale || _isUpdatingUi || !IsInitialized) return;
        _settings.SetScale(_editing,_editDisplay,e.NewValue/100);
        ScaleResetBtn.Content=$"{e.NewValue:0}%";
        if (ScaleSlider.IsMouseCaptured) _pendingPopupScaleUpdate=true;
        else CommitScale();
    }

    private void CommitScale()
    {
        var view=IsVisible ? DisplayInfo.For(this) : ModeDisplay();
        if (_settings.ScaleFor(Mode,view.Key)!=_uiScale)
        {
            _manualHeightOverride=false;
            ApplyUiScale(_settings.ScaleFor(Mode,view.Key), IsVisible);
            if (IsVisible) KeepOnMonitor(false);
        }
        _trayFlyout?.RefreshIfVisible(TrayScale);
        ApplySettingsPopupScale();
        SaveWindowPosition();
        SettingsStore.Save(_settings);
    }

    private void ScaleSlider_DragFinished(object? sender,EventArgs e) => CommitDeferredPopupScale();
    private void CommitDeferredPopupScale() { if (_pendingPopupScaleUpdate) CommitScale(); }
    private void ScaleReset_Click(object sender,RoutedEventArgs e) => ScaleSlider.Value=100;

    internal void ToggleTrayMini()
    {
        _trayFlyout?.HideFlyout();
        MiniToggle_Click(this,new RoutedEventArgs());
        ShowMainWindow();
        RestoreModePosition();
    }
}
