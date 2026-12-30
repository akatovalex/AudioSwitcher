using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace AudioSwitch;

public partial class MainWindow
{
    private static string L(string en,string ru)=>Loc.Instance.IsEnglish?en:ru;
    private sealed record Choice(string Title,string[] Items,int Value,Action<int> Set,bool Enabled=true,int Default=0);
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
        (int)frame.Sizing,i=>frame.Sizing=(WindowSizing)i,!frame.Locked,(int)WindowSizing.Content);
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
    private static string ConstantTitle=>L("Keep opacity on hover","Постоянная прозрачность");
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

    private StackPanel Group(Panel owner,string title)
    {
        var panel=new StackPanel();
        owner.Children.Add(new Border { Child=panel,Style=(Style)FindResource("SettingsCard") });
        panel.Children.Add(new TextBlock { Text=title,Style=(Style)FindResource("SettingsHeading") });
        return panel;
    }

    private void Segment(Panel panel,Choice c,bool wrap=false)
    {
        panel.Children.Add(Caption(Mark(c.Title,c.Value!=c.Default)));
        Pills(panel,c.Title,c.Items,c.Value,i=>{
            if(i!=c.Value) ApplyChoice(()=>c.Set(i));
        },wrap:wrap,enabled:c.Enabled);
    }

    private void Switch(Panel panel,string title,bool value,Action<bool> setter,bool enabled=true,bool baseline=false)
    {
        var check=new CheckBox{Content=new TextBlock{Text=title,TextWrapping=TextWrapping.Wrap},
            Tag=value!=baseline?"Changed":null,Style=(Style)FindResource("MinimalCheckBoxStyle"),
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
        foreach(var panel in new[]{WindowOptions,PlayerOptions,GeneralOptions,DiagnosticOptions,DeviceOptions,
            SharedPlayerOptions,SeekOptions,MixerOptions,ProfileCommands,ResetCommands}) panel.Children.Clear();
        CardOptions.Children.Clear();
        var cards=Group(CardOptions,L("Card backgrounds","Фон карточек"));
        Switch(cards,L("Hide for current output and microphone","Скрывать у текущего устройства и микрофона"),
            _settings.HideDeviceCards,v=>_settings.HideDeviceCards=v,baseline:true);
        Switch(cards,L("Hide for applications","Скрывать у приложений"),
            _settings.HideAppCards,v=>_settings.HideAppCards=v);
        cards.Children.Add(Caption(L("Applies to the window and tray. Spacing and controls stay the same.",
            "Для окна и трея. Отступы и кнопки остаются на своих местах."),true));
        HolidayOptions.Children.Clear();
        var holiday = Group(HolidayOptions, L("Festive decorations", "Праздничное оформление"));
        var modes = L("AUTO|ON|OFF", "АВТО|ВКЛ|ВЫКЛ").Split('|');
        void Decorate(string title,DecorationMode chosen,Action<DecorationMode> apply,
            Panel? parent=null,DecorationMode baseline=DecorationMode.Auto)=>
            Segment(parent??holiday,new Choice(title,modes,(int)chosen,i=>{
                apply((DecorationMode)i);
                ThemeManager.SetDecorations(_settings);
            },Default:(int)baseline));
        Decorate(L("Trees","Ёлочки"),_settings.HolidayTrees,v=>_settings.HolidayTrees=v);
        Decorate(L("Garlands","Гирлянды"),_settings.HolidayLights,v=>_settings.HolidayLights=v);
        Decorate(L("More garlands","Больше гирлянд"),_settings.ExtraLights,v=>_settings.ExtraLights=v);
        Switch(holiday,L("Brighter garlands","Яркие гирлянды"),_settings.BrightGarlands,v=>{
            _settings.BrightGarlands=v;
            ThemeManager.SetDecorations(_settings);
        },baseline:true);
        Decorate(L("Snow along the edges","Снег по краям"),_settings.HolidaySnow,v=>_settings.HolidaySnow=v,baseline:DecorationMode.Off);
        Decorate(L("Ornaments on sliders","Шарики вместо ползунков"),_settings.OrnamentThumbs,v=>_settings.OrnamentThumbs=v);
        holiday.Children.Add(Caption(L("Auto runs from December 15 through January 15.",
            "Авто действует с 15 декабря по 15 января включительно."),true));
        var motion=Group(HolidayOptions,L("Animation","Анимация"));
        Switch(motion,L("Pause decorative animation","Приостановить анимацию"),_settings.PauseHolidayMotion,v=>{
            _settings.PauseHolidayMotion=v;
            ThemeManager.SetDecorations(_settings);
        });
        Decorate(L("Garland glow","Переливы гирлянд"),_settings.GarlandMotion,v=>_settings.GarlandMotion=v,
            motion);
        Decorate(L("Falling snow in the background","Падающий снег на фоне"),_settings.BackgroundSnow,v=>_settings.BackgroundSnow=v,
            motion);
        motion.Children.Add(Caption(_settings.PauseHolidayMotion
            ? L("Decorations stay still. Turn off pause to use the selected effects.",
                "Украшения неподвижны. Снимите паузу, чтобы вернуть выбранные эффекты.")
            : L("Lights pulse on visible strands. Background snow is independent of the edge decorations.",
                "Меняется яркость включённых гирлянд. Снег на фоне работает отдельно от снежинок по краям."),true));
        if(SystemParameters.HighContrast)
            motion.Children.Add(Caption(L("High contrast hides decorations.","В режиме высокой контрастности украшения скрыты."),true));
        else if(_settings.ReduceLoad)
            motion.Children.Add(Caption(L("Reduced load pauses both effects.","Режим сниженной нагрузки приостанавливает оба эффекта."),true));
        else if(!SystemParameters.ClientAreaAnimation)
            motion.Children.Add(Caption(L("Windows animations are off. Auto keeps decorations still. Select On for each effect you want to animate.",
                "В Windows отключена анимация. В режиме «Авто» украшения неподвижны. Выберите «ВКЛ» для каждого нужного эффекта."),true));
        Switch(MixerOptions,L("Prioritize playing apps in Mixer","Приоритет звучащих приложений в микшере"),
            _settings.PrioritizePlayingApps,v=>_settings.PrioritizePlayingApps=v,baseline:true);
        MixerOptions.Children.Add(Caption(L("Playing media stays closest to the output. Other audible apps move down.",
            "Играющее медиа ближе всего к динамику. Остальные звучащие приложения уходят вниз."),true));
        BuildDiagnostics();
        Switch(GeneralOptions,L("Always on top","Поверх остальных окон"),_settings.AlwaysOnTop,v=>_settings.AlwaysOnTop=v);
        Segment(DeviceOptions,new Choice(L("Loudness button","Кнопка тонокомпенсации"),
            L("Right of volume|Above volume|Below (classic)|Hide everywhere",
              "Справа от полосы|Над полосой|Снизу, как раньше|Скрыть везде").Split('|'),
            (int)_settings.LoudnessButton,i=>_settings.LoudnessButton=(LoudnessPosition)i),wrap:true);
        DeviceOptions.Children.Add(Caption(L(
            "Position applies without a player. During playback the button stays next to the controls. Hiding it also removes it from device lists.",
            "Положение действует без плеера. С плеером кнопка остаётся у управления. «Скрыть везде» убирает её и из списков устройств."),true));
        Switch(DeviceOptions,ProviderLabel,_settings.HideProvider,v=>_settings.HideProvider=v,baseline:true);
        Switch(DeviceOptions,L("Hide provider in device lists","Скрывать поставщика в списках устройств"),
            _settings.HideListProvider,v=>_settings.HideListProvider=v);
        Switch(DeviceOptions,L("Hide provider in device menus","Скрывать поставщика в выпадающих меню"),
            _settings.HideMenuProvider,v=>{_settings.HideMenuProvider=v;RefreshJumpList();});
        Switch(WindowOptions,MiniLabel,_settings.HideMiniLabel,v=>_settings.HideMiniLabel=v);
        Segment(WindowOptions,AlignChoice());
        Segment(PlayerOptions,MiniWidthChoice());
        Switch(SharedPlayerOptions,L("Larger playback buttons when space allows","Крупнее кнопки плеера, если есть место"),
            _settings.LargeTransport,v=>_settings.LargeTransport=v);
        TimelineColor[] colors=[TimelineColor.Auto,TimelineColor.Neutral,TimelineColor.Scarlet,TimelineColor.Accent];
        Segment(SeekOptions,new Choice(L("Elapsed time and handle","Пройденная часть и бегунок"),
            L("Auto|Neutral|Scarlet|Theme","Авто|Нейтральный|Алый|Цвет темы").Split('|'),
            Array.IndexOf(colors,_settings.SeekColor),i=>_settings.SeekColor=colors[i]));
        SeekOptions.Children.Add(Caption(L("Auto uses scarlet from December 15 through January 15 in every theme. Otherwise it uses neutral.",
            "Авто выбирает алый с 15 декабря по 15 января включительно в любой теме. В остальное время цвет нейтральный."),true));
        Switch(SharedPlayerOptions,L("Allow rewind if native repeat is unavailable","Разрешить возврат к началу, если плеер не поддерживает повтор"),
            _settings.AllowSeekRepeat,v=>_settings.AllowSeekRepeat=v,baseline:true);
        Segment(PlayerOptions,HeightChoice(),true);
        PlayerOptions.Children.Add(Caption(L("Auto keeps height at a screen edge. Fixed hides playback. With controls keeps inactive buttons.",
            "Авто сохраняет высоту у края экрана. Постоянная скрывает плеер. «С кнопками» оставляет неактивное управление."),true));
        if(_settings.PlayerFrame.Locked) PlayerOptions.Children.Add(Caption(LockHint,true));
        BuildSurfacePickers();
    }

    private void BuildWindowView(SurfaceMode mode)
    {
        bool tray=mode==SurfaceMode.Tray;
        if(!tray)
        {
            var frame=_settings.Frame(mode==SurfaceMode.Mini);
            Switch(WindowView,LockLabel,frame.Locked,v=>frame.Locked=v);
            if(frame.Locked) WindowView.Children.Add(Caption(LockHint,true));
            Segment(WindowView,SizeChoice(frame));
            if(frame.Sizing==WindowSizing.Custom)
            {
                Segment(WindowView,Axis(frame,true),true);
                Segment(WindowView,Axis(frame,false),true);
            }
            Switch(WindowView,StretchTitle,frame.Stretch,v=>frame.Stretch=v,baseline:true);
            WindowView.Children.Add(Caption(L("Right-click a blank area of the window to fill the monitor width.",
                "Чтобы занять всю ширину монитора, нажмите ПКМ на свободном месте окна."),true));
            if(mode==Mode && IsLoaded)
            {
                var reset=new Button{Content=ResetTitle,IsEnabled=!frame.Locked,Margin=new Thickness(0,2,0,3),
                    Style=(Style)FindResource("PopupMenuBtnStyle")};
                reset.Click+=(_,_)=>{ if(mode==Mode) ResetSize(); };
                WindowView.Children.Add(reset);
            }
        }
        if(mode!=SurfaceMode.Mini)
        {
            Switch(WindowView,SelectorLabel,tray?_settings.TraySelectors:_settings.MixerSelectors,v=>{
                if(tray)_settings.TraySelectors=v;else _settings.MixerSelectors=v;
            },baseline:true);
            Segment(WindowView,TabsChoice(tray));
        }
        Segment(WindowView,PercentChoice(mode));
    }

    private void BuildTransparency(SurfaceMode mode)
    {
        var g=_settings.Glass(mode);
        var group=AeroOptions;
        Switch(group,GlassTitle,g.Enabled,v=>g.Enabled=v);
        Switch(group,ConstantTitle,g.Constant,v=>g.Constant=v);
        group.Children.Add(Caption(L("Keep the selected opacity even while the pointer is over the window.",
            "Сохранять выбранную прозрачность и при наведении мыши."),true));
        bool uniform=mode!=SurfaceMode.Tray && !AllowsTransparency && (!GlassEffect.CanBlur || g.Blur==0 || _settings.ReduceLoad ||
            mode==Mode && _glass is {NativeBlur:false});
        Range(group,uniform? L("Window opacity","Непрозрачность окна") : L("Background opacity","Непрозрачность фона"),
            25,100,g.Opacity,
            i=>{g.Opacity=i; ApplyGlass();},true,true,90);
        Range(group,L("Control opacity","Непрозрачность элементов"),55,100,g.Controls,
            i=>{g.Controls=i;ApplyGlass();},true,true,90);
        bool can=mode!=SurfaceMode.Tray && GlassEffect.CanBlur && !_settings.ReduceLoad;
        if(can && mode==Mode && g.Enabled && g.Blur>0 && _glass is {NativeBlur:false})
            group.Children.Add(Caption(L("Windows declined blur. Using window opacity.",
                "Windows отклонила запрос на размытие. Используется прозрачность окна."),true));
        if(mode!=SurfaceMode.Tray) Switch(group,L("System blur","Системное размытие"),g.Blur>0 && can,v=>g.Blur=v?30:0,can,can);
        group.Children.Add(Caption(mode!=SurfaceMode.Tray && AllowsTransparency?
            L("Background and controls use separate opacity settings. System blur is unavailable on this version of Windows.",
                "Прозрачность фона и элементов регулируется отдельно. В этой версии Windows системное размытие недоступно."):
            can?L("Windows controls blur strength. Without blur, the window opacity limits control opacity.",
            "Силу размытия выбирает Windows. Без него непрозрачность окна ограничивает непрозрачность элементов."):
            mode==SurfaceMode.Tray?L("Tray transparency works without blur.","Прозрачность трея работает без размытия."):
            L("Blur needs Windows 11 22H2 or later and standard power mode. Fallback fades the entire window.",
            "Размытие доступно с Windows 11 22H2 без снижения нагрузки. Иначе прозрачность применяется ко всему окну."),true));
        group.Children.Add(Caption(L("High contrast turns transparency off.",
            "В режиме высокой контрастности прозрачность отключена."),true));
        if(mode==SurfaceMode.Mini)
            group.Children.Add(Caption(L("The mini tab in the tray uses this opacity without blur.",
                "Мини-плеер в трее использует эту прозрачность без размытия."),true));
    }
}
