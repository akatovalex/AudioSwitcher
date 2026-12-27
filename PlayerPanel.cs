using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace AudioSwitch;

public partial class MainWindow
{
    private bool _editTrayPlayer;
    private int _playerPage;
    private static string HidePlayerLabel=>L("Hide media player","Скрыть плеер медиа");
    private static string InlineArtistLabel=>L("Artist on the title line","Исполнитель в строке названия");
    private static string HideRowPlayersLabel=>L("Hide players under all apps","Скрыть плееры под всеми приложениями");
    private static string SelectorLabel=>L("Device pickers in Mixer","Выбор устройств в микшере");
    private static string ProviderLabel=>L("Hide device provider","Скрывать поставщика устройства");
    private static readonly PlayerPlace[][] PlayerGroups=[
        [PlayerPlace.Mixer,PlayerPlace.Audio,PlayerPlace.Mini,PlayerPlace.Apps],
        [PlayerPlace.TrayMixer,PlayerPlace.TrayAudio,PlayerPlace.TrayMini,PlayerPlace.TrayApps]
    ];
    private void EditLayout(PlayerPlace place)
    {
        _editTrayPlayer=PlayerGroups[1].Contains(place);
        _playerPage=Array.IndexOf(PlayerGroups[_editTrayPlayer?1:0],place);
        _playerPage=Math.Max(0,_playerPage);
    }
    private void BuildPlayers()
    {
        PlayerLayoutsPanel.Children.Clear();
        var area=PlayerLayoutsPanel;
        void Pick(string[] labels,int index,Action<int> select)
        {
            var row=new UniformGrid{Columns=labels.Length,Margin=new Thickness(0,2,0,4)};
            string group=Guid.NewGuid().ToString();
            for(int i=0;i<labels.Length;i++)
            {
                int n=i;
                var view=new Viewbox{StretchDirection=StretchDirection.DownOnly,Child=new TextBlock{Text=labels[i],FontSize=11}};
                var button=new RadioButton{GroupName=group,Content=view,ToolTip=labels[i],IsChecked=i==index,
                    Style=(Style)FindResource("TabPillStyle")};
                System.Windows.Automation.AutomationProperties.SetName(button,labels[i]);
                button.Click+=(_,_)=>{if(n!=index){select(n);BuildPlayers();}};
                row.Children.Add(button);
            }
            area.Children.Add(row);
        }
        area.Children.Add(Caption(L("Player layout","Расположение плеера")));
        Pick(L("Window|Tray","Окно|Трей").Split('|'),_editTrayPlayer?1:0,i=>_editTrayPlayer=i==1);
        Pick(L("Mixer|Audio|Mini|Apps","Микшер|Аудио|Мини|Приложения").Split('|'),_playerPage,i=>_playerPage=i);
        var profile=_settings.Layout(PlayerGroups[_editTrayPlayer?1:0][_playerPage]);
        Switch(area,_playerPage==3?HideRowPlayersLabel:HidePlayerLabel,profile.Hidden,v=>profile.Hidden=v);
        Switch(area,Loc.Instance.TitleAboveControls,profile.Above,v=>profile.Above=v,baseline:true);
        Switch(area,InlineArtistLabel,profile.OneLine,v=>profile.OneLine=v);
        if(_playerPage==3)area.Children.Add(Caption(L("Only apps with a matching Windows media session show a player.",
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
