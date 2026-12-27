using System.Windows;
using System.Windows.Media;

namespace AudioSwitch;

// Static vector decoration. Only a resize or a theme change requires a redraw.
public sealed class HolidayTrim : FrameworkElement
{
    public static readonly DependencyProperty TreesProperty = DependencyProperty.Register(nameof(Trees), typeof(bool), typeof(HolidayTrim), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LightsEnabledProperty = DependencyProperty.Register(nameof(LightsEnabled), typeof(bool), typeof(HolidayTrim), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
    public bool Trees { get => (bool)GetValue(TreesProperty); set => SetValue(TreesProperty, value); }
    public bool LightsEnabled { get => (bool)GetValue(LightsEnabledProperty); set => SetValue(LightsEnabledProperty, value); }
    private static SolidColorBrush Paint(string rgb)
    {
        var brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString(rgb));
        brush.Freeze();
        return brush;
    }
    private static readonly Brush[] Lights=[Paint("#FFD57B"),Paint("#FF7082"),Paint("#76E7C3"),Paint("#A6D6FF")];
    private static readonly Brush Snow=Paint("#E6FFF6"), Fir=Paint("#49B995"),Shade=Paint("#277C67");
    private static readonly Pen Wire=new(Paint("#518878"),.85);
    private static readonly Geometry Pine=Geometry.Parse("M0,0 L-3,5 -1.4,5 -4,9 -2,9 -5,14 5,14 2,9 4,9 1.4,5 3,5Z");
    private static readonly Geometry Shadow=Geometry.Parse("M0,0 L0,14 5,14 2,9 4,9 1.4,5 3,5Z");
    private static readonly Geometry Star=Geometry.Parse("M0,-2 L.6,-.5 2,0 .6,.5 0,2 -.6,.5 -2,0 -.6,-.5Z");
    protected override void OnRender(DrawingContext dc)
    {
        if(ActualWidth<60 || ActualHeight<32 || SystemParameters.HighContrast)return;
        var width=ActualWidth-28;
        int segments=Math.Max(2,(int)Math.Round(width/72));
        double span=width/segments;
        for(int i=0;LightsEnabled && i<segments;i++)
        {
            double x=14+i*span;
            var cable=new StreamGeometry();
            using(var ctx=cable.Open())
            {
                ctx.BeginFigure(new Point(x,.6),false,false);
                ctx.QuadraticBezierTo(new Point(x+span/2,7.5),new Point(x+span,.6),true,false);
            }
            dc.DrawGeometry(null,Wire,cable);
            for(int j=0;j<4;j++)
            {
                var t=(j+.5)/4;
                double px=x+t*span,py=.6+13.8*t*(1-t);
                var light=Lights[(i+j)%Lights.Length];
                dc.DrawLine(Wire,new Point(px,py),new Point(px,py+1.7));
                var pt=new Point(px,py+2.3);
                dc.PushOpacity(.16);
                dc.DrawEllipse(light,null,pt,3.7,3.7);
                dc.Pop();
                dc.DrawEllipse(light,null,pt,1.5,1.9);
                dc.DrawEllipse(Snow,null,new Point(px-.35,py+1.85),.48,.58);
            }
        }
        void Tree(double x,double y)
        {
            dc.PushTransform(new TranslateTransform(x,y));
            dc.DrawGeometry(Fir,null,Pine);
            dc.DrawGeometry(Shade,null,Shadow);
            dc.DrawGeometry(Lights[0],null,Star);
            dc.DrawEllipse(Snow,null,new Point(-1,4.5),.8,.8);
            dc.DrawEllipse(Lights[1],null,new Point(1,7.9),.95,.95);
            dc.DrawEllipse(Lights[0],null,new Point(-2,11.8),.95,.95);
            dc.Pop();
        }
        if (Trees)
        {
            Tree(5.5,ActualHeight-22);
            Tree(ActualWidth-5.5,ActualHeight-22);
        }
    }
}
