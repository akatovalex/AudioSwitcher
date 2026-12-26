using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace AudioSwitch;

public partial class MainWindow
{
    private static string L(string en,string ru)=>Loc.Instance.IsEnglish?en:ru;
    private static string SurfaceName(SurfaceMode m)=>m switch {
        SurfaceMode.Tray=>L("Tray","Трей"), SurfaceMode.Mini=>L("Mini player","Мини-плеер"), _=>L("Main window","Основное окно") };
    private sealed record Choice(string Title,string[] Items,int Value,Action<int> Set,bool Enabled=true);
    private Choice PercentChoice(SurfaceMode mode)=>new(L("Volume percentage","Проценты громкости"),
        L("Above|Right|Off","Сверху|Справа|Выкл").Split('|'),(int)_settings.Percent(mode),i=>{
            if(mode==SurfaceMode.Main) _settings.MainPercent=(PercentMode)i;
            else if(mode==SurfaceMode.Mini) _settings.MiniPercent=(PercentMode)i;
            else _settings.TrayPercent=(PercentMode)i;
        });
    private Choice TabsChoice(bool tray)=>new(L("Tab labels","Отображение вкладок"),
        L("Both|Icons|Text|Auto","Оба|Значки|Текст|Авто").Split('|'),(int)(tray?_settings.TrayTabs:_settings.MainTabs),
        i=>{if(tray)_settings.TrayTabs=(TabView)i;else _settings.MainTabs=(TabView)i;});
    private Choice SizeChoice()=>new(L("Window size","Размер окна"),L("Free|Fit content","Свободный|По содержимому").Split('|'),
        (int)_settings.Sizing,i=>_settings.Sizing=(WindowSizing)i,!Locked);
    private Choice AlignChoice()=>new(L("Content alignment","Расположение содержимого"),
        L("Auto|Top|Center|Bottom","Авто|Сверху|Центр|Снизу").Split('|'),(int)_settings.Alignment,i=>_settings.Alignment=(ContentDock)i);
    private Choice HeightChoice()=>new(L("Without media","При отсутствии медиа"),
        L("Auto|Dynamic|Fixed|With controls","Авто|Динамическая|Постоянная|С кнопками").Split('|'),
        (int)_settings.EmptyHeight,i=>_settings.EmptyHeight=(EmptyPlayer)i,!Locked);
    private string LockLabel=>L("Lock window position and size","Заблокировать положение и размеры окна");
    private string LockHint=>L("Unlock the window to change its dimensions, scale or cover size.",
        "Снимите блокировку окна, чтобы менять размеры, масштаб или обложку.");
    private void LockNotice()=>MessageBox.Show(LockHint,"AudioSwitch",MessageBoxButton.OK,MessageBoxImage.Information);
    private static string GlassTitle=>L("Translucent mode (Aero)","Полупрозрачный режим (Aero)");
    private static string CoverTitle=>L("Cover size","Размер обложки");
    private static string ResetTitle=>L("Reset window size","Сбросить размеры окна");

    private void ApplyChoice(Action change)
    {
        if(_isUpdatingUi || _isExplicitExit) return;
        bool locked=Locked,fit=Following;
        change();
        if(fit!=Following)
        {
            if(Following && WindowState==WindowState.Maximized) WindowState=WindowState.Normal;
            _manualHeightOverride=_externalPlacement=false;
        }
        Topmost=_settings.AlwaysOnTop;
        if(locked!=Locked) ApplyLock();
        _isUpdatingUi=true;
        try { SyncSettingsControls(); }
        finally { _isUpdatingUi=false; }
        QueueFit();
        _trayFlyout?.RefreshIfVisible(TrayScale);
        SettingsStore.Save(_settings);
    }

    private static TextBlock Caption(string value,bool note=false)
    {
        var t=new TextBlock{Text=value,TextWrapping=TextWrapping.Wrap,FontSize=note?10.5:11.5,
            Margin=new Thickness(3,4,3,3),FontWeight=note?FontWeights.Normal:FontWeights.Medium};
        t.SetResourceReference(TextBlock.ForegroundProperty,note?"TextMutedBrush":"TextPrimaryBrush");
        return t;
    }

    private static StackPanel Group(Panel owner,string title)
    {
        var panel=new StackPanel();
        var card=new Border{Child=panel,CornerRadius=new CornerRadius(10),Padding=new Thickness(6),Margin=new Thickness(0,2,0,5)};
        card.SetResourceReference(Border.BackgroundProperty,"CardBgBrush");
        owner.Children.Add(card);
        var header=Caption(title);
        header.FontWeight=FontWeights.SemiBold;
        header.SetResourceReference(TextBlock.ForegroundProperty,"AccentTextBrush");
        panel.Children.Add(header);
        return panel;
    }

    private void Segment(Panel panel,Choice c,bool wrap=false)
    {
        panel.Children.Add(Caption(c.Title));
        var row=new UniformGrid{Columns=wrap?2:c.Items.Length};
        var border=new Border{Child=row,Padding=new Thickness(2),CornerRadius=new CornerRadius(8),Margin=new Thickness(1,1,1,4)};
        border.SetResourceReference(Border.BackgroundProperty,"PillTrackBgBrush");
        panel.Children.Add(border);
        for(int i=0;i<c.Items.Length;i++)
        {
            var index=i;
            var btn=new RadioButton{IsChecked=c.Value==index,IsEnabled=c.Enabled,Opacity=c.Enabled?1:.55,
                Style=(Style)FindResource("TabPillStyle"),Content=new Viewbox{StretchDirection=StretchDirection.DownOnly,
                    Child=new TextBlock{Text=c.Items[i],FontSize=11}},ToolTip=c.Enabled?c.Title+" · "+c.Items[i]:LockHint};
            AutomationProperties.SetName(btn,c.Title+" · "+c.Items[i]);
            btn.Click+=(_,_)=>{if(index!=c.Value) ApplyChoice(()=>c.Set(index));};
            row.Children.Add(btn);
        }
    }

    private void Switch(Panel panel,string title,bool value,Action<bool> setter,bool enabled=true)
    {
        var check=new CheckBox{Content=Caption(title),Style=(Style)FindResource("MinimalCheckBoxStyle"),
            IsChecked=value,IsEnabled=enabled,Opacity=enabled?1:.5};
        AutomationProperties.SetName(check,title);
        check.Click+=(_,_)=>ApplyChoice(()=>setter(check.IsChecked==true));
        panel.Children.Add(check);
    }

    private void Range(Panel owner,string title,int min,int max,int value,Action<int> setter,bool enabled=true,bool percent=false)
    {
        var label=Caption(title);
        owner.Children.Add(label);
        var slider=new VolumeSlider{Style=(Style)FindResource("MinimalSliderStyle"),Minimum=min,Maximum=max,Value=value,
            TickFrequency=1,IsSnapToTickEnabled=true,Height=23,IsEnabled=enabled,Opacity=enabled?1:.46,
            ToolTip=enabled?title:LockHint,Margin=new Thickness(5,0,5,2)};
        slider.SetResourceReference(Control.ForegroundProperty,"AccentBrush");
        AutomationProperties.SetName(slider,title);
        void Update(int v)=>label.Text=title+"   "+v+(percent?"%":"");
        Update(value);
        slider.ValueChanged+=(_,e)=>{
            int v=(int)Math.Round(e.NewValue);
            Update(v);
            setter(v);
            if(!slider.IsMouseCaptured) SettingsStore.Save(_settings);
        };
        slider.DragFinished+=(_,_)=>SettingsStore.Save(_settings);
        owner.Children.Add(slider);
    }

    private void SetCover(int size)
    {
        if(Locked) return;
        _settings.CoverSize=size;
        MediaButtons.AlignTransport();
        _trayFlyout?.TrayMedia.AlignTransport();
        QueueFit();
    }

    private void BuildOptionPages()
    {
        foreach(var panel in new[]{WindowOptions,AeroOptions,PlayerOptions,GeneralLockPanel}) panel.Children.Clear();
        Switch(GeneralLockPanel,LockLabel,Locked,v=>_settings.GeometryLocked=v);
        if(Locked) GeneralLockPanel.Children.Add(Caption(LockHint,true));
        var sizing=Group(WindowOptions,L("Position and size","Размеры и положение"));
        Switch(sizing,LockLabel,Locked,v=>_settings.GeometryLocked=v);
        Switch(sizing,L("Always on top","Поверх остальных окон"),_settings.AlwaysOnTop,v=>_settings.AlwaysOnTop=v);
        if(Locked) sizing.Children.Add(Caption(LockHint,true));
        Segment(sizing,SizeChoice());
        Switch(sizing,L("Limit enlargement to content size","Ограничивать увеличение окна размером содержимого"),
            _settings.LimitGrowth,v=>_settings.LimitGrowth=v,!Locked && !Following);
        if(Following) sizing.Children.Add(Caption(L("Fit content already limits the window. Your free-size preference is saved.",
            "Размер уже ограничен содержимым. Выбор для свободного режима сохранён."),true));
        Segment(sizing,AlignChoice());
        var reset=new Button{Content=ResetTitle,IsEnabled=!Locked,Margin=new Thickness(2,4,2,0),Style=(Style)FindResource("PopupMenuBtnStyle")};
        reset.Click+=(_,_)=>ResetSize();
        sizing.Children.Add(reset);
        foreach(var mode in new[]{SurfaceMode.Main,SurfaceMode.Tray})
        {
            var group=Group(WindowOptions,SurfaceName(mode));
            Segment(group,PercentChoice(mode));
            Segment(group,TabsChoice(mode==SurfaceMode.Tray));
        }
        Segment(PlayerOptions,PercentChoice(SurfaceMode.Mini));
        Range(PlayerOptions,CoverTitle,44,72,_settings.CoverSize,SetCover,!Locked);
        Segment(PlayerOptions,HeightChoice(),true);
        PlayerOptions.Children.Add(Caption(L("Auto keeps height at a screen edge. Fixed hides playback. With controls keeps inactive buttons.",
            "Авто сохраняет высоту у края экрана. Постоянная скрывает плеер. «С кнопками» оставляет неактивное управление."),true));
        if(Locked) PlayerOptions.Children.Add(Caption(LockHint,true));
        foreach(var mode in Enum.GetValues<SurfaceMode>())
        {
            var g=_settings.Glass(mode);
            var group=Group(AeroOptions,SurfaceName(mode));
            Switch(group,GlassTitle,g.Enabled,v=>g.Enabled=v);
            bool uniform=mode!=SurfaceMode.Tray && (!GlassEffect.CanBlur || g.Blur==0 || _settings.ReduceLoad ||
                mode==Mode && _glass is {NativeBlur:false});
            Range(group,uniform? L("Window opacity","Непрозрачность окна") : L("Background opacity","Непрозрачность фона"),
                uniform?55:25,100,uniform?Math.Max(55,g.Opacity):g.Opacity,
                i=>{g.Opacity=i; ApplyGlass();},true,true);
            bool can=mode!=SurfaceMode.Tray && GlassEffect.CanBlur && !_settings.ReduceLoad;
            if(can && mode==Mode && g.Enabled && g.Blur>0 && _glass is {NativeBlur:false})
                group.Children.Add(Caption(L("Windows declined blur. Using window opacity.",
                    "Windows отклонила запрос на размытие. Используется прозрачность окна."),true));
            Switch(group,L("System blur","Системное размытие"),g.Blur>0 && can,v=>g.Blur=v?30:0,can);
            group.Children.Add(Caption(can?L("Windows controls blur strength. Without blur the window fades as a whole.",
                "Силу размытия выбирает Windows. Без него меняется прозрачность всего окна."):
                mode==SurfaceMode.Tray?L("Tray uses background transparency only.","В трее доступна только прозрачность фона."):
                L("Blur needs Windows 11 22H2 or later and standard power mode. Fallback fades the entire window.",
                "Размытие доступно с Windows 11 22H2 без снижения нагрузки. Иначе прозрачность применяется ко всему окну."),true));
        }
        var icons=Group(WindowOptions,L("Taskbar icon","Иконка панели задач"));
        Switch(icons,L("Dynamic taskbar icon","Динамическая иконка на панели задач"),false,_=>{},false);
        icons.Children.Add(Caption(L("Preview only in the Windows test tool. The tray icon still follows volume.",
            "Проверяется отдельно в тестовой утилите. Иконка трея по-прежнему показывает громкость."),true));
        AeroOptions.Children.Add(Caption(L("The mini tab in the tray uses mini opacity with no blur.",
            "Мини-плеер в трее использует свою прозрачность без размытия."),true));
    }
}
