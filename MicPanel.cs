using System.Windows;
using System.Windows.Controls;

namespace AudioSwitch;

// Outer pair: label + card. Inner pair: device information + mute/slider.
// Both always measure at the natural height so growing back never requires
// recreating controls or flipping Visibility during a WPF layout pass.
public sealed class MicPanel : Panel
{
    public bool Inner { get; set; }
    public MicPanel() => ClipToBounds=true;
    private double _full;
    protected override Size MeasureOverride(Size space)
    {
        double width=0,total=Inner ? 14 : 9;
        foreach(UIElement child in Children)
        {
            child.Measure(new Size(space.Width,double.PositiveInfinity));
            width=Math.Max(width,child.DesiredSize.Width);
            total+=child.DesiredSize.Height;
        }
        _full=Children[1].DesiredSize.Height;
        if(!Inner && space.Height<total)
        {
            double heading=Children[0].DesiredSize.Height;
            bool show=space.Height>=_full+heading-10;
            Children[1].Measure(new Size(space.Width,Math.Max(0,space.Height-(show ? heading : 0))));
        }
        return new Size(Math.Min(space.Width,width),Math.Min(space.Height,total));
    }

    protected override Size ArrangeOverride(Size space)
    {
        double w=space.Width,h=space.Height;
        UIElement label=Children[0],control=Children[1];
        double title=label.DesiredSize.Height,full=_full;
        if (Inner)
        {
            bool details=h>=title+full;
            double pad=Math.Max(0,(h-full-(details ? title : 0))/2);
            label.Arrange(details ? new Rect(0,pad,w,title) : new Rect(0,h,w,0));
            control.Arrange(new Rect(0,pad+(details ? title : 0),w,Math.Min(full,h)));
        }
        else
        {
            bool heading=h>=full+title-10;
            double start=heading ? title : 0;
            double gap=Math.Clamp(h-full-start,0,9);
            double top=Grid.GetRow(this)==0 ? 0 : gap;
            label.Arrange(heading ? new Rect(0,top,w,title) : new Rect(0,h,w,0));
            control.Arrange(new Rect(0,top+start,w,Math.Max(0,h-gap-start)));
        }
        return space;
    }
}
