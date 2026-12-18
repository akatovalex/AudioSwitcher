namespace AudioSwitch;

internal readonly record struct VolumeTarget(string? EndpointId, uint ProcessId, bool SystemSounds);

// Keep only the newest pending value for each independent endpoint or application.
internal sealed class VolumeQueue(Func<VolumeQueue.IWriter> create) : IDisposable
{
    internal interface IWriter : IDisposable
    {
        void Write(VolumeTarget target, int percent);
    }

    private readonly Dictionary<VolumeTarget, int> _pending = new();
    private bool _closed, _writing;
    private Task? _worker;

    public bool HasWork { get { lock (_pending) return _writing || _pending.Count > 0; } }

    internal void Post(VolumeTarget target, int percent)
    {
        lock (_pending)
        {
            if (_closed) return;
            _pending[target] = Math.Clamp(percent, 0, 100);
            _worker ??= Task.Run(Drain);
            Monitor.Pulse(_pending);
        }
    }

    private void Drain()
    {
        IWriter? writer = null;
        try
        {
            while (true)
            {
                KeyValuePair<VolumeTarget, int> next;
                lock (_pending)
                {
                    _writing = false;
                    if (!_closed && _pending.Count == 0) Monitor.Wait(_pending, 180);
                    if (_pending.Count == 0) return;
                    next = _pending.First();
                    _pending.Remove(next.Key);
                    _writing = true;
                }
                try
                {
                    writer ??= create();
                    writer.Write(next.Key, next.Value);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Trace.TraceWarning(ex.Message);
                    writer?.Dispose();
                    writer = null;
                }
            }
        }
        finally
        {
            writer?.Dispose();
            lock (_pending)
            {
                _writing = false;
                // A new value may arrive while the previous writer is being disposed.
                _worker = _pending.Count == 0 ? null : Task.Run(Drain);
            }
        }
    }

    public void Dispose()
    {
        Task? worker;
        lock (_pending)
        {
            _closed = true;
            worker = _worker;
            Monitor.Pulse(_pending);
        }
        worker?.Wait(500);
    }
}
