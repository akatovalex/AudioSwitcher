using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace AudioSwitch;

public partial class MainWindow
{
    internal void SetupMenus(Window owner)
    {
        owner.PreviewMouseRightButtonUp+=(_,e)=>{
            if(e.Handled || e.OriginalSource is not DependencyObject hit || Mouse.Captured!=null) return;
            var tray=owner as TrayFlyoutWindow;
            bool fromTray=tray!=null;
            bool mini=tray==null?_miniActive:tray.LastMode==TrayFlyoutMode.Mini;
            var mode=mini?SurfaceMode.Mini:fromTray?SurfaceMode.Tray:SurfaceMode.Main;
            var strip=tray?.TrayMedia??MediaButtons;
            var nav=tray?.NavHost??NavHost;
            var target=tray?.TrayMasterCard??MasterCard;
            var mic=tray?.TrayMicCard??MainMicCard;
            var chain=new List<DependencyObject>();
            for(DependencyObject? node=hit;node!=null && node!=owner;)
            {
                if(node is Popup or System.Windows.Controls.ContextMenu) return;
                chain.Add(node);
                node=node is Visual?VisualTreeHelper.GetParent(node):LogicalTreeHelper.GetParent(node);
            }
            if(chain.OfType<FrameworkElement>().Any(x=>x.DataContext is AudioDeviceInfo)) return;
            var row=chain.OfType<MixerPlayers>().FirstOrDefault();
            var specific=chain.OfType<MediaStrip>().FirstOrDefault();
            if(specific!=null)strip=specific;
            bool appRow=row!=null || chain.OfType<FrameworkElement>().Any(x=>x.DataContext is AppSessionVm);
            var appPlace=fromTray?PlayerPlace.TrayApps:PlayerPlace.Apps;
            var place=appRow?appPlace:strip.Place;
            var profile=_settings.Layout(place);
            bool In(DependencyObject v)=>chain.Contains(v);
            bool seek=In(strip.SeekSpace);
            bool volume=!seek && (chain.Any(x=>x is VolumeSlider)||In(mic)||(!In(strip)&&In(target))||
                chain.OfType<FrameworkElement>().Any(x=>x.DataContext is AppSessionVm));
            string? device=In(target)?(tray==null?_masterDeviceId:tray.OutputId):In(mic)?(tray==null?_micDeviceId:tray.InputId):null;
            double scale=tray==null?_uiScale:FlyoutScale(tray.LastMode);
            var menu=new ContextMenu{PlacementTarget=owner,Placement=PlacementMode.MousePoint,
                LayoutTransform=new ScaleTransform(scale,scale)};
            int page=3;
            MenuItem Add(ItemsControl parent,string text,Action? command=null,bool? active=null,bool enabled=true)
            {
                var item=new MenuItem{Header=text,IsChecked=active==true,IsEnabled=enabled};
                if(command!=null) item.Click+=(_,_)=>command();
                parent.Items.Add(item);
                return item;
            }
            void Toggle(string title,bool state,Action<bool> change)=>Add(menu,title,()=>ApplyChoice(()=>change(!state)),state);
            void Select(Choice c,bool nested=false)
            {
                ItemsControl parent=nested?Add(menu,c.Title,null,null,c.Enabled):menu;
                for(int i=0;i<c.Items.Length;i++)
                {
                    int value=i;
                    Add(parent,c.Items[i],()=>ApplyChoice(()=>c.Set(value)),c.Value==i,c.Enabled);
                }
            }
            void Preferences(int index)
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Input,()=>{
                    _settingsPopupClosedAt=DateTime.MinValue;
                    OpenSettings(tray?.TrayFooter??(FrameworkElement)TopBarBorder, index==6 ? place : null);
                    ((RadioButton)PageButtons.Children[index]).IsChecked=true;
                    if(index is 3 or 6)
                    {
                        // Skip shared controls when jumping straight to a view from its context menu.
                        var anchor=index==6 ? PlayerScope : WindowScope;
                        Dispatcher.BeginInvoke(DispatcherPriority.Loaded,()=>{
                            if(SettingsPopup.IsOpen && anchor.IsVisible)
                                SettingsScroll.ScrollToVerticalOffset(Math.Max(0,anchor.TranslatePoint(new Point(),Pages).Y-32));
                        });
                    }
                });
            }
            if(In(nav))
            {
                Select(TabsChoice(fromTray));
                Toggle(MiniLabel,_settings.HideMiniLabel,v=>_settings.HideMiniLabel=v);
                if(fromTray) Toggle(Loc.Instance.RememberTray,_settings.RememberTray,b=>_settings.RememberTray=b);
            }
            else if(visibilityTarget())
            {
                page=6;
                if(In(strip.Artwork))
                {
                    Toggle(L("Show artwork","Показывать обложку"),_settings.MediaArtwork,v=>_settings.MediaArtwork=v);
                    bool unlocked=mode==SurfaceMode.Tray || !_settings.Frame(mini).Locked;
                    var sizes=Add(menu,CoverTitle,null,null,unlocked);
                    foreach(int size in mini?new[]{44,52,60,66,72}:new[]{32,40,48,60,72})
                        Add(sizes,size.ToString(),()=>ApplyChoice(()=>SetCover(mode,size)),_settings.Cover(mode)==size);
                }
                else if(seek)
                {
                    Toggle(WideTitle,_settings.WideSeek(mode),v=>_settings.SetWideSeek(mode,v));
                    Toggle(Loc.Instance.MediaSeek,_settings.MediaSeek,v=>_settings.MediaSeek=v);
                    Toggle(L("Hide until hover","Скрывать до наведения"),_settings.HideSeekUntilHover,v=>_settings.HideSeekUntilHover=v);
                }
                else
                {
                    Toggle(Loc.Instance.ScrollMediaTitle,_settings.ScrollMediaTitle,v=>_settings.ScrollMediaTitle=v);
                    Toggle(Loc.Instance.TitleAboveControls,profile.Above,v=>profile.Above=v);
                    Toggle(InlineArtistLabel,profile.OneLine,v=>profile.OneLine=v);
                    if(mini) Select(HeightChoice(),true);

                }
            }
            else if(volume)
            {
                page=3;
                Select(PercentChoice(mode));
                if(mini)
                {
                    Toggle(Loc.Instance.MiniShowDeviceName,_settings.MiniShowDeviceName,v=>_settings.MiniShowDeviceName=v);
                    if(_settings.SignalMeters)Toggle(Loc.Instance.MiniSignalMeter,_settings.MiniSignalMeter,v=>_settings.MiniSignalMeter=v);
                }
                else Toggle(Loc.Instance.SignalMeters,_settings.SignalMeters,v=>_settings.SignalMeters=v);
            }
            else
            {
                Toggle(LockLabel,Locked,b=>Frame.Locked=b);
                if(!fromTray)
                    Add(menu,IsWide?L("Restore width","Вернуть прежнюю ширину"):L("Fill monitor width","На всю ширину монитора"),ToggleWide,null,!Locked);
                Toggle(StretchTitle,Frame.Stretch,v=>Frame.Stretch=v);
                Toggle(L("Always on top","Поверх остальных окон"),_settings.AlwaysOnTop,v=>_settings.AlwaysOnTop=v);
                Add(menu,ResetTitle,ResetSize,null,!Locked&&IsVisible);
                Select(SizeChoice(Frame),true);
                if(mini)Select(MiniWidthChoice(),true);
                Select(AlignChoice(),true);
                if(mini) Select(HeightChoice(),true);
                Toggle(GlassTitle,_settings.Glass(mode).Enabled,b=>_settings.Glass(mode).Enabled=b);
                Toggle(ConstantTitle,_settings.Glass(mode).Constant,b=>_settings.Glass(mode).Constant=b);
                Add(menu,Loc.Instance.AeroOptions,()=>Preferences(4));
                var hidden=Add(menu,L("Hidden elements","Скрытые элементы"));
                void Recover(bool off,string name,Action restore)
                { if(off) Add(hidden,name,()=>ApplyChoice(restore)); }
                Recover(!_settings.MediaCommands,L("Media controls","Управление медиа"),()=>_settings.MediaCommands=true);
                Recover(!_settings.MediaArtwork,L("Artwork","Обложка"),()=>_settings.MediaArtwork=true);
                Recover(!_settings.MediaSeek,Loc.Instance.MediaSeek,()=>_settings.MediaSeek=true);
                Recover(_settings.HideMiniLabel,Loc.Instance.MiniTab,()=>_settings.HideMiniLabel=false);
                Recover(!_settings.MiniShowDeviceName,Loc.Instance.MiniShowDeviceName,()=>_settings.MiniShowDeviceName=true);
                Recover(!_settings.MiniSignalMeter,Loc.Instance.MiniSignalMeter,()=>_settings.MiniSignalMeter=true);
                Recover(!_settings.SignalMeters,Loc.Instance.SignalMeters,()=>_settings.SignalMeters=true);
                Recover(_settings.Percent(mode)==PercentMode.Off,PercentChoice(mode).Title,()=>PercentChoice(mode).Set(0));
                Recover((fromTray?_settings.TrayTabs:_settings.MainTabs) is TabView.Icons or TabView.Text,
                    TabsChoice(fromTray).Title,()=>TabsChoice(fromTray).Set(0));
                hidden.IsEnabled=hidden.Items.Count>0;
                Add(menu,Loc.Instance.GeneralTab,()=>Preferences(0));
            }
            bool mixer=fromTray?tray!.LastMode==TrayFlyoutMode.Mixer:!_miniActive && TabMixer.IsChecked==true;
            if(!In(nav) && (mini || mixer || (fromTray?tray!.LastMode==TrayFlyoutMode.Audio:TabOutput.IsChecked==true)))
            {
                if(!appRow)Toggle(HidePlayerLabel,profile.Hidden,v=>profile.Hidden=v);
                if(mixer)
                {
                    var perApp=_settings.Layout(appPlace);
                    Toggle(HideRowPlayersLabel,perApp.Hidden,v=>perApp.Hidden=v);
                    if(appRow)page=6;
                }
                if(In(target) || In(mic))Toggle(ProviderLabel,_settings.HideProvider,v=>_settings.HideProvider=v);
            }
            if((fromTray || _settings.DeviceMenu) && AudioManager.IsValidEndpointId(device))
            {
                var original=DeviceSettingsMenu.Create(owner,device!,scale);
                var item=original.Items[0];
                original.Items.RemoveAt(0);
                if(item is MenuItem command)
                {
                    command.ClearValue(StyleProperty);
                    command.SetResourceReference(ForegroundProperty,SystemColors.MenuTextBrushKey);
                }
                menu.Items.Add(item);
            }
            menu.Items.Add(new Separator());
            Add(menu,Loc.Instance.SettingsTooltip+" · "+((RadioButton)PageButtons.Children[page]).ToolTip,()=>Preferences(page));
            e.Handled=true;
            tray?.MenuStatus(true);
            HoldMenu(owner,menu);
            menu.Closed+=(_,_)=>tray?.MenuStatus(false);
            menu.IsOpen=true;
            bool visibilityTarget()=>In(strip) || In(MiniBack);
        };
    }
}

public partial class TrayFlyoutWindow
{
    internal string? OutputId=>_masterDeviceId;
    internal string? InputId=>_micDeviceId;
    internal void MenuStatus(bool value)=>_isContextMenuOpen=value;
}
