using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Diagnostics;

namespace AudioSwitch;

// Only interpolating, visible application meters subscribe to this single
// frame callback. No per-sample animation clocks or extra audio reads.
public sealed class SignalBar : Border
{
    public static readonly DependencyProperty LevelProperty=DependencyProperty.Register(nameof(Level),typeof(double),
        typeof(SignalBar), new PropertyMetadata(0d,(d,e)=>((SignalBar)d).Target((double)e.NewValue)));
    public double Level { get=>(double)GetValue(LevelProperty); set=>SetValue(LevelProperty,value); }
    private static readonly List<SignalBar> Active=new();
    private readonly ScaleTransform _scale=new(0,1);
    private double _from,_to;
    private long _started;
    private bool _active;
    private ScrollViewer? _scroll;
    private bool _inView=true;
    public SignalBar()
    {
        RenderTransform=_scale;
        IsVisibleChanged+=(_,_)=>{
            if (IsVisible) CheckView();
            else Target(Level);
        };
        DataContextChanged+=(_,_)=>CheckView();
        Loaded+=(_,_)=>{
            DependencyObject? p=this;
            while(p!=null && p is not ScrollViewer) p=VisualTreeHelper.GetParent(p);
            _scroll=p as ScrollViewer;
            if (_scroll!=null) _scroll.ScrollChanged+=Scrolled;
            CheckView();
        };
        Unloaded+=(_,_)=>{
            if (_scroll!=null) _scroll.ScrollChanged-=Scrolled;
            _scroll=null;
            Stop();
        };
    }
    private void Scrolled(object sender,ScrollChangedEventArgs e)=>CheckView();
    private void CheckView()
    {
        if (_scroll==null || !_scroll.IsAncestorOf(this)) return;
        var y=TranslatePoint(new Point(),_scroll).Y;
        _inView=y+ActualHeight>=0 && y<_scroll.ActualHeight;
        if (DataContext is AppSessionVm row) row.OnScreen=_inView;
        Target(Level);
    }
    private void Target(double value)
    {
        if (!IsVisible || !_inView || DataContext is AppSessionVm { SimpleMeter:true } ||
            Math.Abs(value-_scale.ScaleX)<.002)
        {
            Stop();
            _scale.ScaleX=value;
            return;
        }
        _from=_scale.ScaleX;
        _to=value;
        _started=Stopwatch.GetTimestamp();
        if (_active) return;
        _active=true;
        if (Active.Count==0) CompositionTarget.Rendering+=Draw;
        Active.Add(this);
    }
    private void Stop()
    {
        if (!_active) return;
        _active=false;
        Active.Remove(this);
        if (Active.Count==0) CompositionTarget.Rendering-=Draw;
    }
    private static void Draw(object? sender,EventArgs args)
    {
        long now=Stopwatch.GetTimestamp();
        for(int i=Active.Count-1;i>=0;i--)
        {
            var b=Active[i];
            double elapsed=Stopwatch.GetElapsedTime(b._started,now).TotalMilliseconds;
            b._scale.ScaleX=SignalMath.Blend(b._from,b._to,elapsed);
            if (elapsed>=SignalMath.BlendMs) b.Stop();
        }
    }
}
