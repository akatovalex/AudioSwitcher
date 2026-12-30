using Session=Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using Status=Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace AudioSwitch;

internal sealed partial class MediaSession
{
    // Use exact Windows sessions, never shared application IDs or browser names.
    // This set only holds keys already owned by the session manager.
    private readonly HashSet<Session> _knownTracks=new();

    private Session? _pin;
    private string _remembered="",_pinnedId="";
    internal bool Pinned=>_pin!=null;
    private void PinSource(Session? choice)
    {
        _pin=choice;
        _pinnedId=Id(choice);
        _remembered="";
        Diagnostics.Log.Step(choice==null?"Source automatic":"Source pinned");
    }

    // Both input paths use the same ordered rows. Null is the selectable
    // Automatic row, independent of which session is currently playing.
    private List<Session?> SourceChoices()
    {
        var rows=new List<Session?>(_available.Count+1){null};
        foreach(var (session,state) in _available)
            if(state!=Status.Closed)rows.Add(session);
        return rows;
    }

    private bool MoveSourceSelection(int steps)
    {
        if(steps==0)return false;
        var rows=SourceChoices();
        int index=Math.Max(0,rows.IndexOf(_pin));
        int next=(int)Math.Clamp((long)index+steps,0,rows.Count-1);
        if(rows[next]==_pin)return false;
        PinSource(rows[next]);
        return true;
    }

    private bool ObserveTrack(Session session,Status? status,string title="",string artist="",bool cover=false)
    {
        if (status==Status.Closed || !_available.ContainsKey(session))
        {
            _knownTracks.Remove(session);
            return false;
        }
        if (!HasMedia(status,title,artist,cover,_knownTracks.Contains(session))) return false;
        _knownTracks.Add(session);
        return true;
    }

    // An already displayed track survives idle status changes. Do not resurrect an
    // unknown stopped session from stale metadata on first launch.
    internal static bool HasMedia(Status? status,string title,string artist,bool cover,bool known=false) => status switch
    {
        Status.Closed => false,
        Status.Stopped => known,
        Status.Playing or Status.Paused => true,
        _ => known || title.Length!=0 || artist.Length!=0 || cover
    };

    internal static bool KeepIdleMetadata(Status? status,string title,string artist,
        string previousTitle,string previousArtist,bool hasCover) =>
        status is not (Status.Playing or Status.Closed) && title.Length==0 && artist.Length==0 &&
        (previousTitle.Length!=0 || previousArtist.Length!=0 || hasCover);
}

// Positive Windows wheel deltas move toward the previous item.
// Precision devices can deliver a detent in several small packets.
internal sealed class MediaWheel
{
    private int _remainder;
    private long _last;

    internal int Take(int delta,long now)
    {
        if(delta==0)return 0;
        if(now-_last>800 || Math.Sign(delta)!=Math.Sign(_remainder))Reset();
        _last=now;
        long total=(long)_remainder+delta;
        _remainder=(int)(total%120);
        return -(int)(total/120);
    }
    internal void Reset()=>_remainder=0;
}
