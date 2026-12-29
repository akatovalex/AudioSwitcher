using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace AudioSwitch;

public sealed partial class Loc
{
    public string DiagnosticsTitle => IsEnglish ? "Settings and diagnostics" : "Настройки и диагностика";
    public string LogTitle => IsEnglish ? "Error log" : "Журнал ошибок";
}

public partial class MainWindow
{
    private Window? _logWindow;

    private void BuildDiagnostics()
    {
        var log=Diagnostics.Log;
        void Command(Panel host,string id,string glyph,string text,Action execute)
        {
            var row=new DockPanel();
            row.Children.Add(new TextBlock { FontFamily=new FontFamily("Segoe MDL2 Assets"), FontSize=13,
                Text=glyph, Margin=new Thickness(0,0,8,0), VerticalAlignment=VerticalAlignment.Center });
            row.Children.Add(new TextBlock { Text=text,TextWrapping=TextWrapping.Wrap });
            var button=new Button { Content=row,Style=(Style)FindResource("PopupMenuBtnStyle"),
                HorizontalContentAlignment=HorizontalAlignment.Stretch };
            System.Windows.Automation.AutomationProperties.SetName(button,text);
            System.Windows.Automation.AutomationProperties.SetAutomationId(button,id);
            button.Click+=(_,_)=>execute();
            host.Children.Add(button);
        }
        var transfer=Group(ProfileCommands,L("Import and export","Перенос настроек"));
        Command(transfer,"ExportPreferences","\uE898",L("Export settings…","Экспорт настроек…"),ExportPreferences);
        Command(transfer,"ImportPreferences","\uE896",L("Import settings…","Импорт настроек…"),ImportPreferences);
        transfer.Children.Add(Caption(L("JSON includes favorites, list order and window positions.",
            "В JSON сохраняются избранное, порядок списков и положение окон."),true));

        var reset=Group(ResetCommands,L("Reset settings","Сброс настроек"));
        Command(reset,"RestoreDefaults","\uE7A7",L("Restore defaults…","Настройки по умолчанию…"),()=>RestoreDefaults(false));
        Command(reset,"FullReset","\uE74D",L("Full reset…","Полный сброс…"),()=>RestoreDefaults(true));
        reset.Children.Add(Caption(L("Only a full reset also clears favorites, hidden apps, order and startup. Both actions require confirmation.",
            "Полный сброс также очищает избранное, скрытые приложения и порядок списков, отключает автозапуск. Оба действия требуют подтверждения."),true));

        var box=Group(DiagnosticOptions,Loc.Instance.LogTitle);
        Switch(box,L("Save errors on this PC","Сохранять ошибки на этом компьютере"),
            _settings.LogErrors,v=>_settings.LogErrors=v);
        Switch(box,L("Include recent actions","Добавлять последние действия"),
            _settings.DetailedDiagnostics,v=>_settings.DetailedDiagnostics=v,_settings.LogErrors);
        box.Children.Add(Caption(L("Off by default. Up to 5 MiB locally. No media titles, URLs or file paths. Turning logging off keeps existing entries.",
            "По умолчанию выключено. До 5 МиБ на компьютере. Без названий медиа, ссылок и путей к файлам. После отключения старые записи сохраняются."),true));
        if(log.PreviousExit)box.Children.Add(Caption(L("The previous session ended unexpectedly.","Предыдущий сеанс завершился некорректно.")));
        Command(box,"ViewLog","\uE9F9",L("View error log","Открыть журнал ошибок"),ShowErrorLog);
    }

    private void RestoreDefaults(bool all)
    {
        SettingsPopup.IsOpen=false;
        var prompt=all?L("Reset preferences, favorites, hidden apps, order and startup? Existing logs will remain.",
            "Сбросить настройки, избранное, скрытые приложения, порядок и автозапуск? Журнал останется."):
            L("Restore defaults? Favorites, hidden apps, order, startup and existing logs will be kept.",
              "Восстановить настройки по умолчанию? Избранное, скрытые приложения, порядок, автозапуск и журнал сохранятся.");
        if(MessageBox.Show(prompt,"AudioSwitch",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        if(all && StartupManager.IsEnabled() && !StartupManager.SetEnabled(false))
        {
            MessageBox.Show(L("Could not disable startup. Reset cancelled.","Не удалось отключить автозапуск. Сброс отменён."),"AudioSwitch");
            return;
        }
        ApplyPreferences(null,all);
        SettingsStore.Save(_settings);
    }

    private bool _applyingProfile;
    private void ApplyPreferences(AppSettings? profile,bool all=false)
    {
        _logWindow?.Close();
        _trayFlyout?.HideFlyout();
        _isUpdatingUi=_applyingProfile=true;
        try
        {
            if(_miniActive){_settings.MiniPlayer=false;SetMiniMode(false);}
            WindowState=WindowState.Normal;
            if(profile==null)_settings.Reset(all);
            else _settings.CopyFrom(profile);
            bool mini=_settings.MiniPlayer;
            _settings.MiniPlayer=false;
            ++_placementVersion;
            _restoreQueued=false;
            _lastWideDisplay=null;
            _manualHeightOverride=_externalPlacement=false;
            Loc.Instance.SetLanguage(_settings.Language);
            ThemeManager.SetDecorations(_settings);
            ThemeManager.SetTheme(_settings.Theme);
            ApplyLock();
            ApplyTabSelection(_settings.LastTab);
            ApplyUiScale(_settings.UiScale,IsVisible);
            _settings.MiniPlayer=mini;
            SyncSettingsControls();
            RefreshJumpList();
            RefreshStaticIcon();
            UpdateTrayVisuals();
            Topmost=_settings.AlwaysOnTop;
        }
        finally{_isUpdatingUi=_applyingProfile=false;}
        if(IsLoaded && IsVisible)
        {
            RefreshCurrentView();
            if(profile==null)
            {
                ResetSize();
                var area=GetCurrentMonitorWorkAreaDip();
                Left=area.Left+Math.Max(0,(area.Width-Width)/2);
                Top=area.Top+Math.Max(0,(area.Height-Height)/2);
            }
            else
            {
                ApplyDisplayScale(ModeDisplay());
                RestoreSize();
                RestoreModePosition();
            }
        }
        UpdateMainTimers();
    }

    private void ShowErrorLog()
    {
        SettingsPopup.IsOpen=false;
        if(_logWindow!=null){_logWindow.WindowState=WindowState.Normal;_logWindow.Activate();return;}
        var log=Diagnostics.Log;
        var root=new DockPanel{Margin=new Thickness(12)};
        var window=new Window{Title="AudioSwitch · "+Loc.Instance.LogTitle,Width=730,Height=490,
            MinWidth=400,MinHeight=310,Content=root,WindowStartupLocation=WindowStartupLocation.CenterScreen,Icon=Icon};
        _logWindow=window;
        window.Closed+=(_,_)=>_logWindow=null;
        root.SetResourceReference(BackgroundProperty,"WindowBgBrush");
        window.SetResourceReference(BackgroundProperty,"WindowBgBrush");
        var buttons=new WrapPanel{Margin=new Thickness(0,0,0,8)};
        DockPanel.SetDock(buttons,Dock.Top);
        root.Children.Add(buttons);
        var list=new ListBox{MaxHeight=140,MinHeight=46,Margin=new Thickness(0,0,0,8)};
        DockPanel.SetDock(list,Dock.Top);
        root.Children.Add(list);
        var detail=new TextBox{IsReadOnly=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Padding=new Thickness(6)};
        root.Children.Add(detail);
        foreach(Control field in new Control[]{list,detail})
        {
            field.SetResourceReference(BackgroundProperty,"CardBgBrush");
            field.SetResourceReference(ForegroundProperty,"TextPrimaryBrush");
        }
        string[] entries=[];
        string Empty()=>L("No saved errors.","Сохранённых ошибок нет.");
        void Refresh()
        {
            entries=log.Read();
            list.ItemsSource=entries.Select(s=>s.Split('\n')[0]).ToArray();
            list.SelectedIndex=entries.Length>0?0:-1;
            if(entries.Length==0)detail.Text=Empty();
        }
        list.SelectionChanged+=(_,_)=>detail.Text=list.SelectedIndex>=0 && list.SelectedIndex<entries.Length?entries[list.SelectedIndex]:Empty();
        void Safe(Action action)
        {
            try{action();}
            catch(Exception){MessageBox.Show(window,L("Unable to complete this action.","Не удалось выполнить действие."),window.Title);}
        }
        void Add(string label,Action action)
        {
            var button=new Button{Content=label,Padding=new Thickness(8,4,8,4),Margin=new Thickness(2)};
            button.Click+=(_,_)=>Safe(action);
            buttons.Children.Add(button);
        }
        void Copy(string text){if(entries.Length>0)Clipboard.SetText(text);}
        Add(L("Copy latest","Копировать последнюю"),()=>Copy(entries.FirstOrDefault()??""));
        Add(L("Copy selected","Копировать выбранную"),()=>Copy(detail.Text));
        Add(L("Copy all","Копировать всё"),()=>Copy(string.Join(Environment.NewLine+Environment.NewLine,entries)));
        Add(L("Refresh","Обновить"),Refresh);
        Add(L("Open folder","Открыть папку"),()=>{
            if(Directory.Exists(log.Folder))Process.Start(new ProcessStartInfo(log.Folder){UseShellExecute=true});
            else detail.Text=Empty();
        });
        Add(L("Clear","Очистить"),()=>{
            if(MessageBox.Show(window,L("Delete all saved errors?","Удалить все сохранённые ошибки?"),window.Title,
                MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            if(Directory.Exists(log.Folder))log.Clear();
            Refresh();
        });
        window.Show();
        Safe(Refresh);
    }

    private void WatchPreferences()
    {
        void Watch(CheckBox box,bool baseline)
        {
            void Update()=>box.Tag=box.IsChecked!=baseline?"Changed":null;
            box.Checked+=(_,_)=>Update();
            box.Unchecked+=(_,_)=>Update();
            Update();
        }
        foreach(var box in new[]{ReverseOrderCheck,DeviceMenuCheck,AutostartCheck,ScaleByDisplayCheck,
            HighlightActivityCheck,ReduceLoadCheck,MiniShowDeviceNameCheck})Watch(box,false);
        foreach(var box in new[]{QuickMenuCheck,MediaCheck,ArtworkCheck,UnifiedScaleCheck,RememberTrayCheck,SignalMetersCheck,
            MiniSignalMeterCheck,ScrollMediaTitleCheck,HideSeekUntilHoverCheck,MediaSeekCheck,MinimizeToTrayCheck})Watch(box,true);
    }
}
