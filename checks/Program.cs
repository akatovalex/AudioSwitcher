using AudioSwitch;
using System.Text.Json;
using System.Xml.Linq;

int total = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new InvalidOperationException(name);
    total++;
}
var settings = JsonSerializer.Deserialize<AppSettings>("""{"Language":"EN","HiddenApps":["music"]}""")!;
Check(settings.ReverseOrder && !settings.DeviceMenu && settings.HiddenApps.Single()=="music", "Legacy settings");
settings.ReverseOrder = false;
settings.DeviceMenu = true;
var saved = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(settings))!;
Check(!saved.ReverseOrder && saved.DeviceMenu, "Persist both settings");
Check(LayoutOrder.For(false,false) == new LayoutOrder(0,0,2), "Standard mixer/output");
Check(LayoutOrder.For(true,false) == new LayoutOrder(1,2,0), "Reversed mixer/output");
Check(LayoutOrder.For(false,true).Microphone == 0, "Input top");
Check(LayoutOrder.For(true,true).Microphone == 2, "Input bottom");
AudioDeviceInfo D(string id, DeviceStatus state, bool favorite) => new()
    { Id=id, Title=id, Subtitle="", Status=state, IsFavorite=favorite };
var groups = DeviceGroups.WithDisabled([D("speaker",DeviceStatus.Active,false)],
    [D("a",DeviceStatus.Disabled,false), D("b",DeviceStatus.NotPresent,true), D("z",DeviceStatus.Unplugged,true)]);
Check(groups.Active.Count == 1 && groups.Disabled.Count == 3, "Device counts");
Check(groups.Disabled.Select(d=>d.Id).SequenceEqual(["b","z","a"]), "Offline favorites first");
Check(!groups.Disabled[0].CanEnable && groups.Disabled.Last().CanEnable, "Do not enable disconnected device");
Check(LayoutOrder.Position(-1,213,13)==0 && LayoutOrder.Position(220,213,13)==1, "Drag beyond ends");
Check(LayoutOrder.Position(106.5,213,13)==.5, "Center");
Check(LayoutOrder.Position(0,0,13)==0, "Empty track");
Check(LayoutOrder.Position(107,213,13) > .50 && LayoutOrder.Position(107,213,13) < .51, "Fractional positions");
Check(Enumerable.Range(0,640).Select(i=>LayoutOrder.Position(i,640,13)).Distinct().Count()>600, "High DPI positions");

var main = XDocument.Load("MainWindow.xaml");
var tray = XDocument.Load("TrayFlyoutWindow.xaml");
XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
XElement Find(XDocument doc,string key) => doc.Descendants().Single(e=>(string?)e.Attribute(x+"Name")==key);
bool Before(string a,string b) => XNode.DocumentOrderComparer.Compare(Find(tray,a),Find(tray,b))<0;
Check(Before("TrayDisabledExpander","TrayActiveDevicesList"),"Disabled above active");
Check(Before("TrayMicSection","TrayHiddenAppsExpander") && Before("TrayHiddenAppsExpander","TrayAppsList")
    && Before("TrayAppsList","TrayMasterCard"),"Tray mixer order");
Check(Before("NavMixer","NavAudio") && Before("NavAudio","NavMicrophones"),"Tray tab order");
var themes = main.Descendants().Where(e=>e.Attribute("GroupName")?.Value=="ThemeMode").ToArray();
Check(themes.Length==5 && themes.All(e=>e.Attribute("MouseEnter")==null && e.Attribute("MouseLeave")==null &&
    e.Attribute("Checked")?.Value=="Theme_Checked"), "Apply themes only on selection");
Check(settings.IconStyle=="Ring" && IconPixels.Parse(null)==IconKind.Ring && IconPixels.Parse("42")==IconKind.Ring,"Icon fallback");
var options=Find(main,"IconChoices").Elements().Select(e=>e.Attribute("Tag")!.Value).ToList();
Check(options.SequenceEqual(Enum.GetNames<IconKind>()), "All app/tray icon options");
foreach(var key in options)
{
    settings.IconStyle = key;
    var value=JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(settings))!;
    var kind=IconPixels.Parse(value.IconStyle);
    Check(kind.ToString()==key, $"Style round trip {key}");
    if (kind==IconKind.Classic) continue;
    foreach(int size in new[]{16,20,24,32,48})
    {
        byte[] Draw(int pct, bool off=false, bool mic=false, int accent=0x10b981) =>
            IconPixels.Render(kind,size,pct,off,accent,0xffffff,mic,0x38bdf8);
        var silent=Draw(0);
        var normal=Draw(60);
        Check(silent.SequenceEqual(Draw(70,true)) && silent.SequenceEqual(IconPixels.Render(IconKind.Speaker,
            size,0,true,0x10b981,0xffffff,false,0x38bdf8)), "Full mute glyph");
        Check(!normal.SequenceEqual(Draw(20)) && !normal.SequenceEqual(Draw(100)), "Level changes");
        Check(!normal.SequenceEqual(Draw(60,mic:true)) && !silent.SequenceEqual(Draw(0,mic:true)), "Mic dot");
        Check(!normal.SequenceEqual(Draw(60,accent:0xff00ff)), "Theme accent");
        Check(normal.Length==size*size*4 && normal[3]==0 && normal.Any(v=>v!=0) &&
              Enumerable.Range(0,size*size).All(i=>normal.Skip(4*i).Take(3).All(b=>b<=normal[4*i+3])), "BGRA");
    }
}
Check(Find(tray,"TrayFooter").Descendants().Any(e=>e.Attribute("Click")?.Value=="TraySettings_Click" &&
    e.Attributes().Any(a=>a.Name.LocalName=="Grid.Column" && a.Value=="1")), "Tray settings after tabs");
Check(Find(tray,"TrayBody").Descendants().Contains(Find(tray,"DeviceScroll")), "Shared endpoint cards");
Check(Find(tray,"TrayMicHeading")!=null && Find(main,"MainMicHeading")!=null,"Conditional mic label");
Check(Loc.Instance.CloseTrayTooltip=="Закрыть (в трей)" && Loc.Instance.CloseTooltip=="Закрыть","Close labels");
foreach(var xml in new[]{main,tray})
{
    Check(xml.Descendants().Count(e=>e.Name.LocalName=="VolumeSlider")==(xml==main?5:4),"Volume sliders");
    Check(xml.Descendants().Count(e=>e.Attribute("PreviewMouseRightButtonUp")?.Value=="DeviceSettings_RightClick")==4,"Context menu");
    Check(xml.Descendants().Where(e=>e.Name.LocalName=="RadioButton").All(e=>e.Descendants().Any(p=>p.Name.LocalName==((string?)e.Attribute("GroupName")=="IconMode" ? "Image" : "Path"))),"Tab icons");
}
var scale=Find(main,"ScaleSlider");
Check(scale.Name.LocalName=="VolumeSlider" && (string?)scale.Attribute("IsMoveToPointEnabled")=="False" &&
      (string?)scale.Attribute("Minimum")=="80" && (string?)scale.Attribute("Maximum")=="180" &&
      (string?)scale.Attribute("TickFrequency")=="5" && (string?)scale.Attribute("IsSnapToTickEnabled")=="True" &&
      scale.Attribute("DragFinished")!=null,"Scale capture with original limits and step");
Check(Enumerable.Range(0,1001).Select(i=>LayoutOrder.SliderValue(i/1000d,80,180,5)).Distinct()
      .SequenceEqual(Enumerable.Range(0,21).Select(i=>80d+5*i)), "All 21 scale stops");
Check(LayoutOrder.SliderValue(.248,0,100,0)==24.8, "Audio remains continuous");
Check(LayoutOrder.SliderValue(.025,80,180,5)==85, "Scale midpoint");
Check(Find(main,"AppVersionText")!=null,"Version label");
foreach (double zoom in new[] { .8, 1, 1.25, 1.5, 1.8 })
{
    double Fit(double rows, double limit = 1068) =>
        LayoutOrder.FitHeight(10, 48 + 21 + 62 + rows, zoom, 150 * zoom + 8, limit);
    double small = Fit(48), devices = Fit(6 * 52), expanded = Fit(6 * 52 + 2 * 46);
    Check(devices > small && expanded > devices, "Grow for more endpoints and expanded devices");
    Check(Fit(48) == small, "Mixer returns to previous compact height");
    Check(Fit(32 * 56, 600) == 600, "Clamp large device list to work area");
    Check(Fit(312) >= 10 + zoom * (48 + 21 + 62 + 312), "Scale applied exactly once");
}
Check(LayoutOrder.FitHeight(10,50,.8,150,900)==150,"Respect minimum height");
foreach (var (xml, nodes) in new[] { (main, new[] { "AppStack", "DeviceStack" }),
                                      (tray, new[] { "TrayAppStack", "TrayDeviceStack" }) })
{
    foreach (var name in nodes)
    {
        var node = Find(xml,name);
        Check(node.Attribute("SizeChanged")?.Value=="ListSizeChanged" &&
              node.Parent?.Name.LocalName=="ScrollViewer" &&
              node.Parent.Attribute("VerticalScrollBarVisibility")?.Value=="Auto", $"Resize and scroll {name}");
    }
}
var seven = Enumerable.Range(1,7).Select(i=>new AudioDeviceInfo
    { Id=$"out{i}", Title=$"Endpoint {i}", Subtitle=i%2==0?"Audio":"", Status=DeviceStatus.Active }).ToList();
var two = seven.Take(2).ToArray();
double collapsedRows = LayoutOrder.DeviceRows(seven,two,true,false,8);
double expandedRows = LayoutOrder.DeviceRows(seven,two,true,true,8);
Check(collapsedRows == 400, "Seven active endpoints plus disabled heading before layout");
Check(expandedRows == 500, "Two additional endpoints when expanded");
Check(LayoutOrder.DeviceRows(seven,two,false,true,8)==364, "Invisible expander contributes no height");
Check(LayoutOrder.DeviceRows([],[],false,false,0)==0, "Empty device list");
Check(LayoutOrder.DeviceRows(seven.Take(3),two,true,false,8)==188,"Audio to input recalculated without stale rows");
Check(LayoutOrder.FitHeight(10,48+21+62+collapsedRows,1,158,1000)==542, "Regression: 181 is not enough");
foreach (double zoom in new[]{.8,1,1.25,1.5,1.8})
foreach (double monitorTop in new[]{-900d,0d,120d})
{
    double bottom=monitorTop+714, min=150*zoom+8;
    var current=(Top:bottom-235, Height:235d);
    foreach(double list in new[]{collapsedRows, expandedRows, 2000d, 155d, 48d})
    {
        double desired=LayoutOrder.FitHeight(10, 48+21+62+list,zoom,min,1080);
        current=LayoutOrder.Place(current.Top,bottom,desired,min,monitorTop,monitorTop+1080);
        Check(Math.Abs(current.Top+current.Height-bottom)<.001,"Tab strip stays anchored");
        Check(current.Top>=monitorTop+4 && current.Height==Math.Min(desired,710), "Only space above bar used");
    }
}
Check(LayoutOrder.Place(70,null,550,158,0,1080)==(70d,550d),"Standard mode keeps top");
Check(LayoutOrder.Place(670,null,550,158,0,1080)==(526d,550d),"Standard mode avoids bottom clipping");
foreach (var xml in new[]{main,tray})
{
    foreach (var key in new[]{"ActiveCardHeight","OfflineCardHeight"})
        Check(xml.Descendants().Count(node=>(string?)node.Attribute("Height")=="{Binding "+key+"}")==1,
            "Device row metric shared with XAML");
}
var a = new VolumeTarget("speaker",0,false);
var b = new VolumeTarget(null,38,false);
var c = new VolumeTarget(null,0,true);
var writes = new List<(VolumeTarget,int)>();
using var start = new ManualResetEventSlim();
using var resume = new ManualResetEventSlim();
int disposed=0;
var queue = new VolumeQueue(()=>new Probe((key,value)=>{
    writes.Add((key,value));
    if(writes.Count==1){start.Set();resume.Wait(3000);}
},()=>Interlocked.Increment(ref disposed)));
queue.Post(a,1);
Check(start.Wait(3000),"Worker startup");
for(int i=0;i<10000;i++) queue.Post(a,i%100);
queue.Post(b,150);
queue.Post(c,-1);
Check(queue.HasWork,"Pending writes");
resume.Set();
queue.Dispose();
Check(writes.Count==4 && writes.Contains((a,99)) && writes.Contains((b,100)) && writes.Contains((c,0)), "Coalescing and clamping");
Check(disposed==1 && !queue.HasWork, "Writer disposed");
queue.Post(a,7);
Check(!queue.HasWork && writes.Count==4,"No writes after shutdown");
Console.WriteLine($"{total} checks passed");

sealed class Probe(Action<VolumeTarget,int> write,Action release) : VolumeQueue.IWriter
{
    public void Write(VolumeTarget key,int value) => write(key,value);
    public void Dispose() => release();
}
