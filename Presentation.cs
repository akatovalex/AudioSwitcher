using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Automation;

namespace AudioSwitch;

// Only paint changes. Keeping a transparent brush preserves drag and menu hit targets.
public static class CardAppearance
{
    public static readonly DependencyProperty FlatDevicesProperty=DependencyProperty.RegisterAttached(
        "FlatDevices",typeof(bool),typeof(CardAppearance),
        new FrameworkPropertyMetadata(true,FrameworkPropertyMetadataOptions.Inherits));
    public static readonly DependencyProperty FlatAppsProperty=DependencyProperty.RegisterAttached(
        "FlatApps",typeof(bool),typeof(CardAppearance),
        new FrameworkPropertyMetadata(false,FrameworkPropertyMetadataOptions.Inherits));
    public static bool GetFlatDevices(DependencyObject o)=>(bool)o.GetValue(FlatDevicesProperty);
    public static void SetFlatDevices(DependencyObject o,bool value)=>o.SetValue(FlatDevicesProperty,value);
    public static bool GetFlatApps(DependencyObject o)=>(bool)o.GetValue(FlatAppsProperty);
    public static void SetFlatApps(DependencyObject o,bool value)=>o.SetValue(FlatAppsProperty,value);

    internal static void Apply(Window window,AppSettings settings)
    {
        SetFlatDevices(window,settings.HideDeviceCards || (window is MainWindow && settings.MiniPlayer));
        SetFlatApps(window,settings.HideAppCards);
    }

    // The optional activity outline is transient. Clear its override when sound falls silent
    // so the current style follows both the theme and live background preferences.
    internal static void Highlight(Border card,bool active,string brushKey)
    {
        bool highlighted=card.ReadLocalValue(Border.BorderBrushProperty)!=DependencyProperty.UnsetValue;
        if(active==highlighted)return;
        if(active)card.SetResourceReference(Border.BorderBrushProperty,brushKey);
        else card.ClearValue(Border.BorderBrushProperty);
    }
}

public static class Percentage
{
    public static readonly DependencyProperty AboveProperty=DependencyProperty.RegisterAttached("Above",typeof(Visibility),
        typeof(Percentage),new FrameworkPropertyMetadata(Visibility.Visible,FrameworkPropertyMetadataOptions.Inherits));
    public static readonly DependencyProperty RightProperty=DependencyProperty.RegisterAttached("Right",typeof(Visibility),
        typeof(Percentage),new FrameworkPropertyMetadata(Visibility.Collapsed,FrameworkPropertyMetadataOptions.Inherits));
    public static Visibility GetAbove(DependencyObject node)=>(Visibility)node.GetValue(AboveProperty);
    public static Visibility GetRight(DependencyObject node)=>(Visibility)node.GetValue(RightProperty);
    public static void SetAbove(DependencyObject node,Visibility v)=>node.SetValue(AboveProperty,v);
    public static void SetRight(DependencyObject node,Visibility v)=>node.SetValue(RightProperty,v);
    internal static void Apply(Window window,PercentMode mode)
    {
        SetAbove(window,mode==PercentMode.Above?Visibility.Visible:Visibility.Collapsed);
        SetRight(window,mode==PercentMode.Right?Visibility.Visible:Visibility.Collapsed);
    }
}

internal sealed class TabLayout
{
    private readonly Viewbox _view;
    private readonly ButtonBase[] _buttons;
    private bool _compact;
    private TabView _mode;
    private double _need;
    internal TabLayout(Viewbox view,params ButtonBase[] buttons)
    {
        _view=view;
        _buttons=buttons;
        ((Grid)view.Parent).SizeChanged+=(_,_)=>Refresh();
        view.Loaded+=(_,_)=>Refresh();
    }
    private bool _hideMini;
    internal void Set(TabView mode,bool hideMini=false)
    {
        _mode=mode;
        _hideMini=hideMini;
        _need=0;
        Refresh();
    }
    private void Refresh()
    {
        if (_need==0)
        {
            _need=8;
            foreach(var button in _buttons)
            {
                if(button.Content is not StackPanel row) continue;
                var label=row.Children.OfType<TextBlock>().First();
                var textWidth=new FormattedText(label.Text,System.Globalization.CultureInfo.CurrentUICulture,
                    FlowDirection.LeftToRight,new Typeface(label.FontFamily,label.FontStyle,label.FontWeight,label.FontStretch),
                    label.FontSize,Brushes.Black,VisualTreeHelper.GetDpi(label).PixelsPerDip).Width;
                _need+=(_hideMini && button==_buttons[^1]?0:textWidth)+36;
            }
        }
        double width=LayoutInformation.GetLayoutSlot(_view).Width;
        _compact=ViewPolicy.CompactTabs(_mode,width,_need,_compact);
        foreach(var button in _buttons)
        {
            if(button.Content is not StackPanel row) continue;
            foreach (FrameworkElement item in row.Children)
            {
                bool label=item is TextBlock;
                bool iconOnly=_hideMini && button==_buttons[^1];
                item.Visibility=(label?(_compact || iconOnly):(_mode==TabView.Text && !iconOnly))?Visibility.Collapsed:Visibility.Visible;
                if(label) item.Margin=new Thickness(_mode==TabView.Text?0:3,0,0,0);
            }
        }
    }
}

// A fixed-size content island inside a freely sized window. The priority panel
// continues to receive a finite height, including in a narrow snap group.
public sealed class ContentFrame : Decorator
{
    internal double Natural { get; private set; }=double.PositiveInfinity;
    internal ContentDock Dock { get; private set; }
    internal void Place(double height,ContentDock position)
    {
        if(height==Natural && position==Dock) return;
        Natural=height;
        Dock=position;
        InvalidateMeasure();
    }
    protected override Size MeasureOverride(Size constraint)
    {
        return base.MeasureOverride(new Size(constraint.Width,Math.Min(Natural,constraint.Height)));
    }
    protected override Size ArrangeOverride(Size size)
    {
        double h=Math.Min(size.Height,Natural);
        var y=Dock==ContentDock.Bottom?size.Height-h:Dock==ContentDock.Center?(size.Height-h)/2:0;
        Child?.Arrange(new Rect(0,y,size.Width,h));
        return size;
    }
}

public sealed partial class Loc
{
    public string AutoLanguage=>_isEn?"Auto":"Авто";
    public string MiniTab=>_isEn?"Mini":"Мини";
    public string WindowOptions=>_isEn?"Windows and tabs":"Окна и вкладки";
    public string AeroOptions=>_isEn?"Transparency and blur":"Прозрачность и размытие";
}
