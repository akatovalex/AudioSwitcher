using Session=Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using Status=Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace AudioSwitch;

internal sealed partial class MediaSession
{
    // Use exact Windows sessions, never shared application IDs or browser names.
    // This set only holds keys already owned by the session manager.
    private readonly HashSet<Session> _knownTracks=new();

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
