using AudioSwitch;
using System.Text.Json;
using System.Xml.Linq;

if (args.FirstOrDefault()=="process") { Environment.ExitCode=ProcessSample.Run(args); return; }
if (args.Contains("--bench")) { MeterBench.Run(); return; }
int total = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new InvalidOperationException(name);
    total++;
}
var settings = JsonSerializer.Deserialize<AppSettings>("""{"Language":"EN","HiddenApps":["music"],"DoubleClickTracks":true,"DoubleClickTray":false}""")!;
Check(!settings.ReverseOrder && !settings.DeviceMenu && settings.HiddenApps.Single()=="music", "Legacy settings");
Check(!settings.MiniPlayer && settings.MediaCommands && settings.MediaArtwork && settings.TrayQuickMenu, "New defaults");
settings.TrayQuickMenu = false;
settings.MediaArtwork = false;
settings.MiniX = -200;
settings.MiniY = 130;
settings.WindowX = 102;
settings.WindowY = -720;
settings.ReverseOrder = true;

settings.DeviceMenu = true;
var json = JsonSerializer.Serialize(settings);
Check(!json.Contains("DoubleClick"), "Retired settings discarded");
var saved = JsonSerializer.Deserialize<AppSettings>(json)!;
Check(!saved.TrayQuickMenu && !saved.MediaArtwork && saved.MediaCommands, "Menu and artwork independent");
Check(saved.MiniX == -200 && saved.MiniY == 130 && saved.WindowX == 102 && saved.WindowY == -720, "Separate placement");
Check(saved.ReverseOrder && saved.DeviceMenu, "Persist both settings");
Check(LayoutOrder.ClampOrigin(-2100,400,-1920,0)==-1920 && LayoutOrder.ClampOrigin(-130,400,-1920,0)==-400, "Signed monitor edges");
Check(LayoutOrder.ClampOrigin(1900,2500,0,1920)==0, "Oversized window");
Check(LayoutOrder.MicSpace(117,74,110)==0 && LayoutOrder.MicSpace(184,74,110)==74, "Priority of all apps");
foreach(double dpi in new[]{1,1.25,1.5,2})
{
    int span=(int)(1920*dpi);
    int width=(int)(span*.5);
    int gap=(int)Math.Ceiling(8*dpi);
    Check(SavedDisplay.Edge(-gap,span,width,gap)==-1 && SavedDisplay.Edge(width+gap,span,width,gap)==1,"Monitor edges");
    Check(SavedDisplay.Edge(160,span,width,gap)==0,"Free position");
    var tile=new SavedDisplay{EdgeX=1,EdgeY=-1,TileWidth=width/(double)span,TileHeight=.5};
    var restored=JsonSerializer.Deserialize<SavedDisplay>(JsonSerializer.Serialize(tile))!;
    int pixels=SavedDisplay.Extent(restored.TileWidth,span,256);
    Check(restored.HasTile && pixels==width && SavedDisplay.Location(restored.EdgeX,.25,-span,span,pixels)==-pixels,"Right on negative monitor");
    Check(SavedDisplay.Location(restored.EdgeY,.75,40,1080,540)==40 && SavedDisplay.Location(1,0,-1080,1080,260)==-260,"Vertical anchoring");
}
Check(!new SavedDisplay{TileWidth=1.5,TileHeight=.5}.HasTile && !new SavedDisplay().HasTile,"Invalid or legacy tiles");
Check(LayoutOrder.ValidMiniHeight(220)==220 && LayoutOrder.ValidMiniHeight(double.NaN)==null, "Mini height");
Check(LayoutOrder.For(false,false) == new LayoutOrder(0,0,2), "Standard mixer/output");
Check(LayoutOrder.For(true,false) == new LayoutOrder(1,2,0), "Reversed mixer/output");
Check(LayoutOrder.For(false,true).Microphone == 0, "Input top");
Check(LayoutOrder.For(true,true).Microphone == 2, "Input bottom");
AudioDeviceInfo D(string id, DeviceStatus state, bool favorite) => new()
    { Id=id, Title=id, Subtitle="", Status=state, IsFavorite=favorite };
Check(D("a",DeviceStatus.Active,false) == D("a",DeviceStatus.Active,false), "Equal device snapshots");
Check(D("a",DeviceStatus.Active,false) != D("a",DeviceStatus.Active,true), "Favorite change invalidates snapshot");
Check(D("a",DeviceStatus.Active,false) != D("a",DeviceStatus.Disabled,false), "Status change invalidates snapshot");
Check(!new[] { D("a",DeviceStatus.Active,false), D("b",DeviceStatus.Active,false) }.SequenceEqual(new[] { D("b",DeviceStatus.Active,false), D("a",DeviceStatus.Active,false) }), "Device order change invalidates list");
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

Check(LayoutOrder.IsExternalSize(600, 500, 384, 1080), "Wide tile preserved");
Check(LayoutOrder.IsExternalSize(384, 1070, 384, 1080), "Full-height tile preserved");
Check(!LayoutOrder.IsExternalSize(384, 520, 384, 1080), "Restored compact size releases tile guard");
Check(LayoutOrder.ClampOrigin(-1800, 400, -1920, 0) == -1800, "Negative monitor origin");
Check(LayoutOrder.ClampOrigin(-3000, 400, -1920, 0) == -1920, "Removed monitor recovery");
Check(LayoutOrder.ClampOrigin(1000, 400, 0, 1080) == 680, "Portrait right edge");
Check(LayoutOrder.ClampOrigin(500, 1200, 0, 1080) == 0, "Oversized window starts at work area");
Check(LayoutOrder.ClampOrigin(int.MaxValue, 400, 0, 1080) == 680, "Extreme coordinate");
var roundtrip = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(new AppSettings { WindowX = -1800, WindowY = -200, MiniPlayer = true, MediaCommands = false, MediaArtwork = false }))!;
Check(roundtrip.WindowX == -1800 && roundtrip.WindowY == -200 && roundtrip.MiniPlayer && !roundtrip.MediaCommands && !roundtrip.MediaArtwork, "Persist signed coordinates and new options");

Check(LayoutOrder.ValidMiniHeight(null) == null && LayoutOrder.ValidMiniHeight(double.NaN) == null, "Invalid mini height");
Check(LayoutOrder.ValidMiniHeight(240) == 240 && LayoutOrder.ValidMiniHeight(3000) == null, "Bounded mini height");
Check(JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(new AppSettings { MiniHeight = 240 }))!.MiniHeight == 240, "Mini height roundtrip");

var appCode = File.ReadAllText("App.xaml.cs");
Check(appCode.Contains("catch (WaitHandleCannotBeOpenedException)") && appCode.Contains("Shutdown(activated ? 0 : 1)"), "Activation startup retry and failure status");
var jumpCode = File.ReadAllText("DeviceJumpList.cs");
Check(jumpCode.Contains("pipe.Connect(5000)") && jumpCode.Contains("timeout.CancelAfter(1500)"), "Bounded startup wait and read timeout");
Check(jumpCode.Contains("using var process = System.Diagnostics.Process.GetCurrentProcess()"), "Session lookup disposes process wrapper");
var mainCode = File.ReadAllText("MainWindow.xaml.cs").ReplaceLineEndings("\n");
var meterRecoveryCode = File.ReadAllText("AudioCore.cs");
Check(meterRecoveryCode.Split("_sessionMeters.RemoveAt(i--);").Length == 3, "Failed session meters removed on HRESULT or exception");
Check(meterRecoveryCode.Contains("if (_endpoint.GetMasterVolumeLevelScalar(out _) < 0) Reset();"), "Failed cached endpoint invalidated");
var sessionErrorCode = File.ReadAllText("AudioCore.cs");
Check(sessionErrorCode.Split("ctrl.GetState(out AudioSessionState state) != 0 || state == AudioSessionState.Expired").Length == 3, "Expired and unreadable sessions excluded from listing and writes");
Check(sessionErrorCode.Contains("pidResult < 0 || pid == 0") && sessionErrorCode.Contains("pidResult < 0 || sessionPid == 0"), "Invalid process IDs excluded");
Check(sessionErrorCode.Contains("simpleVol.GetMasterVolume(out float vol) != 0 || simpleVol.GetMute(out bool muted) != 0"), "Unreadable session volume excluded");
var boundedCacheCode = File.ReadAllText("AudioCore.cs");
Check(boundedCacheCode.Contains("StoreBounded(_iconCache, exePath, icon, MaxIconCacheEntries)") && boundedCacheCode.Contains("StoreBounded(_processCache, pid,"), "Process and icon cache bounded insertion");
Check(boundedCacheCode.Contains("StoreBounded(_fxGuidCache, deviceId, loaded, MaxFxGuidCacheEntries)"), "FX cache bounded insertion");
Check(boundedCacheCode.Contains("!cache.ContainsKey(key) && cache.Count >= capacity") && boundedCacheCode.Contains("cache.Remove(victim);"), "Cache replacement does not evict on existing key");
Check(mainCode.Contains("public void ScheduleIdleMemoryTrim()\n    {\n        if (_isExplicitExit) return;") && mainCode.Contains("public void OnTrayFlyoutHidden()\n    {\n        if (_isExplicitExit) return;"), "Shutdown cannot rearm idle trim through flyout");
Check(mainCode.Contains("if (!_idleTrimTimer.IsEnabled) _idleTrimTimer.Start();"), "Idle trim requests coalesce");
Check(mainCode.Contains("bool shouldRunMixerTimers = !_isExplicitExit && IsLoaded") && mainCode.Contains("private void Window_StateChanged(object? sender, EventArgs e)\n    {\n        if (_isExplicitExit) return;"), "Window state cannot restart timers during shutdown");
Check(mainCode.Contains("SystemEvents.PowerModeChanged += OnPowerModeChanged") && mainCode.Contains("SystemEvents.PowerModeChanged -= OnPowerModeChanged"), "Power event subscription lifetime");
Check(mainCode.Contains("PowerModes.Resume") && mainCode.Contains("_invalidateDevices = true;"), "Resume schedules device refresh");
Check(mainCode.Contains("if (!IsLoaded || _miniActive || _isUpdatingUi) return;"), "Mini mode tab guard");
XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
var strip = XDocument.Load("MediaStrip.xaml");
Check(Find(strip,"TransportKeys").Elements().Where(el=>el.Attribute("Tag")!=null).Select(el=>(string?)el.Attribute("Tag")).SequenceEqual(new[]{"177","179","176"}),"Media key order");
Check((int)Find(strip,"Artwork").Attribute("Width")! <= 52 && (int)Find(strip,"Artwork").Attribute("Height")! <= 52,"Compact artwork");
Check(mainCode.Contains("MiddleClick += OnTrayMiddleClick") && mainCode.Contains("MiddleClick -= OnTrayMiddleClick") && File.ReadAllText("TrayCommands.cs").Contains("MouseButton.Middle"),"Middle mouse wiring");
Check(mainCode.Contains("private void OnLanguageChanged()\n    {\n        if (_isExplicitExit) return;\n        RefreshJumpList();"), "Jump List follows language changes");
Check(mainCode.Contains("if (_isExplicitExit || _sessionEnding) return;\n\n        if (_settings.MinimizeToTrayOnClose)") &&
    mainCode.Contains("_settings.LastWindowVisible=false;") && mainCode.Contains("RememberWindowVisibility(true)") &&
    File.ReadAllText("App.xaml.cs").Contains("_mainWindow?.SaveSession(ending:true)"),
    "Session end and explicit exit bypass close-to-tray, opening and hiding save their own state");
var trayHostCode = File.ReadAllText("TrayIconHost.cs");
Check(trayHostCode.Contains("_iconRegistered = Shell_NotifyIcon(NIM_ADD, ref data)") && trayHostCode.Contains("!Shell_NotifyIcon(NIM_MODIFY, ref data)"), "Tray registration failure tracked");
Check(trayHostCode.Contains("!tipChanged && !iconChanged && _iconRegistered") && trayHostCode.Contains("_lastRegistrationAttempt >= 1000"), "Tray retry throttled even for unchanged state");
Check(mainCode.Contains("ExplorerRestarted += OnExplorerRestarted") && mainCode.Contains("ExplorerRestarted -= OnExplorerRestarted"), "Explorer event lifetime");
Check(mainCode.Contains("_audioManager.AdjustMasterVolume(steps * 2);\n        NotifyExternalAudioChange();"), "Tray wheel uses shared refresh");
Check(mainCode.Contains("public void NotifyExternalAudioChange()\n    {\n        if (_isExplicitExit) return;\n        if (VolumeBusy)"), "External refresh respects pending volume writes");
Check(mainCode.Contains("MasterCard.Visibility != Visibility.Visible || _masterDeviceId == null") && mainCode.Contains("float rawMic = (_micDeviceId == null"), "Main endpoint meters require valid device IDs");
var trayCode = File.ReadAllText("TrayFlyoutWindow.xaml.cs");
var vmCode = File.ReadAllText("ViewModels.cs");
var sliderCode = File.ReadAllText("VolumeSlider.cs");
Check(mainCode.Contains("if (!target[i].MatchesSession(snapshots[i]))") && trayCode.Contains("if (!target[i].MatchesSession(snapshots[i]))"), "Stable session order fast path in both views");
Check(vmCode.Contains("ProcessId == snap.ProcessId && AppKey == snap.AppKey && IsSystemSounds == snap.IsSystemSounds"), "Session identity includes immutable metadata");
Check(mainCode.Contains("aliveKeys.Contains((target[i].ProcessId, target[i].AppKey, target[i].IsSystemSounds))") && trayCode.Contains("aliveKeys.Contains((target[i].ProcessId, target[i].AppKey, target[i].IsSystemSounds))"), "Remove stale session identities in both views");
Check(sliderCode.Contains("IsEnabledChanged += (_, _) => { if (!IsEnabled) EndDrag(); };"), "Disabled slider ends drag");
Check(sliderCode.Contains("if (!IsEnabled || !IsVisible || !IsMouseCaptured || Mouse.LeftButton"), "Render drag guards invalid state");
Check(sliderCode.Contains("if (!IsMouseCaptured) EndDrag();"), "Ignore unrelated capture loss");
Check(mainCode.Contains("if (!_audioChangeDebounceTimer.IsEnabled) _audioChangeDebounceTimer.Start();"), "Audio burst coalescing");
Check(trayCode.Contains("if (_controller.AudioManagerInstance is { } audio) RefreshMixer(audio);"), "Periodic tray refresh avoids forced positioning");
Check(vmCode.Contains("(next == 0) == (_peakLevel == 0)"), "Peak zero transition guard");
var main = XDocument.Load("MainWindow.xaml");
var tray = XDocument.Load("TrayFlyoutWindow.xaml");
XElement Find(XDocument doc,string key) => doc.Descendants().Single(e=>(string?)e.Attribute(x+"Name")==key);
bool Before(string a,string b) => XNode.DocumentOrderComparer.Compare(Find(tray,a),Find(tray,b))<0;
Check(Before("TrayDisabledExpander","TrayActiveDevicesList"),"Disabled above active");
Check(Before("TrayMicSection","TrayHiddenAppsExpander") && Before("TrayHiddenAppsExpander","TrayAppsList")
    && Before("TrayAppsList","TrayMasterCard"),"Tray mixer order");
Check(Before("NavMixer","NavAudio") && Before("NavAudio","NavMicrophones"),"Tray tab order");
var themes = main.Descendants().Where(e=>e.Attribute("GroupName")?.Value=="ThemeMode").ToArray();
Check(themes.Length==6 && themes.All(e=>e.Attribute("MouseEnter")==null && e.Attribute("MouseLeave")==null &&
    e.Attribute("Checked")?.Value=="Theme_Checked"), "Apply themes only on selection");
Check(settings.IconStyle=="Ring" && IconPixels.Parse(null)==IconKind.Ring && IconPixels.Parse("42")==IconKind.Ring,"Icon fallback");
for (int i=-1;i<=101;i++)
    Check(IconPixels.TaskbarVolume(i,false)==Math.Clamp(i,0,100) && IconPixels.TaskbarVolume(i,true)==0,"Taskbar volume and mute");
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
Check(new[]{Find(tray,"TrayMicHeading"), Find(main,"MainMicHeading"), Find(tray,"TrayAppsHeading"), Find(main,"AppsHeading")}.All(e=>(string?)e.Attribute("Visibility")=="Collapsed"),"Mixer headings collapsed");
Check(Loc.Instance.CloseTrayTooltip=="Закрыть (в трей)" && Loc.Instance.CloseTooltip=="Закрыть","Close labels");
foreach(var xml in new[]{main,tray})
{
    Check(xml.Descendants().Count(e=>e.Name.LocalName=="VolumeSlider")==(xml==main?7:4),"Volume sliders");
    Check(xml.Descendants().Count(e=>e.Attribute("PreviewMouseRightButtonUp")?.Value=="DeviceSettings_RightClick")==4,"Context menu");
    Check(xml.Descendants().Where(e=>e.Name.LocalName=="RadioButton").All(e=>e.Descendants().Any(p=>p.Name.LocalName==((string?)e.Attribute("GroupName")=="IconMode" ? "Image" : "Path"))),"Tab icons");
}
Check(LayoutOrder.ScreenPoint(0xFF38FC18L) == (-1000, -200), "Signed mouse coordinates on secondary displays");
Check(LayoutOrder.ScreenPoint(0x03840780L) == (1920, 900), "Screen point unpacking");
Check((string?)Find(main,"MasterSlider").Attribute("RailHeight")=="7" &&
      (string?)Find(tray,"TrayMasterSlider").Attribute("RailHeight")=="7","Double output slider thickness");
Check(Find(main,"MiniToggle").ElementsBeforeSelf().Last()==Find(main,"TabInput") &&
      Find(main,"MiniToggle").Parent!=Find(main,"PinButton").Parent, "Fourth main action");
Check(Find(tray,"TrayMini").ElementsBeforeSelf().Last()==Find(tray,"NavMicrophones"), "Fourth tray action");
Check(Find(main,"Pages").Elements().Count()==9 && Find(main,"PageButtons").Elements().Count()==9,"Settings pages");
Check(Find(main,"MiniMicButton").Attribute("Click")?.Value=="MiniDevices_Click","Mini microphone menu");
Check(Find(strip,"SeekBar").Attribute("DragFinished")?.Value=="PositionFinished" &&
    Find(strip,"SeekBar").Attribute("RailHeight")?.Value=="2","Playback controls");
Check(Find(main,"MainMicSlider").Attribute("RailHeight")?.Value=="7" &&
    Find(tray,"TrayMicSlider").Attribute("RailHeight")?.Value=="7","Double mic rail");
foreach(var doc in new[]{main,tray})
    Check(doc.Descendants().Count(node=>node.Name.LocalName=="SignalBar")==2,"App and hidden meters");
var legacy=JsonSerializer.Deserialize<AppSettings>("""{"UiScale":1.45,"TrayQuickMenu":false,"ShowMiniButton":false,"LastTab":"Output","MediaArtwork":false}""")!;
Check(!legacy.TrayQuickMenu && !legacy.MediaArtwork && legacy.LaunchOnLogin==null,"Explicit legacy options");
Check(legacy.RememberTray && !legacy.HighlightActivity && legacy.SignalMeters && !legacy.MiniShowDeviceName && legacy.MiniPercent==PercentMode.Above &&
      legacy.MediaSeek && legacy.HideSeekUntilHover && !legacy.ReduceLoad && !legacy.ScaleByDisplay && legacy.UnifiedScale,"Missing preferences default");
Check(legacy.TrayStart()=="Mixer" && legacy.LastTab=="Output","Independent tray tab");
var custom=JsonSerializer.Deserialize<AppSettings>("""{"MediaSeek":false,"HighlightActivity":true,"HideSeekUntilHover":false,"ShowMiniButton":false}""")!;
Check(!custom.MediaSeek && custom.HighlightActivity && !custom.HideSeekUntilHover && !JsonSerializer.Serialize(custom).Contains("ShowMiniButton"),"Keep saved preferences and ignore retired switch");
legacy.LastTrayTab="Mini";
Check(legacy.TrayStart()=="Mini" && legacy.LastTab=="Output","Tray mini is independent");
Check(Find(tray,"TrayMini").Attribute("Tag")?.Value=="Mini" && Find(tray,"TrayMini").Attribute("Checked")?.Value=="TrayTab_Checked","In-place mini tab");
Check(Find(strip,"SeekContents").Elements().Where(el=>el.Attribute(x+"Name")!=null).Select(el=>el.Attribute(x+"Name")?.Value).SequenceEqual(new[]{"PositionText","SeekBar","DurationText"}),"Timecodes flank seek");
Check(!strip.Descendants().Any(el=>el.Attribute(x+"Name")?.Value is "VolumeSpeaker" or "MediaVolume" or "VolumeHost" or "ExtraRow"),"No app-volume controls or extra media row");
Check(Find(strip,"SeekBar").Attribute("Foreground")?.Value=="{DynamicResource SeekBrush}" &&
      Find(strip,"SeekBar").Attribute("MouseMove")?.Value=="PreviewPosition" &&
      Find(strip,"PreviewBadge").Parent!.Attribute("IsHitTestVisible")?.Value=="False","Time preview cannot intercept clicks");
Check(Find(strip,"Artwork").Parent==Find(strip,"LayoutRoot") && Find(strip,"Commands").Parent==Find(strip,"TitleClip").Parent &&
    Find(strip,"ArtistText").Parent==Find(strip,"TitleText").Parent,"Single transport line with shared caption");
Check(Find(main,"MiniGlyph").Attribute("Stroke")!.Value.Contains("Foreground"),"Mini glyph follows button foreground");
Check(Find(main,"MiniBack").Descendants().Single(e=>e.Name.LocalName=="Path").Attribute("Stroke")!.Value.Contains("Foreground"),"Mini exit follows button foreground");
var titleTrack=Find(strip,"TitleTrack");
Check(titleTrack.Parent==Find(strip,"TitleClip") && titleTrack.Parent!.Name.LocalName=="CaptionViewport" &&
    titleTrack.Parent.Attribute("ClipToBounds")?.Value=="True" && titleTrack.Attribute("Orientation")?.Value=="Horizontal" &&
    Find(strip,"TitleLine").Parent==titleTrack && Find(strip,"TitleRepeat").Parent==titleTrack &&
    titleTrack.Descendants().Contains(Find(strip,"TitleOffset")), "Both title copies move together inside a stationary viewport");
Check(Find(strip,"Artwork").Attribute("ToolTip")!.Value.Contains("TitleClip"),"Title on cover");
Check(Find(main,"MiniOptions").Elements().Count(e=>e.Name.LocalName=="CheckBox")==2 &&
    Find(main,"MiniOptions").Descendants().Contains(Find(main,"MiniSignalMeterCheck")) &&
    Find(main,"PlayerLayoutsPanel").Name.LocalName=="StackPanel" && File.ReadAllText("PlayerPanel.cs").Contains("TitleAboveControls") &&
    Find(main,"TransportOptions").Descendants().Contains(Find(main,"ScrollMediaTitleCheck")),"Grouped playback options");
Check(Find(main,"MediaButtons").Parent!.Name.LocalName=="Grid" && Find(tray,"TrayMedia").Parent!.Name.LocalName=="Grid" &&
    Find(strip,"SeekSpace").Parent==Find(strip,"Surface").Parent && Find(strip,"SeekSpace").Attribute("Margin")==null,
    "Loudness does not reserve space beside the timeline");
var fresh=JsonSerializer.Deserialize<AppSettings>("""{"MediaCommands":true,"MiniShowDeviceName":true}""")!;
Check(fresh.ScrollMediaTitle && fresh.MiniSignalMeter && Enum.GetValues<PlayerPlace>().All(place=>fresh.Layout(place).Above && !fresh.Layout(place).OneLine),"New media defaults on upgrade");
foreach(bool globalMeter in new[]{false,true})
foreach(bool miniMeter in new[]{false,true})
foreach(bool highlight in new[]{false,true})
{
    var levels=new AppSettings{SignalMeters=globalMeter,MiniSignalMeter=miniMeter,HighlightActivity=highlight};
    Check(levels.SignalMetersFor(true)==(globalMeter && miniMeter) && levels.SignalMetersFor(false)==globalMeter,"Separate mini meter permission");
    Check(levels.NeedPeaksFor(true)==(highlight || globalMeter && miniMeter) && levels.NeedPeaksFor(false)==(globalMeter || highlight),"Stop unneeded sample polling");
}
foreach(bool miniCaption in new[]{false,true})
foreach(bool normalCaption in new[]{false,true})
{
    var model=new AppSettings{MiniTitleAbove=miniCaption,StandardTitleAbove=normalCaption,
        ScrollMediaTitle=false,MiniSignalMeter=false,LaunchOnLogin=miniCaption};
    var back=JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(model))!;
    Check(back.TitleAbove(true)==miniCaption && back.TitleAbove(false)==normalCaption && !back.ScrollMediaTitle &&
        !back.MiniSignalMeter && back.LaunchOnLogin==miniCaption,"Independent caption, startup and meter preferences persist");
}
Check(TitleMotion.Distance(false,400,100)==0 && TitleMotion.Distance(true,100,100)==0 &&
    TitleMotion.Distance(true,40,80)==0 && TitleMotion.Distance(true,220,0)==0,"No scrolling for disabled, hidden or short captions");
Check(TitleMotion.Speed==16 && TitleMotion.PauseSeconds==5,"Keep the slow one-way loop and pause");
Check(titleTrack.Attribute("SnapsToDevicePixels")?.Value=="False" && titleTrack.Attribute("UseLayoutRounding")?.Value=="False",
    "Fractional caption offsets");
var playbackSource=File.ReadAllText("Playback.cs");
Check(!playbackSource.Contains("SetDesiredFrameRate(") && playbackSource.Contains("TextHintingMode.Animated"),
    "Compositor-paced caption with animated text hinting");
foreach (var width in new[]{64d,120.5,220d,320d})
{
    Check(TitleMotion.Distance(true,960,width)==988 && TitleMotion.Distance(true,width,width)==0,
        "Caption motion depends on the window width, not its duplicate");
    Check(TitleMotion.Distance(true,960,width)==TitleMotion.Distance(true,960,width+1),
        "Resizing an overflowing caption preserves its travel distance");
}
foreach(double textWidth in new[]{101d,144.5,330d,760d,2048d})
{
    double distance=TitleMotion.Distance(true,textWidth,100);
    Check(distance>textWidth && textWidth+TitleMotion.Gap-distance==0,"Loop finishes at the same caption origin");
    Check(Math.Abs(distance/TitleMotion.TravelSeconds(distance)-16)<1e-8,"Loop speed independent of title length");
}
var startupSource=File.ReadAllText("SettingsStore.cs");
var startup= startupSource[startupSource.IndexOf("internal static void Initialize(AppSettings",StringComparison.Ordinal)..startupSource.IndexOf("internal static bool BlockedByWindows",StringComparison.Ordinal)];
Check(startup.Contains("LaunchOnLogin.HasValue") && startup.Contains("IsEnabled()") && !startup.Contains("SetEnabled(") &&
    !startup.Contains("SetValue(") && !startup.Contains("DeleteValue("),"Startup migration never edits the registration");
var retired=JsonSerializer.Deserialize<AppSettings>("""{"MiniVolume":true,"MediaSeek":false}""")!;
Check(!retired.MediaSeek && !retired.MiniShowDeviceName && retired.MiniPercent==PercentMode.Above && !JsonSerializer.Serialize(retired).Contains("MiniVolume"),"Upgrade from 1.2.9");
foreach (bool name in new[]{false,true})
foreach (bool percent in new[]{false,true})
{
    var preferred=JsonSerializer.Deserialize<AppSettings>("{\"MiniShowPercent\":"+percent.ToString().ToLowerInvariant()+",\"MiniShowDeviceName\":"+name.ToString().ToLowerInvariant()+"}")!;
    preferred.NormalizeView();
    Check(!JsonSerializer.Serialize(preferred).Contains("MiniShowPercent"),"Legacy flag is read-only");
    var prefs=JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(preferred))!;
    Check(OutputLabels.For(SurfaceMode.Mini,prefs)==new OutputLabels(name,name && percent,!name && percent),"Independent mini labels");
    Check(OutputLabels.For(SurfaceMode.Main,prefs)==new OutputLabels(true,true,false),"Full view keeps both output labels");
}
Check(AppSettings.ResolveLanguage(null,"ru")=="RU" && AppSettings.ResolveLanguage(null,"it")=="EN" &&
    AppSettings.ResolveLanguage("RU","en")=="RU" && AppSettings.ResolveLanguage("EN","ru")=="EN","Locale fallback");
Check(fresh.CoverSize==60 && !fresh.GeometryLocked && fresh.FollowContent && fresh.CapSize &&
    fresh.MainTabs==TabView.Both && fresh.TrayTabs==TabView.Both && fresh.Alignment==ContentDock.Auto &&
    fresh.EmptyHeight==EmptyPlayer.Auto,"Content fit on new profiles");
var bad=JsonSerializer.Deserialize<AppSettings>("""{"MainGlass":null,"MiniGlass":{"Opacity":-1,"Blur":200},"CoverSize":950,"MainPercent":61,"Sizing":82}""")!;
bad.NormalizeView();
Check(bad.MainGlass.Opacity==90 && bad.MiniGlass.Opacity==25 && bad.MiniGlass.Blur==100 &&
    bad.CoverSize==72 && bad.MainPercent==PercentMode.Above && bad.FollowContent,"Bound invalid options");
foreach(var mode in Enum.GetValues<SurfaceMode>())
{
    var g=fresh.Glass(mode);
    Check(!g.Enabled && g.Opacity==90 && !g.Constant && g.Controls==90 && g.Blur==30 && fresh.Percent(mode)==PercentMode.Above,"Surface defaults");
}
foreach(var modeA in Enum.GetValues<PercentMode>())
foreach(var modeB in Enum.GetValues<PercentMode>())
foreach(var modeC in Enum.GetValues<PercentMode>())
{
    var f=new AppSettings{MainPercent=modeA,TrayPercent=modeB,MiniPercent=modeC};
    var back=JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(f))!;
    foreach(var m in Enum.GetValues<SurfaceMode>())
    {
        var label=OutputLabels.For(m,back);
        var v=m==SurfaceMode.Main?modeA:m==SurfaceMode.Tray?modeB:modeC;
        Check(label.HeaderPercent==(v==PercentMode.Above) && label.InlinePercent==(v==PercentMode.Right),"Exclusive percentages");
    }
}
foreach(var heightMode in Enum.GetValues<EmptyPlayer>())
foreach(bool edge in new[]{true,false})
foreach(bool seek in new[]{true,false})
foreach(bool cover in new[]{true,false})
foreach(bool above in new[]{true,false})
{
    var f=new AppSettings{EmptyHeight=heightMode,MediaArtwork=cover,MiniTitleAbove=above,MediaSeek=seek};
    bool fixedHeight=heightMode is EmptyPlayer.Fixed or EmptyPlayer.Controls || (heightMode==EmptyPlayer.Auto && edge);
    double empty=ViewPolicy.Height(true,false,edge,false,false,false,f);
    double active=ViewPolicy.Height(true,true,edge,cover,above,seek,f);
    Check(active>0 && (fixedHeight ? active==empty : empty==0),"Idle height policy");
    if(fixedHeight) Check(empty==ViewPolicy.Height(true,true,edge,cover,false,false,f),"No jump when metadata arrives");
}
foreach(var dpi in new[]{1d,1.25,1.5,2})
{
    Check(ViewPolicy.NearEdge(100,880-(int)(dpi*8),300,120,1080,1000,dpi),"Bottom edge by effective DPI");
    Check(!ViewPolicy.NearEdge(100,800,300,120,1080,1000,dpi),"Floating player");
}
Check(ViewPolicy.Dock(ContentDock.Auto,true)==ContentDock.Bottom && ViewPolicy.Dock(ContentDock.Auto,false)==ContentDock.Top,"Automatic alignment");
Check(ViewPolicy.CompactTabs(TabView.Auto,120,140,false) && ViewPolicy.CompactTabs(TabView.Auto,143,140,true)
    && !ViewPolicy.CompactTabs(TabView.Auto,152,140,true),"Tab hysteresis");
foreach(bool limit in new[]{true,false})
foreach(var sizing in Enum.GetValues<WindowSizing>())
{
    var f=new AppSettings{Sizing=sizing,GeometryLocked=true,LimitGrowth=limit};
    Check(!f.FollowContent && !f.CapSize,"Lock takes priority");
    f.GeometryLocked=false;
    Check(f.CapSize==(limit || sizing==WindowSizing.Content) && f.LimitGrowth==limit,"Restore free-size preference");
}
var upgrade=JsonSerializer.Deserialize<AppSettings>("""{"MiniPercent":1,"MiniShowPercent":false,"MiniShowDeviceName":true,"AlwaysOnTop":true,"Language":"RU"}""")!;
upgrade.NormalizeView();
Check(upgrade.MiniPercent==PercentMode.Right && upgrade.AlwaysOnTop && upgrade.Language=="RU","Canonical setting wins");
foreach(var xmlDoc in new[]{main,tray})
    Check(xmlDoc.Descendants().Count(n=>n.Attribute("Visibility")?.Value.Contains("Percentage.Right")==true)==3 &&
        xmlDoc.Descendants().Count(n=>n.Attribute("Visibility")?.Value.Contains("Percentage.Above")==true)==3,"App, hidden and mic percentages");
foreach(var name in new[]{"ScaleSlider","TrayScaleSlider","MiniScaleSlider"})
    Check(Find(main,name).Attribute("ValueChanged")?.Value=="ScaleSlider_ValueChanged","All scale controls");
Check(!SignalMath.Distinct((0,93,213),(56,189,248)) && !SignalMath.Distinct((244,20,50),(200,30,0)) &&
      SignalMath.Distinct((16,185,129),(56,189,248)),"Hue distance includes red wraparound and shades of blue");
Check(Math.Abs(SignalMath.Contrast((0,0,0),(255,255,255))-21)<1e-6,"Luminance scale");
legacy.LastTrayTab="Microphones";
Check(legacy.TrayStart()=="Microphones","Restore last tray mode");
legacy.RememberTray=false;
Check(legacy.TrayStart()=="Mixer" && legacy.LastTrayTab=="Microphones","Ignore stored tab");
legacy.RememberTray=true;
legacy.LastTrayTab="42";
Check(legacy.TrayStart()=="Mixer","Invalid tab fallback");
foreach(var mode in Enum.GetValues<SurfaceMode>()) Check(legacy.ScaleFor(mode,"A")==1.45,"Migration zoom");
legacy.UnifiedScale=false;
legacy.SetScale(SurfaceMode.Mini,"A",1.15);
legacy.SetScale(SurfaceMode.Tray,"B",1.25);
Check(legacy.ScaleFor(SurfaceMode.Main,"B")==1.45 && legacy.ScaleFor(SurfaceMode.Mini,"B")==1.15 && legacy.ScaleFor(SurfaceMode.Tray,"A")==1.25,"Independent global zoom");
legacy.ScaleByDisplay=true;
legacy.SetScale(SurfaceMode.Mini,"A",1.75);
legacy.SetScale(SurfaceMode.Mini,"B",.9);
legacy.SetScale(SurfaceMode.Tray,"A",1.35);
legacy.LaunchOnLogin=false;
legacy=JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(legacy))!;
Check(legacy.LaunchOnLogin==false && legacy.ScaleFor(SurfaceMode.Mini,"A")==1.75 && legacy.ScaleFor(SurfaceMode.Mini,"B")==.9 && legacy.ScaleFor(SurfaceMode.Tray,"A")==1.35,"Per-display roundtrip");
legacy.UnifiedScale=true;
legacy.SetScale(SurfaceMode.Main,"A",1.6);
Check(legacy.ScaleFor(SurfaceMode.Tray,"A")==1.6 && legacy.ScaleFor(SurfaceMode.Mini,"B")==1.45,"Common per display");
legacy.UnifiedScale=false;
legacy.ScaleByDisplay=false;
Check(legacy.ScaleFor(SurfaceMode.Mini,"A")==1.15,"Global profile preserved");
Check(AppSettings.ValidScale(double.NaN)==1 && AppSettings.ValidScale(9)==1.8 && AppSettings.ValidScale(-3)==.8,"Zoom validation");
foreach(int startX in new[]{-3840,0,2560})
foreach(int span in new[]{0,816,1540,3300})
foreach(double fraction in new[]{0,.25,.5,1})
{
    int pos=SavedDisplay.Origin(fraction,startX,span);
    Check(pos>=startX && pos<=startX+span && SavedDisplay.Origin(SavedDisplay.Ratio(pos,startX,span),startX,span)==pos,"No placement drift");
}
Check(SavedDisplay.Origin(1,-1920,1650)==-270 && SavedDisplay.Origin(.5,0,1100)==550,"Changed display");
Check(LayoutOrder.MicSpace(73,90,44)==0 && LayoutOrder.MicSpace(74,90,44)==30 && LayoutOrder.MicSpace(110,90,44)==66 && LayoutOrder.MicSpace(200,90,44)==90,"Mic priority");
Check(!new SeekRange(0,0,0,0,0).Valid && !new SeekRange(0,100,0,0,60).Valid &&
      !new SeekRange(0,100,0,100,101).Valid && !new SeekRange(0,long.MaxValue,0,long.MaxValue,1).Valid,"No seek on unknown/live data");
var range=new SeekRange(100,1100,200,1000,350);
Check(range.Valid && range.Fraction==.25 && range.Target(0)==200 && range.Target(.75)==850 && range.Target(1)==1000,"Bounded seek with offset");
const long sec=TimeSpan.TicksPerSecond;
var clip=new SeekRange(60*sec,300*sec,60*sec,300*sec,127*sec);
Check(clip.Preview(0)=="0:00" && clip.Preview(.5)=="2:00" && clip.Preview(1)=="4:00","Preview relative to start");
var clipped=clip with {Min=90*sec, Max=240*sec};
Check(clipped.Preview(-.5)=="0:30" && clipped.Preview(2)=="3:00","Preview obeys seek boundaries");
Check(SeekRange.Format(3661*sec)=="1:01:01" && SeekRange.Format(3600*sec-1)=="59:59","Hours and subseconds");
foreach(double width in new[]{54,96,173.5,370})
{
    Check(clip.Preview(LayoutOrder.Position(6.5,width,13))=="0:00" &&
        clip.Preview(LayoutOrder.Position(width/2,width,13))=="2:00" &&
        clip.Preview(LayoutOrder.Position(width-6.5,width,13))=="4:00","Track fraction with thumb");
}
Check(clip.Position==127*sec,"Preview leaves position untouched");
Check(SignalMath.Similar(56,185,240,59,183,246) && !SignalMath.Similar(16,185,129,56,189,248),"Correct similar colors only");
foreach(int hz in new[]{60,120,144,240})
{
    double prev=0;
    for(int frame=0;frame<=hz/10;frame++)
    {
        double current=SignalMath.Blend(0,1,frame*1000d/hz);
        Check(current>=prev && current<=1,"Stable signal interpolation");
        prev=current;
    }
    Check(prev==1,"Target reached");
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
Check(LayoutOrder.VerticalPixels(100.4, 200.4, 1.25) == (126, 376), "Fractional DPI rounds both edges");
Check(LayoutOrder.VerticalPixels(100.4, 200.4, 1.5).Bottom == LayoutOrder.VerticalPixels(150.4, 150.4, 1.5).Bottom, "Reverse fit preserves physical bottom");
Check(LayoutOrder.VerticalPixels(-200.4, 100.4, 1.25) == (-250, -125), "Negative monitor coordinates");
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
Check(queue.HasWork && queue.HasPendingWrites,"Pending writes");
resume.Set();
queue.Dispose();
Check(writes.Count==4 && writes.Contains((a,99)) && writes.Contains((b,100)) && writes.Contains((c,0)), "Coalescing and clamping");
Check(disposed==1 && !queue.HasWork, "Writer disposed");
queue.Post(a,7);
Check(!queue.HasWork && writes.Count==4,"No writes after shutdown");
// A re-posted active target must not jump ahead of an already queued target.
var fairWrites = new List<(VolumeTarget,int)>();
using var fairStarted = new ManualResetEventSlim();
using var fairResume = new ManualResetEventSlim();
var fairQueue = new VolumeQueue(() => new Probe((key,value) => {
    fairWrites.Add((key,value));
    if (fairWrites.Count == 1) { fairStarted.Set(); fairResume.Wait(3000); }
}, () => {}));
fairQueue.Post(a, 1);
Check(fairStarted.Wait(3000), "Fair queue startup");
fairQueue.Post(b, 20);
fairQueue.Post(a, 30);
Parallel.For(0, 1000, i => fairQueue.Post(a, i % 100));
fairQueue.Post(a, 77);
fairQueue.Post(b, 42);
fairResume.Set();
fairQueue.Dispose();
Check(fairWrites.SequenceEqual(new[]{(a,1),(b,42),(a,77)}), "FIFO targets and latest concurrent value");
Check(!fairQueue.HasWork, "Fair queue drained");
using var retiring = new ManualResetEventSlim();
using var finishRetiring = new ManualResetEventSlim();
int retireWrites = 0;
int created = 0;
var retiringQueue = new VolumeQueue(() => {
    int instance = Interlocked.Increment(ref created);
    return new Probe((_, _) => Interlocked.Increment(ref retireWrites), () => {
        if (instance == 1) { retiring.Set(); finishRetiring.Wait(3000); }
    });
});
retiringQueue.Post(a, 10);
Check(retiring.Wait(3000), "Writer retirement started");
Check(retiringQueue.HasWork, "Retiring writer remains busy");
Check(!retiringQueue.HasPendingWrites, "Retirement alone does not block UI refresh");
retiringQueue.Post(a, 20);
Check(retiringQueue.HasPendingWrites, "New write during retirement blocks UI refresh");
var closing = Task.Run(retiringQueue.Dispose);
finishRetiring.Set();
Check(closing.Wait(3000) && retireWrites == 2 && !retiringQueue.HasWork, "Shutdown drains successor writer");
int attempts = 0, releases = 0;
using var recovered = new ManualResetEventSlim();
var retryQueue = new VolumeQueue(() => new Probe((_, _) => {
    if (Interlocked.Increment(ref attempts) == 1) throw new InvalidOperationException("Test failure");
    recovered.Set();
}, () => Interlocked.Increment(ref releases)));
retryQueue.Post(a, 10);
Check(SpinWait.SpinUntil(() => Volatile.Read(ref releases) == 1, 3000), "Failed writer released");
retryQueue.Post(a, 20);
Check(recovered.Wait(3000), "New writer handles subsequent command");
retryQueue.Dispose();
Check(releases == 2 && !retryQueue.HasWork, "Recovered writer released");
// 1.3.3 migration, layout, media arbitration and optional local diagnostics.
{
    var pref=new AppSettings();
    Check(pref.UiScale==1.2 && !pref.LogErrors && !pref.DetailedDiagnostics && pref.AllowSeekRepeat &&
        pref.DesktopFrame.Stretch && pref.PlayerFrame.Stretch && pref.SeekColor==TimelineColor.Auto,
        "New installations use conservative media defaults");
    var oldView=JsonSerializer.Deserialize<AppSettings>("""{"UiScale":1,"GeometryLocked":true,"LimitGrowth":true,"CoverSize":52}""")!;
    oldView.NormalizeView();
    Check(oldView.UiScale==1 && oldView.PlayerFrame.Locked && oldView.DesktopFrame.Locked &&
        oldView.DesktopFrame.Rule(true)==AxisRule.Maximum && oldView.Cover(SurfaceMode.Mini)==52,"Legacy lock, cap and explicit scale");
    oldView.PlayerFrame.Locked=false;
    oldView.PlayerFrame.Width=AxisRule.Minimum;
    oldView.PlayerFrame.FullWidths["screen 2"]=383;
    oldView.DesktopFrame.Height=AxisRule.Exact;
    var migrated=JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(oldView))!;
    migrated.NormalizeView();
    Check(!migrated.PlayerFrame.Locked && migrated.DesktopFrame.Locked && migrated.PlayerFrame.Rule(true)==AxisRule.Minimum &&
          migrated.PlayerFrame.Rule(true,true)==AxisRule.Free && migrated.DesktopFrame.FullWidths.Count==0 &&
          migrated.PlayerFrame.FullWidths["screen 2"]==383 && migrated.DesktopFrame.Rule(false)==AxisRule.Exact,"Independent frame state");
    foreach(var rule in Enum.GetValues<AxisRule>())
    foreach(int available in new[]{100,350,500,1900})
    foreach(int cur in new[]{90,265,400,1500})
    {
        int target=rule switch{AxisRule.Free=>cur,AxisRule.Minimum=>Math.Max(400,cur),AxisRule.Maximum=>Math.Min(400,cur),_=>400};
        Check(FrameOptions.Bound(rule,cur,400,220,available)==Math.Min(available,Math.Max(220,target)),"Constrain single axis");
    }
    foreach(bool desktopLock in new[]{true,false})
    foreach(bool playerLock in new[]{true,false})
    {
        pref.DesktopFrame.Locked=desktopLock;
        pref.PlayerFrame.Locked=playerLock;
        pref.UnifiedScale=true;
        Check(pref.MayScale(SurfaceMode.Main)==(!desktopLock && !playerLock) &&
            !pref.MayScale(SurfaceMode.Tray) && !pref.MayScale(SurfaceMode.Mini),"Common scale must respect either lock");
        pref.UnifiedScale=false;
        Check(pref.MayScale(SurfaceMode.Main)!=desktopLock && pref.MayScale(SurfaceMode.Tray) &&
            pref.MayScale(SurfaceMode.Mini)!=playerLock,"Without a shared scale each lock protects only its mode");
    }
    pref.TrayCover=999;pref.MainCover=4;
    Check(pref.MainCover==32 && pref.TrayCover==72 && pref.CoverSize==60,"Cover sizes are independent");
    foreach(var surface in Enum.GetValues<SurfaceMode>())
    {
        bool mini=surface==SurfaceMode.Mini;
        Check(pref.WideSeek(surface) && pref.Glass(surface).Controls==90,"Surface defaults");
        pref.SetWideSeek(surface,false);
        double side=ViewPolicy.Height(mini,true,false,true,true,true,pref,surface);
        pref.SetWideSeek(surface,true);
        double full=ViewPolicy.Height(mini,true,false,true,true,true,pref,surface);
        Check(full==Math.Max(mini?48:52,pref.Cover(surface))+18 && side==Math.Max(mini?66:70,pref.Cover(surface)),"No cover and timeline collision");
    }
    pref.LogErrors=true;pref.LaunchOnLogin=true;pref.HiddenApps.Add("example");
    pref.DesktopFrame.Locked=true;
    pref.Reset(false);
    Check(pref.HiddenApps.Single()=="example" && pref.LaunchOnLogin==true && !pref.LogErrors &&
        !pref.DesktopFrame.Locked && pref.TrayCover==60 && pref.UiScale==1.2,"Keep library on preferences reset");
    pref.Reset(true);
    Check(pref.LaunchOnLogin==false && pref.HiddenApps.Count==0,"Full reset");
    int Pick(int current,int last,int pin,int started,int playing,int paused)=>PlaybackPolicy.Select(2,current,last,pin,started,i=>i==playing,i=>i==paused);
    Check(Pick(0,1,-1,-1,-1,1)==1,"Keep the paused Edge session even if Windows selects stopped Chrome");
    Check(Pick(1,0,-1,-1,-1,0)==0,"Keep the paused Chrome session");
    Check(Pick(0,0,-1,1,1,0)==1,"A newly playing source takes priority");
    Check(Pick(0,0,0,1,1,0)==0 && Pick(0,1,3,-1,0,2)==0,"Explicit source and disappearing pin");
    Check(PlaybackPolicy.Select(0,-1,-1,-1,-1,_=>false,_=>false)==-1,"No media");
    Check(PlaybackPolicy.Rewind(true,false,.12,120) && !PlaybackPolicy.Rewind(false,false,.1,120) &&
        !PlaybackPolicy.Rewind(true,true,.02,120) && !PlaybackPolicy.Rewind(true,false,2,120) &&
        !PlaybackPolicy.Rewind(true,false,0,0),"Rewind only near the end of playing seekable media");
    Check(Find(strip,"FallbackLogo").Attribute("Width")?.Value=="16" && Find(strip,"FallbackLogo").Attribute("Height")?.Value=="16",
        "Icon stays at mixer size");
    foreach(var (xml,id) in new[]{(main,"MainMicPercentText"),(tray,"TrayMicPercentText")})
        Check(xml.Descendants().Any(el=>el.Attribute("Text")?.Value=="{Binding ElementName="+id+", Path=Text}"),"Inline mic value bound to actual volume");
    string folder=Path.Combine(Path.GetTempPath(),"AudioSwitch-check-"+Guid.NewGuid().ToString("N"));
    try
    {
        var log=new ErrorJournal(folder);
        log.Configure(false,false);log.Write("Disabled",null);log.Close();
        Check(!Directory.Exists(folder),"Disabled diagnostics must not touch the disk");
        log.Configure(true,false);
        log.Source("Chrome.secret");log.Step("Optional detail");log.Write("Test",new Exception("Private path https://example.invalid"));
        var report=log.Read().Single();
        Check(report.Contains("chrome") && !report.Contains("secret") && !report.Contains("Private") &&
            !report.Contains("Optional detail") && !report.Contains("https"),"No sensitive values in reports");
        log.Configure(true,true);
        log.Step("Play");log.Write("Test two",null);
        Check(log.Read().First().Contains("Play"),"Opt-in details");
        log.Write("Fatal test",null,fatal:true);log.Close();
        log=new ErrorJournal(folder);log.Configure(true,false);
        Check(log.PreviousExit && log.Read()[0].Contains("Previous process"),"Flag unclean exit");
        for(int n=0;n<280;n++)log.Write("Rotation "+n+new string('x',22000),null);
        var disk=Directory.GetFiles(folder,"*.log");
        Check(disk.Length==2 && disk.Sum(file=>new FileInfo(file).Length)<=5242880,"Bounded log rotation");
        log.Clear();log.Close();
        Check(Directory.GetFiles(folder).Length==0,"Clear journal and remove clean shutdown marker");
    }
    finally{if(Directory.Exists(folder))Directory.Delete(folder,true);}
}
{
    var player=new AppSettings();
    Check(player.AllowSeekRepeat && !player.LargeTransport && player.MixerSelectors && player.TraySelectors,
        "Repeat availability and mixer controls");
    Check(!JsonSerializer.Deserialize<AppSettings>("""{"AllowSeekRepeat":false}""")!.AllowSeekRepeat,
        "Respect an explicit repeat opt-out");
    foreach(var place in Enum.GetValues<PlayerPlace>())
    {
        var profile=player.Layout(place);
        Check(profile.Above && !profile.OneLine && !profile.Hidden,"Default two-line title above playback buttons");
        profile.Hidden=true;
        Check(Enum.GetValues<PlayerPlace>().All(other=>player.PlayerVisible(other)==(place!=other)),"Separate player visibility");
        profile.Hidden=false;
        foreach(bool top in new[]{false,true})
        foreach(bool inline in new[]{false,true})
        {
            profile.Above=top;profile.OneLine=inline;
            var restored=JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(player))!;
            Check(restored.Layout(place).OneLine==inline && restored.Layout(place).Above==top,"Independent artist and placement choices");
            foreach(bool mini in new[]{true,false})
            foreach(bool large in new[]{true,false})
            {
                double h=PlayerMetrics.Row(mini,top,inline,large);
                Check(h>=(inline?16:32)+(top?PlayerMetrics.Controls(mini,large):0),"Control and text height");
            }
        }
    }
    player.MediaCommands=false;
    Check(Enum.GetValues<PlayerPlace>().All(p=>!player.PlayerVisible(p)),"Global media switch overrides each specific choice");
    foreach(var width in Enum.GetValues<PlayerWidthPreset>())
    {
        player.MiniWidthPreset=width;
        Check(player.MiniInnerWidth==(width==PlayerWidthPreset.Compact?248:width==PlayerWidthPreset.Medium?300:350),
            "Presets never go below the original player width");
    }
    Check(EndpointName.Split("Speakers (Realtek(R) Audio)")==("Speakers","Realtek(R) Audio"),"Nested provider");
    Check(EndpointName.Split("Динамики (Realtek® Audio)")==("Динамики","Realtek® Audio"),"Unicode registration mark");
    Check(EndpointName.Split("Speakers – Realtek® Audio")==("Speakers","Realtek® Audio"),"Provider without parentheses");
    Check(EndpointName.Split("Realtek® Audio")==("Realtek® Audio",""),"Preserve a standalone name");
    Check(EndpointName.Split("USB (2) (DAC (USB))")==("USB (2)","DAC (USB)"),"Keep the endpoint suffix");
    Check(MediaIdentity.Matches("msedge","Microsoft.MicrosoftEdge.Stable_8wekyb3d8bbwe!App") &&
          MediaIdentity.Matches("msedge","MSEdge") && MediaIdentity.Matches("chrome","Google.Chrome") &&
          MediaIdentity.Matches("spotify","SpotifyAB.SpotifyMusic_123!Spotify"),"Browser and desktop media IDs");
    Check(!MediaIdentity.Matches("chrome","chromedriver.exe") && !MediaIdentity.Matches("msedge","chrome") &&
          !MediaIdentity.Matches("chrome",""),"Never invent a player for the wrong process");
    var firstLoop=new TrackLoop();var secondLoop=new TrackLoop();
    Check(firstLoop.Matches("First","","",0) && secondLoop.Matches("Second","User B","",0),"Two tracks start independently");
    Check(firstLoop.Matches("First","User A","album",1) && firstLoop.Matches("","","",0),"Late metadata or cover changes");
    Check(!firstLoop.Matches("Third","User A","album",2) && secondLoop.Matches("Second","User B","",0),"Changing one song does not stop the other");
    firstLoop.Seeking=true;
    Check(!firstLoop.Ready(2000) && secondLoop.Ready(2000),"Concurrent loop guard isolated per session");
    firstLoop.Seeking=false;firstLoop.LastSeek=2000;
    Check(!firstLoop.Ready(2100) && firstLoop.Ready(3300),"Throttle repeated seeks");
    Check(!TrackLoop.NeedManager(false,0,0) && TrackLoop.NeedManager(false,1,0) && TrackLoop.NeedManager(false,0,1) &&
        TrackLoop.NeedManager(false,0,2) && TrackLoop.NeedManager(true,0,0),"Closing all windows keeps active repeats only");
    string trayActions=File.ReadAllText("TrayCommands.cs");
    int middleStart=trayActions.IndexOf("private void OnTrayMiddleClick()",StringComparison.Ordinal);
    string click=trayActions[middleStart..trayActions.IndexOf("private void CloseQuickMenu",middleStart,StringComparison.Ordinal)];
    Check(click.Contains("ShowMainWindow()") && !click.Contains("MiniToggle_Click"),"Restore the active desktop mode with middle-click");
    foreach(var doc in new[]{main,tray})
    {
        Check(doc.Descendants().Count(e=>e.Name.LocalName=="MixerPlayers")==2,"Active and hidden app templates");
        Check(doc.Descendants().Single(e=>e.Name.LocalName=="HolidayTrim").Attribute("IsHitTestVisible")?.Value=="False",
            "Decorations do not intercept the pointer");
    }
}
// Assert every volume boundary and the physical progression of the ten lights.
{
    byte[] TreeFrame(int volume,int size,bool dot=false)=>IconPixels.Render(IconKind.Tree,size,volume,false,
        0x61ddb0,0xf5fff9,dot,0xff9da6);
    (int x,int y)[] points=[(13,48),(24,51),(36,49),(47,46),(20,34),(32,37),(43,34),(26,22),(37,22),(32,7)];
    for(int step=1;step<=10;step++)
    {
        int percent=10*step;
        Check(IconPixels.TreeStage(percent-9,false)==step && IconPixels.TreeStage(percent,false)==step
            && IconPixels.TreeStage(percent,true)==0,"Tree step boundaries");
        var frame=TreeFrame(percent,64);
        for(int j=0;j<points.Length;j++)
        {
            var (px,py)=points[j];
            int r=frame[4*(py*64+px)+2];
            Check((r>145)==(j<step),"Tree lights rise from the base to the star");
        }
        foreach(int pixels in new[]{16,32})
        foreach(bool dot in new[]{true,false})
            Check(!TreeFrame(percent,pixels,dot).SequenceEqual(TreeFrame(percent-10,pixels,dot)),
                "Every tree level is distinct with and without the microphone indicator");
    }
}
ReleaseChecks.Run(Check);
MediaSession.CheckPresence(Check);
MediaSession.CheckWheel(Check);
MediaSession.CheckRepeat(Check);
Console.WriteLine($"{total} checks passed");

sealed class Probe(Action<VolumeTarget,int> write,Action release) : VolumeQueue.IWriter
{
    public void Write(VolumeTarget key,int value) => write(key,value);
    public void Dispose() => release();
}
