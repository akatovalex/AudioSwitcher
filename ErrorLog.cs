using System.Diagnostics;
using System.IO;
using System.Text;

namespace AudioSwitch;

internal sealed class ErrorJournal
{
    private const int Limit=5*1024*1024/2;
    private readonly object _gate=new();
    private readonly Queue<string> _recent=new();
    private readonly string _log,_old,_marker;
    internal string Folder {get;}
    internal bool PreviousExit {get;private set;}
    private bool _enabled,_detail,_fatal;
    private string _source="None",_lastKey="";
    private long _last;
    internal ErrorJournal(string folder)
    {
        Folder=folder;
        _log=Path.Combine(folder,"errors.log");
        _old=Path.Combine(folder,"previous.log");
        _marker=Path.Combine(folder,"running");
    }
    internal void Configure(bool enabled,bool detail)
    {
        lock(_gate)
        {
            if(detail!=_detail || !enabled)_recent.Clear();
            _detail=detail;
            if(enabled==_enabled)return;
            _enabled=enabled;
            try
            {
                if(!enabled){File.Delete(_marker);_source="None";return;}
                Directory.CreateDirectory(Folder);
                PreviousExit=File.Exists(_marker);
                File.WriteAllText(_marker,"1");
                if(PreviousExit)Write("Previous process did not finish normal shutdown",null);
            }
            catch(Exception){}
        }
    }
    internal void Close()
    {
        lock(_gate)
        {
            if(_enabled && !_fatal)try{File.Delete(_marker);}catch(Exception){}
            _enabled=false;
        }
    }
    // Never include a raw media session ID or an executable path in a report.
    internal static string Product(string? id)
    {
        var key=id?.ToLowerInvariant()??"";
        foreach(var app in new[]{"chrome","msedge","firefox","spotify","yandex","vlc","musicbee","foobar2000","aimp","brave","opera","wmplayer"})
            if(key.Contains(app))return app=="msedge"?"Edge":app;
        return key.Length==0?"None":"Other";
    }
    internal void Source(string? id){lock(_gate)if(_enabled)_source=Product(id);}
    internal void Step(string action)
    {
        lock(_gate)
        {
            if(!_enabled || !_detail)return;
            while(_recent.Count>=24)_recent.Dequeue();
            _recent.Enqueue(DateTime.Now.ToString("HH:mm:ss")+" "+action+" ("+_source+")");
        }
    }
    private static string Reason(Exception ex)=>ex switch
    {
        UnauthorizedAccessException=>"Access denied",ObjectDisposedException=>"Resource disposed",
        InvalidOperationException=>"Invalid state",System.Runtime.InteropServices.COMException=>"Windows component error",
        IOException=>"File or stream operation failed",ArgumentException=>"Invalid argument",
        NullReferenceException=>"Missing object reference",_=>"Operation failed"
    };
    internal void Write(string operation,Exception? error,int? result=null,bool fatal=false)
    {
        lock(_gate)
        {
            if(!_enabled)return;
            try
            {
                _fatal|=fatal;
                var code=result??error?.HResult??0;
                var key=operation+code+_source;
                long now=Environment.TickCount64;
                if(!fatal && key==_lastKey && now-_last<5000)return;
                _lastKey=key;_last=now;
                var b=new StringBuilder();
                b.AppendLine($"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz} | {(fatal?"Fatal":"Error")} | {operation}");
                b.AppendLine($"AudioSwitch {typeof(ErrorJournal).Assembly.GetName().Version} | OS {Environment.OSVersion.Version} | Media {_source} | 0x{code:X8}");
                for(int i=0;error!=null && i<3;i++,error=error.InnerException)
                {
                    b.AppendLine(error.GetType().Name+" - "+Reason(error));
                    foreach(var f in new StackTrace(error,false).GetFrames().Take(_detail?45:16))
                        if(f.GetMethod() is {} m)b.AppendLine("  "+m.DeclaringType?.FullName+"."+m.Name);
                }
                foreach(var step in _recent)b.AppendLine(step);
                var entry=b.ToString();
                if(entry.Length>24000)entry=entry[..24000];
                entry=entry.Replace("\r","").Replace("\n","\t").TrimEnd()+"\n";
                Directory.CreateDirectory(Folder);
                if(File.Exists(_log) && new FileInfo(_log).Length+Encoding.UTF8.GetByteCount(entry)>Limit)
                    File.Move(_log,_old,true);
                File.AppendAllText(_log,entry,new UTF8Encoding(false));
            }
            catch(Exception){ /* Logging must not trigger another failure. */ }
        }
    }
    internal string[] Read()
    {
        lock(_gate)
        {
            var items=new List<string>();
            foreach(var file in new[]{_old,_log})
                if(File.Exists(file)&&new FileInfo(file).Length<=Limit)
                    items.AddRange(File.ReadLines(file).Where(x=>x.Length>0).Select(x=>x.Replace("\t",Environment.NewLine)));
            items.Reverse();PreviousExit=false;
            return items.ToArray();
        }
    }
    internal void Clear()
    {
        lock(_gate)
        {
            File.Delete(_old);File.Delete(_log);
            _recent.Clear();_lastKey="";PreviousExit=false;
        }
    }
}
internal static class Diagnostics
{
    internal static readonly ErrorJournal Log=new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AudioSwitch","Logs"));
}
