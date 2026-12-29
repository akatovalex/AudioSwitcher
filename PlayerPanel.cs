using System.Windows;

namespace AudioSwitch;

public partial class MainWindow
{
    private int _miniPlace;
    private int _tabPlace;
    private static string HidePlayerLabel=>L("Hide media player","Скрыть плеер медиа");
    private static string InlineArtistLabel=>L("Artist on the title line","Исполнитель в строке названия");
    private static string HideRowPlayersLabel=>L("Hide players under all apps","Скрыть плееры под всеми приложениями");
    private static string SelectorLabel=>L("Device pickers in Mixer","Выбор устройств в микшере");
    private static string ProviderLabel=>L("Hide provider by volume controls","Скрывать поставщика у громкости устройства");
    private void EditLayout(PlayerPlace place)
    {
        var (surface,index)=PlayerCategories.Locate(place);
        _editSurface=surface;
        if(surface==SurfaceMode.Mini) _miniPlace=index;
        else _tabPlace=index;
    }

    private void BuildPlayers()
    {
        PlaceScope.Children.Clear();
        bool mini=_editSurface==SurfaceMode.Mini;
        string section=_editSurface switch
        {
            SurfaceMode.Tray=>Loc.Instance.TrayTab,
            SurfaceMode.Mini=>Loc.Instance.MiniOpen,
            _=>Loc.Instance.MainScale
        };
        LayoutHeading.Text=Loc.Instance.LayoutGroup+" · "+section;
        var labels=mini ? L("In window|In tray","В окне|В трее") : L("Mixer|Audio|Apps","Микшер|Аудио|Приложения");
        var places=PlayerCategories.Places(_editSurface);
        int index=mini?_miniPlace:_tabPlace;
        Pills(PlaceScope,Loc.Instance.LayoutGroup,labels.Split('|'),index,i=>{
            if(mini) _miniPlace=i;
            else _tabPlace=i;
            ShowPlayerLayout(places[i]);
        },PlaceScope.Name);
        ShowPlayerLayout(places[index]);
    }

    private void ShowPlayerLayout(PlayerPlace place)
    {
        var area=PlayerLayoutsPanel;
        area.Children.Clear();
        var profile=_settings.PreviewLayout(place);
        bool apps=place is PlayerPlace.Apps or PlayerPlace.TrayApps;
        Switch(area,apps?HideRowPlayersLabel:HidePlayerLabel,profile.Hidden,v=>_settings.Layout(place).Hidden=v);
        Switch(area,Loc.Instance.TitleAboveControls,profile.Above,v=>_settings.Layout(place).Above=v,baseline:true);
        Switch(area,InlineArtistLabel,profile.OneLine,v=>_settings.Layout(place).OneLine=v);
        if(apps)area.Children.Add(Caption(L("Only apps with a matching Windows media session show a player.",
            "Плеер появится под приложением, если Windows передаёт его медиасессию."),true));
        if(!_settings.MediaCommands)area.Children.Add(Caption(L("Playback controls are disabled for every view.",
            "Управление медиа отключено для всех режимов."),true));
    }
    private Choice MiniWidthChoice()=>new(L("Mini player width","Ширина мини-плеера"),
        L("Compact|Medium|Like tray","Обычная|Средняя|Как в трее").Split('|'),(int)_settings.MiniWidthPreset,
        i=>{
            _settings.MiniWidthPreset=(PlayerWidthPreset)i;
            _settings.PlayerWidth=0;
            if(_settings.MiniDisplay is {} display)display.TileWidth=display.TileHeight=0;
            if(_miniActive && !IsWide && WindowState==WindowState.Normal)
            {
                _applyingScale=true;
                try{Width=PreferredWidth;}
                finally{_applyingScale=false;}
                RestoreModePosition();
            }
        },!_settings.PlayerFrame.Locked);
}
