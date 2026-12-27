namespace MacroZ.Core.Storage;

/// <summary>Sık değişiklikleri tek bir disk yazımında birleştirir.</summary>
public sealed class DebouncedSaver : IDisposable
{
    private readonly Action _save;
    private readonly TimeSpan _delay;
    private readonly Timer _timer;
    private readonly Lock _saveGate = new();
    private int _dirty;

    /// <summary>Yazma başarısız olunca tetiklenir; veri kirli kalır ve sonraki değişiklikte yeniden denenir.</summary>
    public event Action<Exception>? Failed;

    public DebouncedSaver(Action save, TimeSpan delay)
    {
        _save = save;
        _delay = delay;
        _timer = new Timer(_ => Flush());
    }

    public void MarkDirty()
    {
        Volatile.Write(ref _dirty, 1);
        try { _timer.Change(_delay, Timeout.InfiniteTimeSpan); }
        catch (ObjectDisposedException) { }
    }

    /// <returns>Bekleyen değişiklik kalmadıysa <c>true</c>.</returns>
    public bool Flush()
    {
        lock (_saveGate)
        {
            if (Interlocked.Exchange(ref _dirty, 0) == 0) return true;
            try
            {
                _save();
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Volatile.Write(ref _dirty, 1);
                Failed?.Invoke(ex);
                return false;
            }
        }
    }

    public void Dispose()
    {
        _timer.Dispose();
        Flush();
    }
}
