using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace AudioSwitch;

public sealed partial class Loc
{
    public string DiagnosticsTitle=>IsEnglish?"Diagnostics":"Диагностика";
}

public partial class MainWindow
{
    private Window? _logWindow;

    private void BuildDiagnostics()
    {
        var log=Diagnostics.Log;
        void Command(Panel host,string text,Action execute)
        {
            var button=new Button{Content=text,Margin=new Thickness(2,4,2,0),Style=(Style)FindResource("PopupMenuBtnStyle")};
            button.Click+=(_,_)=>execute();
            host.Children.Add(button);
        }
        GeneralLockPanel.Children.Add(Caption(L("●  A dot or line marks a changed setting","●  Точка или линия отмечает изменённую настройку"),true));
        Command(GeneralLockPanel,L("Restore defaults","Настройки по умолчанию"),()=>RestoreDefaults(false));
        Command(GeneralLockPanel,L("Full reset","Полный сброс"),()=>RestoreDefaults(true));
        var box=Group(DiagnosticOptions,Loc.Instance.DiagnosticsTitle);
        Switch(box,L("Save errors on this PC","Сохранять ошибки на этом компьютере"),
            _settings.LogErrors,v=>_settings.LogErrors=v);
        Switch(box,L("Include recent actions","Добавлять последние действия"),
            _settings.DetailedDiagnostics,v=>_settings.DetailedDiagnostics=v,_settings.LogErrors);
        box.Children.Add(Caption(L("Off by default. Up to 5 MiB locally. No media titles, URLs or file paths. Turning logging off keeps existing entries.",
            "По умолчанию выключено. До 5 МиБ на компьютере. Без названий медиа, ссылок и путей к файлам. После отключения старые записи сохраняются."),true));
        if(log.PreviousExit)box.Children.Add(Caption(L("The previous session ended unexpectedly.","Предыдущий сеанс завершился некорректно.")));
        Command(box,L("View error log","Открыть журнал ошибок"),ShowErrorLog);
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
        _logWindow?.Close();
        _trayFlyout?.HideFlyout();
        _isUpdatingUi=true;
        try
        {
            if(_miniActive){_settings.MiniPlayer=false;SetMiniMode(false);}
            WindowState=WindowState.Normal;
            _settings.Reset(all);
            ++_placementVersion;
            _restoreQueued=false;
            _lastWideDisplay=null;
            _manualHeightOverride=_externalPlacement=false;
            Loc.Instance.SetLanguage(_settings.Language);
            ThemeManager.SetTheme(_settings.Theme);
            ApplyLock();
            ApplyTabSelection(_settings.LastTab);
            ApplyUiScale(_settings.UiScale,IsVisible);
            SyncSettingsControls();
            RefreshStaticIcon();
            UpdateTrayVisuals();
            Topmost=false;
        }
        finally{_isUpdatingUi=false;}
        if(IsLoaded && IsVisible)
        {
            RefreshCurrentView();
            ResetSize();
            var area=GetCurrentMonitorWorkAreaDip();
            Left=area.Left+Math.Max(0,(area.Width-Width)/2);
            Top=area.Top+Math.Max(0,(area.Height-Height)/2);
        }
        UpdateMainTimers();
        SettingsStore.Save(_settings);
    }

    private void ShowErrorLog()
    {
        SettingsPopup.IsOpen=false;
        if(_logWindow!=null){_logWindow.WindowState=WindowState.Normal;_logWindow.Activate();return;}
        var log=Diagnostics.Log;
        var root=new DockPanel{Margin=new Thickness(12)};
        var window=new Window{Title="AudioSwitch · "+Loc.Instance.DiagnosticsTitle,Width=730,Height=490,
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
            HighlightActivityCheck,ReduceLoadCheck,MiniShowDeviceNameCheck,StandardTitleAboveCheck})Watch(box,false);
        foreach(var box in new[]{QuickMenuCheck,MediaCheck,ArtworkCheck,UnifiedScaleCheck,RememberTrayCheck,SignalMetersCheck,
            MiniSignalMeterCheck,MiniTitleAboveCheck,ScrollMediaTitleCheck,HideSeekUntilHoverCheck,MediaSeekCheck,MinimizeToTrayCheck})Watch(box,true);
    }
}
