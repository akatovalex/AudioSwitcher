using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;

namespace AudioSwitch;

public sealed partial class Loc
{
    public string ChooseOutput=>IsEnglish?"Select playback device":"Выбрать устройство вывода";
    public string ChooseMic=>IsEnglish?"Select microphone":"Выбрать микрофон";
    public string Holiday=>IsEnglish?"New Year":"Новый год";
}
public static class DeviceCaption
{
    public static readonly DependencyProperty ProviderProperty=DependencyProperty.RegisterAttached(
        "Provider",typeof(Visibility),typeof(DeviceCaption),new FrameworkPropertyMetadata(Visibility.Visible,FrameworkPropertyMetadataOptions.Inherits));
    public static Visibility GetProvider(DependencyObject o)=>(Visibility)o.GetValue(ProviderProperty);
    public static void SetProvider(DependencyObject o,Visibility v)=>o.SetValue(ProviderProperty,v);
    internal static void Show(TextBlock block,MasterVolumeInfo info,bool hide)
    {
        string provider=hide?"":info.Provider;
        string full=provider.Length==0?info.DeviceTitle:info.DeviceTitle+" · "+provider;
        if(block.Text==full && Equals(block.ToolTip,full))return;
        block.Inlines.Clear();
        block.Inlines.Add(new Run(info.DeviceTitle));
        if(provider.Length!=0)
        {
            var text=new Run(" · "+provider){FontWeight=FontWeights.Normal};
            text.SetResourceReference(TextElement.ForegroundProperty,"TextMutedBrush");
            block.Inlines.Add(text);
        }
        block.ToolTip=full;
    }
}

public partial class MainWindow
{
    private void UpdateMixerSelectors()
    {
        bool show=_settings.MixerSelectors && !_miniActive && TabMixer.IsChecked==true;
        OutputPicker.Visibility=MicPicker.Visibility=show?Visibility.Visible:Visibility.Collapsed;
        DeviceCaption.SetProvider(this,_settings.HideListProvider?Visibility.Collapsed:Visibility.Visible);
    }

    // Keep the very same mic control (and its bindings) on both tabs. The mixer
    // scrolls it with the application list. The input tab gives it priority.
    private void PlaceMicrophone(bool reverse)
    {
        bool mixer=TabMixer.IsChecked==true;
        var target=mixer?(Panel)AppStack:InputDock;
        bool first=mixer && reverse;
        if(MainMicSection.Parent!=target || target.Children.IndexOf(MainMicSection)!=(first?0:target.Children.Count-1))
        {
            if(MainMicSection.Parent is Panel old)old.Children.Remove(MainMicSection);
            target.Children.Insert(first?0:target.Children.Count,MainMicSection);
        }
        InputDock.Visibility=mixer?Visibility.Collapsed:Visibility.Visible;
        Grid.SetRow(InputDock,Grid.GetRow(MainMicSection));
        UpdateMixerSelectors();
    }
    private void MixerScrollChanged(object sender,ScrollChangedEventArgs e)
    {
        if(e.OriginalSource!=AppScroll || !_settings.ReverseOrder || TabMixer.IsChecked!=true)return;
        if(e.ViewportHeightChange==0 && e.ExtentHeightChange==0)return;
        double previousEnd=e.ExtentHeight-e.ExtentHeightChange-(e.ViewportHeight-e.ViewportHeightChange);
        if(e.VerticalOffset-e.VerticalChange>=previousEnd-1)AppScroll.ScrollToEnd();
    }
    internal void OpenPicker(Window owner,Button button,bool input,double scale)
    {
        if(_audioManager==null)return;
        var menu=new ContextMenu{PlacementTarget=button,Placement=PlacementMode.Bottom,
            Style=(Style)FindResource("DarkContextMenuStyle"),LayoutTransform=new ScaleTransform(scale,scale),MaxHeight=320};
        FillDevices(menu,input);
        if(menu.Items.Count==0)menu.Items.Add(new MenuItem{Header=Loc.Instance.NoActiveDevicesText,IsEnabled=false});
        var tray=owner as TrayFlyoutWindow;
        tray?.MenuStatus(true);
        HoldMenu(owner,menu);
        menu.Closed+=(_,_)=>{tray?.MenuStatus(false);menu.Items.Clear();menu.PlacementTarget=null;};
        menu.IsOpen=true;
    }
}

public partial class TrayFlyoutWindow
{
    private void UpdateSelectors()
    {
        var settings=_controller.Settings;
        var visible=_mode==TrayFlyoutMode.Mixer && settings.TraySelectors;
        TrayMicPicker.Visibility=TrayOutputPicker.Visibility=visible?Visibility.Visible:Visibility.Collapsed;
        DeviceCaption.SetProvider(this,settings.HideListProvider?Visibility.Collapsed:Visibility.Visible);
    }
    private void TrayPicker_Click(object sender,RoutedEventArgs e)
    {
        if(sender is Button button)_controller.OpenPicker(this,button,button==TrayMicPicker,_uiScale);
    }
}
