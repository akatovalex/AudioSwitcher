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
    private static string MiniLabel=>L("Hide the Mini tab label","Скрыть подпись «Мини»");
    private static string WideTitle=>L("Seek across the full width","Перемотка на всю ширину");
    private static string StretchTitle=>L("Stretch sliders, cards and titles","Растягивать полосы, карточки и текст");
    private static string Mark(string title,bool changed)=>changed?"●  "+title:title;
    private static Choice SizeChoice(FrameOptions frame)=>new(L("Window size","Размер окна"),
        L("Free|Fit content|Custom","Свободный|По содержимому|Свой").Split('|'),
        (int)frame.Sizing,i=>frame.Sizing=(WindowSizing)i,!frame.Locked);
    private static Choice Axis(FrameOptions frame,bool horizontal)=>new(horizontal?L("Width","Ширина"):L("Height","Высота"),
        L("Free|At most content|At least content|Fit content","Свободная|Не больше содержимого|Не меньше содержимого|По содержимому").Split('|'),
        (int)(horizontal?frame.Width:frame.Height),i=>{if(horizontal)frame.Width=(AxisRule)i;else frame.Height=(AxisRule)i;},!frame.Locked);
    private Choice AlignChoice()=>new(L("Content alignment","Расположение содержимого"),
        L("Auto|Top|Center|Bottom","Авто|Сверху|Центр|Снизу").Split('|'),(int)_settings.Alignment,i=>_settings.Alignment=(ContentDock)i);
    private Choice HeightChoice()=>new(L("Without media","При отсутствии медиа"),
        L("Auto|Dynamic|Fixed|With controls","Авто|Динамическая|Постоянная|С кнопками").Split('|'),
        (int)_settings.EmptyHeight,i=>_settings.EmptyHeight=(EmptyPlayer)i,!_settings.PlayerFrame.Locked);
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
        SetContentWidth();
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
        panel.Children.Add(Caption(Mark(c.Title,c.Value!=0)));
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

    private void Switch(Panel panel,string title,bool value,Action<bool> setter,bool enabled=true,bool baseline=false)
    {
        var check=new CheckBox{Content=Caption(Mark(title,value!=baseline)),Style=(Style)FindResource("MinimalCheckBoxStyle"),
            IsChecked=value,IsEnabled=enabled,Opacity=enabled?1:.5};
        AutomationProperties.SetName(check,title);
        check.Click+=(_,_)=>ApplyChoice(()=>setter(check.IsChecked==true));
        panel.Children.Add(check);
    }

    private void Range(Panel owner,string title,int min,int max,int value,Action<int> setter,bool enabled=true,bool percent=false,int baseline=60)
    {
        var label=Caption(title);
        owner.Children.Add(label);
        var slider=new VolumeSlider{Style=(Style)FindResource("MinimalSliderStyle"),Minimum=min,Maximum=max,Value=value,
            TickFrequency=1,IsSnapToTickEnabled=true,Height=23,IsEnabled=enabled,Opacity=enabled?1:.46,
            ToolTip=enabled?title:LockHint,Margin=new Thickness(5,0,5,2)};
        slider.SetResourceReference(Control.ForegroundProperty,"AccentBrush");
        AutomationProperties.SetName(slider,title);
        void Update(int v)=>label.Text=Mark(title,v!=baseline)+"   "+v+(percent?"%":"");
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

    private void SetCover(SurfaceMode mode,int size)
    {
        if(mode!=SurfaceMode.Tray && _settings.Frame(mode==SurfaceMode.Mini).Locked)return;
        if(mode==SurfaceMode.Main)_settings.MainCover=size;
        else if(mode==SurfaceMode.Tray)_settings.TrayCover=size;
        else _settings.CoverSize=size;
        MediaButtons.AlignTransport();
        _trayFlyout?.TrayMedia.AlignTransport();
        QueueFit();
    }

    private void BuildOptionPages()
    {
        foreach(var panel in new[]{WindowOptions,AeroOptions,PlayerOptions,GeneralLockPanel,DiagnosticOptions}) panel.Children.Clear();
        HolidayOptions.Children.Clear();
        var holiday = Group(HolidayOptions, L("Festive decorations", "Праздничное оформление"));
        var modes = L("AUTO|ON|OFF", "АВТО|ВКЛ|ВЫКЛ").Split('|');
        Segment(holiday, new Choice(L("Trees", "Ёлочки"), modes, (int)_settings.HolidayTrees, i => {
            _settings.HolidayTrees = (DecorationMode)i;
            ThemeManager.SetDecorations(_settings.HolidayTrees, _settings.HolidayLights);
        }));
        Segment(holiday, new Choice(L("Garlands", "Гирлянды"), modes, (int)_settings.HolidayLights, i => {
            _settings.HolidayLights = (DecorationMode)i;
            ThemeManager.SetDecorations(_settings.HolidayTrees, _settings.HolidayLights);
        }));
        holiday.Children.Add(Caption(L("Auto: December 15 through January 15", "Авто: с 15 декабря по 15 января"), true));
        Switch(GeneralLockPanel,LockLabel,Locked,v=>Frame.Locked=v);
        if(Locked) GeneralLockPanel.Children.Add(Caption(LockHint,true));
        BuildDiagnostics();
        BuildPlayers();
        foreach(var mode in new[]{SurfaceMode.Main,SurfaceMode.Mini})
        {
            var frame=_settings.Frame(mode==SurfaceMode.Mini);
            var bounds=Group(WindowOptions,SurfaceName(mode));
            Switch(bounds,LockLabel,frame.Locked,v=>frame.Locked=v);
            Segment(bounds,SizeChoice(frame));
            if(frame.Sizing==WindowSizing.Custom)
            {
                Segment(bounds,Axis(frame,true),true);
                Segment(bounds,Axis(frame,false),true);
            }
            Switch(bounds,StretchTitle,frame.Stretch,v=>frame.Stretch=v);
            bounds.Children.Add(Caption(L("Right-click a blank area of the window to fill the monitor width.",
                "Чтобы занять всю ширину монитора, нажмите ПКМ на свободном месте окна."),true));
        }
        var sizing=Group(WindowOptions,L("Common options","Общие настройки"));
        Switch(sizing,ProviderLabel,_settings.HideProvider,v=>_settings.HideProvider=v);
        Switch(sizing,MiniLabel,_settings.HideMiniLabel,v=>_settings.HideMiniLabel=v);
        Switch(sizing,L("Always on top","Поверх остальных окон"),_settings.AlwaysOnTop,v=>_settings.AlwaysOnTop=v);
        Segment(sizing,AlignChoice());
        var reset=new Button{Content=ResetTitle,IsEnabled=!Locked,Margin=new Thickness(2,4,2,0),Style=(Style)FindResource("PopupMenuBtnStyle")};
        reset.Click+=(_,_)=>ResetSize();
        sizing.Children.Add(reset);
        foreach(var mode in new[]{SurfaceMode.Main,SurfaceMode.Tray})
        {
            var group=Group(WindowOptions,SurfaceName(mode));
            bool tray=mode==SurfaceMode.Tray;
            Switch(group,SelectorLabel,tray?_settings.TraySelectors:_settings.MixerSelectors,v=>{
                if(tray)_settings.TraySelectors=v;else _settings.MixerSelectors=v;
            },baseline:true);
            Segment(group,PercentChoice(mode));
            Segment(group,TabsChoice(mode==SurfaceMode.Tray));
        }
        Segment(PlayerOptions,MiniWidthChoice());
        Segment(PlayerOptions,PercentChoice(SurfaceMode.Mini));
        Switch(PlayerOptions,L("Larger playback buttons when space allows","Крупнее кнопки плеера, если есть место"),
            _settings.LargeTransport,v=>_settings.LargeTransport=v);
        foreach(var mode in new[]{SurfaceMode.Mini,SurfaceMode.Main,SurfaceMode.Tray})
        {
            var box=Group(PlayerOptions,SurfaceName(mode));
            bool mini=mode==SurfaceMode.Mini;
            Range(box,CoverTitle,mini?44:32,72,_settings.Cover(mode),i=>SetCover(mode,i),
                mode==SurfaceMode.Tray || !_settings.Frame(mini).Locked,baseline:mini?60:40);
            Switch(box,WideTitle,_settings.WideSeek(mode),v=>_settings.SetWideSeek(mode,v),baseline:true);
        }
        Segment(PlayerOptions,new Choice(L("Elapsed time and handle","Пройденная часть и бегунок"),
            L("Neutral|Scarlet|Theme","Нейтральный|Алый|Цвет темы").Split('|'),(int)_settings.SeekColor,i=>_settings.SeekColor=(TimelineColor)i));
        Switch(PlayerOptions,L("Allow rewind if native repeat is unavailable","Разрешить возврат к началу, если плеер не поддерживает повтор"),
            _settings.AllowSeekRepeat,v=>_settings.AllowSeekRepeat=v,baseline:true);
        Segment(PlayerOptions,HeightChoice(),true);
        PlayerOptions.Children.Add(Caption(L("Auto keeps height at a screen edge. Fixed hides playback. With controls keeps inactive buttons.",
            "Авто сохраняет высоту у края экрана. Постоянная скрывает плеер. «С кнопками» оставляет неактивное управление."),true));
        if(_settings.PlayerFrame.Locked) PlayerOptions.Children.Add(Caption(LockHint,true));
        foreach(var mode in Enum.GetValues<SurfaceMode>())
        {
            var g=_settings.Glass(mode);
            var group=Group(AeroOptions,SurfaceName(mode));
            Switch(group,GlassTitle,g.Enabled,v=>g.Enabled=v);
            bool uniform=mode!=SurfaceMode.Tray && (!GlassEffect.CanBlur || g.Blur==0 || _settings.ReduceLoad ||
                mode==Mode && _glass is {NativeBlur:false});
            Range(group,uniform? L("Window opacity","Непрозрачность окна") : L("Background opacity","Непрозрачность фона"),
                uniform?55:25,100,uniform?Math.Max(55,g.Opacity):g.Opacity,
                i=>{g.Opacity=i; ApplyGlass();},true,true,70);
            Range(group,L("Control opacity","Непрозрачность элементов"),55,100,g.Controls,
                i=>{g.Controls=i;ApplyGlass();},true,true,90);
            bool can=mode!=SurfaceMode.Tray && GlassEffect.CanBlur && !_settings.ReduceLoad;
            if(can && mode==Mode && g.Enabled && g.Blur>0 && _glass is {NativeBlur:false})
                group.Children.Add(Caption(L("Windows declined blur. Using window opacity.",
                    "Windows отклонила запрос на размытие. Используется прозрачность окна."),true));
            Switch(group,L("System blur","Системное размытие"),g.Blur>0 && can,v=>g.Blur=v?30:0,can,can);
            group.Children.Add(Caption(can?L("Windows controls blur strength. Without blur the window fades as a whole.",
                "Силу размытия выбирает Windows. Без него меняется прозрачность всего окна."):
                mode==SurfaceMode.Tray?L("Tray transparency works without blur.","Прозрачность трея работает без размытия."):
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
