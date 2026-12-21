using System.Windows;
using System.Windows.Controls;

namespace AudioSwitch;

// The first two children are the output and microphone cards. The remaining
// children are mutually exclusive scrollable views. Always reserve the primary
// card before allocating the other edge, regardless of display order.
public sealed class PriorityBody : Panel
{
    internal FrameworkElement? AppRows, AppHeading;
    private double _appsHeight;

    private UIElement Primary => Children[0].Visibility == Visibility.Collapsed ? Children[1] : Children[0];
    private UIElement Secondary => Primary == Children[0] ? Children[1] : Children[0];

    protected override Size MeasureOverride(Size available)
    {
        if (Children.Count < 2) return default;
        var head = Primary;
        var tail = Secondary;
        var natural = new Size(available.Width, double.PositiveInfinity);
        head.Measure(natural);
        tail.Measure(natural);
        double h = head.DesiredSize.Height, other = tail.DesiredSize.Height;
        double remaining = Math.Max(0, available.Height - h);
        _appsHeight=0;
        if (other>0 && AppRows!=null && AppHeading!=null)
        {
            // Measure the entire app stack (not the ScrollViewer viewport).
            // Reserve its natural height before spending any space on the mic.
            AppRows.Measure(natural);
            AppHeading.Measure(natural);
            _appsHeight=AppRows.DesiredSize.Height+AppHeading.DesiredSize.Height;
        }
        double allocated = LayoutOrder.MicSpace(remaining,other,_appsHeight);
        if (allocated<other) tail.Measure(new Size(available.Width,allocated));
        double used = h + allocated;
        var space = new Size(available.Width, Math.Max(0, available.Height - used));
        double width = Math.Max(head.DesiredSize.Width, tail.DesiredSize.Width);
        double list = 0;
        for (int i = 2; i < Children.Count; i++)
        {
            var child = Children[i];
            child.Measure(space);
            list = Math.Max(list, child.DesiredSize.Height);
            width = Math.Max(width, child.DesiredSize.Width);
        }
        return new Size(Math.Min(available.Width,width),Math.Min(available.Height,used+list));
    }

    protected override Size ArrangeOverride(Size size)
    {
        if (Children.Count < 2) return size;
        double top = 0, bottom = size.Height;
        void Dock(UIElement child, double h)
        {
            if (Grid.GetRow(child) == 0)
            {
                child.Arrange(new Rect(0,top,size.Width,h));
                top += h;
            }
            else
            {
                bottom -= h;
                child.Arrange(new Rect(0,bottom,size.Width,h));
            }
        }
        Dock(Primary, Math.Min(size.Height, Primary.DesiredSize.Height));
        double other = Secondary.DesiredSize.Height;
        double mic = LayoutOrder.MicSpace(bottom-top,other,_appsHeight);
        if (mic>0) Dock(Secondary,mic);
        else Secondary.Arrange(new Rect(0,size.Height,size.Width,0));
        for (int i = 2; i < Children.Count; i++)
            Children[i].Arrange(new Rect(0,top,size.Width,Math.Max(0,bottom-top)));
        return size;
    }
}
