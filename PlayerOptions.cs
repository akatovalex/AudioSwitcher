namespace AudioSwitch;

public enum PlayerPlace { Mixer, Audio, Mini, TrayMixer, TrayAudio, TrayMini, Apps, TrayApps }
public enum PlayerWidthPreset { Compact, Medium, Tray }

public sealed class PlayerLayout
{
    public bool Hidden {get;set;}
    public bool Above {get;set;}=true;
    public bool OneLine {get;set;}
}

public sealed partial class AppSettings
{
    public Dictionary<PlayerPlace,PlayerLayout> PlayerLayouts {get;set;}=new();
    public bool LargeTransport {get;set;}
    public bool HideProvider {get;set;}
    public bool MixerSelectors {get;set;}=true;
    public bool TraySelectors {get;set;}=true;
    public PlayerWidthPreset MiniWidthPreset {get;set;}
    internal double MiniInnerWidth=>MiniWidthPreset switch { PlayerWidthPreset.Tray=>350, PlayerWidthPreset.Medium=>300, _=>248 };
    internal PlayerLayout Layout(PlayerPlace place)
    {
        if(!PlayerLayouts.TryGetValue(place,out var profile) || profile==null)
        {
            bool mini=place is PlayerPlace.Mini or PlayerPlace.TrayMini;
            profile=new PlayerLayout { Above=!mini || MiniTitleAbove };
            PlayerLayouts[place]=profile;
        }
        return profile;
    }
    internal bool PlayerVisible(PlayerPlace place)=>MediaCommands && !Layout(place).Hidden;
    internal void NormalizePlayers()
    {
        PlayerLayouts??=new();
        foreach(var key in PlayerLayouts.Keys.Where(k=>!Enum.IsDefined(k) || PlayerLayouts[k]==null).ToArray())
            PlayerLayouts.Remove(key);
        if(!Enum.IsDefined(MiniWidthPreset)) MiniWidthPreset=default;
    }
}

// Browser audio endpoints use executable names. Media sessions expose application IDs.
internal static class MediaIdentity
{
    internal static string Key(string id)
    {
        var value=id.Trim().Replace('\\','/').Split('/').Last().ToLowerInvariant();
        if(value.EndsWith(".exe"))value=value[..^4];
        var parts=value.Split(['.', '_','!','-',' '],StringSplitOptions.RemoveEmptyEntries);
        if(parts.Contains("msedge") || parts.Contains("microsoftedge"))return "msedge";
        foreach(var known in new[]{"chrome","firefox","spotify","musicbee","opera","brave","vlc","aimp","foobar2000","yandex","wmplayer"})
            if(parts.Contains(known) || parts.Contains(known+"music"))return known;
        if(value.Contains('!'))return value.Split('!')[0].Split('_')[0].Split('.').Last();
        return value;
    }
    internal static bool Matches(string application,string id)
    {
        string key=Key(id);
        return key.Length>0 && string.Equals(key,application,StringComparison.OrdinalIgnoreCase);
    }
}

internal static class EndpointName
{
    // Walk the final group backwards so parentheses inside the provider stay intact.
    internal static (string Title,string Provider) Split(string full)
    {
        full=full.Trim();
        if(full.EndsWith(')'))
        {
            int depth=0;
            for(int i=full.Length-1;i>0;i--)
            {
                if(full[i]==')')depth++;
                if(full[i]!='(' || --depth!=0)continue;
                var title=full[..i].TrimEnd();
                var provider=full[(i+1)..^1].Trim();
                if(title.Length>0 && provider.Length>0 && provider is not ("R" or "TM"))return (title,provider);
                break;
            }
        }
        int pos=full.LastIndexOf("Realtek",StringComparison.OrdinalIgnoreCase);
        if(pos>0 && (char.IsWhiteSpace(full[pos-1]) || full[pos-1] is '-' or '·') &&
            full[pos..].EndsWith("Audio",StringComparison.OrdinalIgnoreCase))
        {
            var title=full[..pos].TrimEnd(' ','-','·','–','—');
            if(title.Length>0)return (title,full[pos..]);
        }
        return (full,"");
    }
}

internal static class PlayerMetrics
{
    internal static double Controls(bool mini,bool large)=>large?38:mini?29:33;
    internal static double Caption(bool mini,bool single)=>single?(mini?19:19):34;
    internal static double Row(bool mini,bool top,bool single,bool large)=>top?
        Caption(mini,single)+Controls(mini,large):Math.Max(large?40:0,mini?(single?34:38):42);
}

internal sealed class TrackLoop
{
    private (string Title,string Artist,string Album,int Number)? _track;
    internal int Read {get;set;}
    internal bool Checking {get;set;}
    internal bool Seeking {get;set;}
    internal long LastSeek {get;set;}=-2000;
    internal bool Matches(string title,string artist,string album,int number)
    {
        if(title.Length==0 && artist.Length==0)return true;
        if(_track is {} saved)
        {
            // Some players fill missing fields later or change artwork on pause.
            if(Different(saved.Title,title) || Different(saved.Artist,artist) || Different(saved.Album,album) ||
                saved.Number>0 && number>0 && saved.Number!=number)return false;
            _track=(Use(saved.Title,title),Use(saved.Artist,artist),Use(saved.Album,album),number==0?saved.Number:number);
        }
        else _track=(title,artist,album,number);
        return true;
        static string Use(string old,string value)=>value.Length==0?old:value;
        static bool Different(string old,string value)=>old.Length>0 && value.Length>0 && old!=value;
    }
    internal bool Ready(long now)=>!Checking && !Seeking && now-LastSeek>=1300;
    internal static bool NeedManager(bool views,int pending,int active)=>views || pending>0 || active>0;
}
