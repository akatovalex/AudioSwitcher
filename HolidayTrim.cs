using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AudioSwitch;

// Cables, edge snow and trees stay static. All bulbs share a small palette of animated brushes.
public sealed class HolidayTrim : HolidayMotion
{
    public static readonly DependencyProperty SnowEnabledProperty = DependencyProperty.Register(nameof(SnowEnabled), typeof(bool), typeof(HolidayTrim), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LightsEnabledProperty = DependencyProperty.Register(nameof(LightsEnabled), typeof(bool), typeof(HolidayTrim), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
    public bool SnowEnabled { get => (bool)GetValue(SnowEnabledProperty); set => SetValue(SnowEnabledProperty, value); }
    public bool LightsEnabled { get => (bool)GetValue(LightsEnabledProperty); set => SetValue(LightsEnabledProperty, value); }
    public static readonly DependencyProperty ExtraLightsProperty=DependencyProperty.Register(nameof(ExtraLights),typeof(bool),
        typeof(HolidayTrim),new FrameworkPropertyMetadata(false,FrameworkPropertyMetadataOptions.AffectsRender));
    public bool ExtraLights { get=>(bool)GetValue(ExtraLightsProperty); set=>SetValue(ExtraLightsProperty,value); }
    public static readonly DependencyProperty BrightProperty=DependencyProperty.Register(nameof(Bright),typeof(bool),
        typeof(HolidayTrim),new FrameworkPropertyMetadata(true,FrameworkPropertyMetadataOptions.AffectsRender,
            (obj,_)=>{ if(obj is HolidayTrim { Running:true } trim)trim.SetRunning(true); }));
    public bool Bright {get=>(bool)GetValue(BrightProperty);set=>SetValue(BrightProperty,value);}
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
    private SolidColorBrush[]? _bulbs;
    internal int AnimatedBrushCount => _bulbs?.Length ?? 0;

    protected override void SetRunning(bool run)
    {
        if (_bulbs != null)
        {
            foreach (var bulb in _bulbs) bulb.BeginAnimation(Brush.OpacityProperty, null);
            _bulbs = null;
        }
        if (!run) return;

        _bulbs = new SolidColorBrush[HolidayMotionPolicy.Phases];
        for (int phase = 0; phase < _bulbs.Length; phase++)
        {
            var brush = (SolidColorBrush)Lights[phase % Lights.Length].Clone();
            var animation = new DoubleAnimationUsingKeyFrames
            {
                Duration = TimeSpan.FromSeconds(HolidayMotionPolicy.CycleSeconds)
            };
            for (int i = 0; i <= HolidayMotionPolicy.Samples; i++)
                animation.KeyFrames.Add(new LinearDoubleKeyFrame(HolidayMotionPolicy.Brightness(phase,i,Bright),
                    KeyTime.FromPercent((double)i / HolidayMotionPolicy.Samples)));
            Loop(brush, Brush.OpacityProperty, animation);
            _bulbs[phase] = brush;
        }
    }

    private void DrawBulb(DrawingContext dc,Brush light,Point center,bool bottom)
    {
        double glow=bottom ? (Running?.35:.22) : (Running?.32:.16);
        double radius=bottom?3:3.7;
        dc.PushOpacity(Bright ? glow+.16 : glow);
        dc.DrawEllipse(light,null,center,radius+(Bright?.65:0),radius+(Bright?.65:0));
        dc.Pop();
        double x=bottom?1.55:1.5,y=bottom?1.55:1.9;
        dc.DrawEllipse(light,null,center,x+(Bright?.38:0),y+(Bright?.32:0));
        if(Bright || !Running && !bottom)
        {
            var spot=new Point(center.X-.35,center.Y-.45);
            dc.DrawEllipse(Snow,null,spot,Bright?.66:.48,Bright?.76:.58);
        }
    }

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
                var light=_bulbs is { } lamps ? lamps[(4*i+j)%lamps.Length] : Lights[(i+j)%Lights.Length];
                dc.DrawLine(Wire,new Point(px,py),new Point(px,py+1.7));
                var pt=new Point(px,py+2.3);
                DrawBulb(dc,light,pt,false);
            }
        }
        if(ExtraLights)
        {
            // Curve a second strand along the lower margin, clear of the controls.
            int count=Math.Max(2,(int)(width/48));
            double step=width/count;
            for(int k=0;k<count;k++)
            {
                double x=14+k*step,y=ActualHeight-6.5;
                var curve=new StreamGeometry();
                using(var path=curve.Open())
                {
                    path.BeginFigure(new Point(x,y),false,false);
                    path.QuadraticBezierTo(new Point(x+step*.5,y+7),new Point(x+step,y),true,false);
                }
                dc.DrawGeometry(null,Wire,curve);
                for(int n=0;n<4;n++)
                {
                    double t=(n+.5)/4;
                    var pt=new Point(x+t*step,y+14*t*(1-t));
                    var color=_bulbs is { } lamps ? lamps[(4*k+n+3)%lamps.Length] : Lights[(k*3+n+1)%4];
                    DrawBulb(dc,color,pt,true);
                }
            }
        }
        if(SnowEnabled)
        {
            var ice=ThemeManager.GetBrush("TextPrimaryBrush");
            var line=new Pen(ice,.85);
            dc.PushOpacity(.55);
            for(int side=0;side<2;side++)
            {
                for(int k=0;k<Math.Min(100,ActualHeight/19);k++)
                {
                    double y=15+side*7+k*19;
                    if(y>ActualHeight-10)break;
                    double inset=3.7+(k%3)*.65;
                    double x=side==0?inset:ActualWidth-inset;
                    if((k+side)%3==0)
                    {
                        dc.DrawLine(line,new Point(x,y-3),new Point(x,y+3));
                        dc.DrawLine(line,new Point(x-2.6,y-1.5),new Point(x+2.6,y+1.5));
                        dc.DrawLine(line,new Point(x+2.6,y-1.5),new Point(x-2.6,y+1.5));
                    }
                    else dc.DrawEllipse(ice,null,new Point(x,y),.95,.95);
                }
            }
            dc.Pop();
        }
    }

    internal static void DrawPine(DrawingContext dc,double x,double y,double scale)
    {
        dc.PushTransform(new TranslateTransform(x,y));
        dc.PushTransform(new ScaleTransform(scale,scale));
        dc.DrawRectangle(Lights[0],null,new Rect(-1,13,2,3));
        dc.DrawGeometry(Fir,null,Pine);
        dc.DrawGeometry(Shade,null,Shadow);
        dc.DrawGeometry(Lights[0],null,Star);
        dc.DrawEllipse(Snow,null,new Point(-1,4.5),.8,.8);
        dc.DrawEllipse(Lights[1],null,new Point(1,7.9),.95,.95);
        dc.DrawEllipse(Lights[0],null,new Point(-2,11.8),.95,.95);
        dc.Pop();
        dc.Pop();
    }
}

public sealed class HolidayPines : FrameworkElement
{
    protected override void OnRender(DrawingContext dc)
    {
        if(SystemParameters.HighContrast)return;
        HolidayTrim.DrawPine(dc,15.9,8.8,.72);
        HolidayTrim.DrawPine(dc,6.4,3,1.1);
    }
}
