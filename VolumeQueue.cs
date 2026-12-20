namespace AudioSwitch;

internal readonly record struct VolumeTarget(string? EndpointId, uint ProcessId, bool SystemSounds, string? MediaSource=null);

// Keep only the newest pending value for each independent endpoint or application.
internal sealed class VolumeQueue(Func<VolumeQueue.IWriter> create) : IDisposable
{
    internal interface IWriter : IDisposable
    {
        void Write(VolumeTarget target, int percent);
    }

    private readonly Dictionary<VolumeTarget, int> _pending = new();
    private readonly Queue<VolumeTarget> _order = new();
    private bool _closed, _writing, _retiring;
    private Task? _worker;

    public bool HasWork { get { lock (_pending) return _writing || _retiring || _pending.Count > 0; } }

    // Writer retirement is resource cleanup, not a pending change to system volume.
    public bool HasPendingWrites { get { lock (_pending) return _writing || _pending.Count > 0; } }

    internal void Post(VolumeTarget target, int percent)
    {
        lock (_pending)
        {
            if (_closed) return;
            if (!_pending.ContainsKey(target)) _order.Enqueue(target);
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
                    if (!_closed && _pending.Count == 0)
                    {
                        long deadline = Environment.TickCount64 + 180;
                        while (!_closed && _pending.Count == 0)
                        {
                            int remaining = (int)Math.Max(0, deadline - Environment.TickCount64);
                            if (remaining == 0) break;
                            Monitor.Wait(_pending, remaining);
                        }
                    }
                    if (_pending.Count == 0) { _retiring = true; return; }
                    var target = _order.Dequeue();
                    next = new(target, _pending[target]);
                    _pending.Remove(target);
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
                    ReleaseWriter(ref writer);
                }
            }
        }
        finally
        {
            ReleaseWriter(ref writer);
            lock (_pending)
            {
                _writing = false;
                _retiring = false;
                // A new value may arrive while the previous writer is being disposed.
                _worker = _pending.Count == 0 ? null : Task.Run(Drain);
            }
        }
    }

    private static void ReleaseWriter(ref IWriter? writer)
    {
        var previous = writer;
        writer = null;
        try { previous?.Dispose(); }
        catch (Exception ex) { System.Diagnostics.Trace.TraceWarning(ex.Message); }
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
        // A retiring worker can hand off pending values to a successor. Wait for
        // the entire chain, not just the task observed when closing began.
        long deadline = Environment.TickCount64 + 500;
        while (worker != null)
        {
            int remaining = (int)Math.Max(0, deadline - Environment.TickCount64);
            if (!worker.Wait(remaining)) break;
            lock (_pending) worker = _worker;
        }
    }
}
