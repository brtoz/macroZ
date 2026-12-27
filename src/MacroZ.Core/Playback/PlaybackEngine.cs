using System.Diagnostics;
using MacroZ.Core.Models;

namespace MacroZ.Core.Playback;

public enum PlaybackState
{
    /// <summary>Hiç çalışmadı veya kendi kendine tamamlandı.</summary>
    Idle,
    /// <summary>Başlatma gecikmesi sayılıyor.</summary>
    Starting,
    Running,
    Paused,
    /// <summary>Kullanıcı veya bir hata tarafından durduruldu.</summary>
    Stopped,
}

public sealed record PlaybackSnapshot(
    PlaybackState State, string Name, bool IsContinuous, long Count, TimeSpan Elapsed, string? Error)
{
    public bool IsActive => State is PlaybackState.Starting or PlaybackState.Running or PlaybackState.Paused;
}

/// <summary>
/// Planı kendi iş parçacığında çalıştırır. Durdurma ve duraklatma istekleri yalnızca bayrak koyup
/// bekleyen iş parçacığını uyandırır; bu yüzden her iş parçacığından (kısayol kancası dahil) engellemeden çağrılabilir.
/// </summary>
public sealed class PlaybackEngine(HeldInputGuard input, IPreciseWaiter waiter) : IDisposable
{
    /// <summary>Bekleme içermeyen art arda bu kadar olaydan sonra sisteme nefes aldırılır.</summary>
    private const int MaxBurst = 32;
    private const int ReleaseRetryMs = 250;

    /// <summary>
    /// Makro durduktan sonra bırakma olayının yeniden gönderildiği anlar. Alt+Tab basma ile bırakma arasına denk gelirse
    /// ya da oyun girişi kare başına bir kez okuyorsa ilk bırakma hedefe hiç ulaşmamış olabilir.
    /// </summary>
    private static readonly int[] ResendDelaysMs = [40, 80];
    private static readonly long MaxLagTicks = Stopwatch.Frequency / 50; // 20 ms

    private readonly Lock _gate = new();
    private Session? _session;
    private Session? _last;
    private PlaybackState _state = PlaybackState.Idle;
    private volatile bool _disposed;
    private int _settling;

    /// <summary>Durum değişince, değişikliği yapan iş parçacığında tetiklenir. Güncel durum <see cref="Snapshot"/>'tan okunmalıdır.</summary>
    public event Action? StateChanged;

    /// <summary>Bırakılan tuşların doğrulaması bitince tetiklenir.</summary>
    public event Action? Settled;

    /// <summary>Oynatma bitti ama tuşların bırakıldığı henüz doğrulanıyor.</summary>
    public bool IsSettling => Volatile.Read(ref _settling) > 0;

    public bool IsActive { get { lock (_gate) return _session is not null; } }

    public PlaybackSnapshot Snapshot
    {
        get
        {
            lock (_gate)
            {
                var s = _session ?? _last;
                return s is null
                    ? new(_state, "", false, 0, TimeSpan.Zero, null)
                    : new(_state, s.Plan.Name, s.Plan.Repeat.Mode == RepeatMode.Infinite,
                        Interlocked.Read(ref s.Count), s.GetElapsed(), s.Error);
            }
        }
    }

    /// <summary>Zaten bir oynatma varsa veya plan boşsa <c>false</c> döner; aynı anda tek örnek çalışır.</summary>
    public bool TryStart(PlaybackPlan plan)
    {
        if (plan.IsEmpty) return false;
        lock (_gate)
        {
            if (_disposed || _session is not null) return false;
            var session = new Session(plan);
            _session = _last = session;
            _state = plan.StartDelay > TimeSpan.Zero ? PlaybackState.Starting : PlaybackState.Running;
            session.Thread = new Thread(() => Run(session)) { IsBackground = true, Name = "MacroZ playback" };
            session.Thread.Start();
        }
        StateChanged?.Invoke();
        return true;
    }

    /// <summary>Engellemez. Motor en geç o an gönderilen tek olaydan sonra durur ve basılı tuşları bırakır.</summary>
    public void RequestStop()
    {
        lock (_gate)
        {
            if (_session is not { } s) return;
            s.CancelRequested = true;
            s.Wake.Set();
        }
    }

    public void TogglePause()
    {
        lock (_gate)
        {
            if (_session is not { } s || _state == PlaybackState.Starting) return;
            s.PauseRequested = !s.PauseRequested;
            s.Wake.Set();
        }
    }

    public bool StopAndWait(TimeSpan timeout)
    {
        Thread? thread;
        lock (_gate) thread = _session?.Thread;
        RequestStop();
        return thread is null || thread == Thread.CurrentThread || thread.Join(timeout);
    }

    public void Dispose()
    {
        lock (_gate) _disposed = true;
        StopAndWait(TimeSpan.FromSeconds(2));
        input.ReleaseAll();
        if (!input.HasUnconfirmed) return;
        Thread.Sleep(ResendDelaysMs[0]);
        input.ReleaseUnconfirmed();
    }

    private void Run(Session s)
    {
        try
        {
            s.InputSession = input.BeginSession();
            s.Deadline = Stopwatch.GetTimestamp();
            if (s.Plan.StartDelay > TimeSpan.Zero)
            {
                if (!Wait(s, s.Plan.StartDelay)) return;
                SetState(PlaybackState.Running);
            }

            s.Begin();
            Play(s);
        }
        catch (Exception ex)
        {
            s.Error = ex.Message;
        }
        finally
        {
            try { input.ReleaseAll(); }
            catch (Exception ex) { s.Error ??= ex.Message; }

            s.End();
            Interlocked.Increment(ref _settling);
            lock (_gate)
            {
                _session = null;
                _state = s.CancelRequested || s.Error is not null ? PlaybackState.Stopped : PlaybackState.Idle;
                s.Wake.Dispose();
            }
            StateChanged?.Invoke();
            ReleaseLeftovers(s.InputSession);
        }
    }

    /// <summary>
    /// Güvenli masaüstü (UAC, kilit ekranı) açıkken tuşlar bırakılamaz. Oynatma bitmiş olsa da giriş yeniden
    /// mümkün olana dek denenir; yeni bir oynatma başlarsa temizliği o devralır.
    /// </summary>
    private void ReleaseLeftovers(int inputSession)
    {
        try
        {
            if (input.HasUnconfirmed)
                foreach (var delay in ResendDelaysMs)
                {
                    Thread.Sleep(delay);
                    if (_disposed) return;
                    input.RetryRelease(inputSession, resend: true);
                }
            while (!_disposed && !input.RetryRelease(inputSession)) Thread.Sleep(ReleaseRetryMs);
        }
        finally
        {
            Interlocked.Decrement(ref _settling);
            Settled?.Invoke();
        }
    }

    private void Play(Session s)
    {
        var ops = s.Plan.Ops;
        var lastAction = LastActionIndex(ops);
        var loops = s.Plan.Repeat.Mode == RepeatMode.Count ? s.Plan.Repeat.Count : long.MaxValue;
        var burst = 0;

        for (long loop = 0; loop < loops; loop++)
        {
            // Son turda sondaki beklemenin anlamı yok; ör. 1 saat aralıklı tek tıklama hemen bitmeli.
            var end = loop == loops - 1 ? lastAction + 1 : ops.Count;
            for (var i = 0; i < end; i++)
            {
                var op = ops[i];
                if (op.Kind == OpKind.Wait)
                {
                    if (!Wait(s, TimeSpan.FromMilliseconds(op.A), ref burst)) return;
                    continue;
                }
                if (op.Kind == OpKind.Hold)
                {
                    if (!Hold(s, TimeSpan.FromMilliseconds(op.A), ref burst)) return;
                    continue;
                }

                if (++burst > MaxBurst)
                {
                    s.Deadline = Math.Max(s.Deadline, Stopwatch.GetTimestamp()); // geride kalsa bile gerçekten uyu
                    if (!Wait(s, TimeSpan.FromMilliseconds(1), ref burst)) return;
                    burst = 1;
                }
                if (!CanContinue(s)) return;
                Execute(op);
                if (op.Kind == OpKind.MouseMove) s.LastMove = (op.A, op.B);
                if (op.EndsStep) Interlocked.Increment(ref s.Count);
            }
        }

        // "Basılı tut, 5 sn bekle" ile biten makroda sondaki bekleme, tuşun basılı kalacağı süredir.
        for (var i = lastAction + 1; i < ops.Count && input.HasHeldInputs; i++)
            if (!Wait(s, TimeSpan.FromMilliseconds(ops[i].A), ref burst)) return;
    }

    /// <summary>Basma geciktiyse gecikmeyi basılı tutma süresinden değil, sonraki beklemeden düşer.</summary>
    private bool Hold(Session s, TimeSpan duration, ref int burst)
    {
        var late = Math.Max(0, Stopwatch.GetTimestamp() - s.Deadline);
        s.Deadline += late;
        var completed = Wait(s, duration, ref burst);
        s.Deadline -= late;
        return completed;
    }

    private static int LastActionIndex(IReadOnlyList<InputOp> ops)
    {
        for (var i = ops.Count - 1; i >= 0; i--)
            if (ops[i].Kind != OpKind.Wait) return i;
        return -1;
    }

    private void Execute(InputOp op)
    {
        switch (op.Kind)
        {
            case OpKind.KeyDown: input.Down(new(true, op.A)); break;
            case OpKind.KeyUp: input.Up(new(true, op.A)); break;
            case OpKind.MouseDown: input.Down(new(false, op.A)); break;
            case OpKind.MouseUp: input.Up(new(false, op.A)); break;
            case OpKind.MouseMove: input.MoveTo(op.A, op.B); break;
            case OpKind.Wheel: input.Wheel(op.A); break;
        }
    }

    private bool Wait(Session s, TimeSpan duration)
    {
        var burst = 0;
        return Wait(s, duration, ref burst);
    }

    /// <summary>
    /// Mutlak zaman çizelgesine göre bekler, böylece gönderim süresi aralığa eklenip kayma yaratmaz.
    /// Oynatma sonlanmalıysa <c>false</c> döner.
    /// </summary>
    private bool Wait(Session s, TimeSpan duration, ref int burst)
    {
        s.Deadline += (long)(duration.TotalSeconds * Stopwatch.Frequency);
        var now = Stopwatch.GetTimestamp();
        // Çok geride kalındıysa (ör. sistem uykudan döndü) birikmiş olayları art arda boşaltma.
        if (now - s.Deadline > MaxLagTicks) s.Deadline = now;

        while (true)
        {
            if (!CanContinue(s)) return false;
            now = Stopwatch.GetTimestamp();
            var remaining = Math.Min(s.Deadline, s.EndsAt) - now;
            if (remaining <= 0)
            {
                if (now >= s.EndsAt) return false;
                return true;
            }
            waiter.Wait(s.Wake, Stopwatch.GetElapsedTime(0, remaining));
            burst = 0;
        }
    }

    private bool CanContinue(Session s)
    {
        if (s.PauseRequested && !s.CancelRequested) Pause(s);
        return !s.CancelRequested && Stopwatch.GetTimestamp() < s.EndsAt;
    }

    private void Pause(Session s)
    {
        var from = Stopwatch.GetTimestamp();
        var held = input.ReleaseAll();
        s.SetPaused(from);
        SetState(PlaybackState.Paused);

        while (s.PauseRequested && !s.CancelRequested) s.Wake.WaitOne();
        if (s.CancelRequested) return;

        // Yarıda kalan sürükleme, kullanıcının "Devam Et"e tıkladığı yerden değil kaldığı yerden sürmeli.
        if (s.LastMove is var (x, y) && held.Any(h => !h.IsKey)) input.MoveTo(x, y);
        foreach (var item in held) input.Down(item);
        s.Resume(Stopwatch.GetTimestamp() - from);
        SetState(PlaybackState.Running);
    }

    private void SetState(PlaybackState state)
    {
        lock (_gate) _state = state;
        StateChanged?.Invoke();
    }

    private sealed class Session(PlaybackPlan plan)
    {
        public readonly PlaybackPlan Plan = plan;
        public readonly AutoResetEvent Wake = new(false);
        public Thread? Thread;
        public volatile bool CancelRequested;
        public volatile bool PauseRequested;
        public volatile string? Error;
        public long Count;
        public int InputSession;
        public (int X, int Y)? LastMove;
        public long Deadline;
        public long EndsAt = long.MaxValue;

        private long _startedAt;
        private long _frozenAt;

        public void Begin()
        {
            var now = Stopwatch.GetTimestamp();
            Deadline = now;
            Volatile.Write(ref _startedAt, now);
            if (Plan.Repeat.Mode == RepeatMode.Duration)
                EndsAt = now + Plan.Repeat.DurationSeconds * Stopwatch.Frequency;
        }

        public void SetPaused(long at) => Volatile.Write(ref _frozenAt, at);

        public void Resume(long pausedTicks)
        {
            Deadline += pausedTicks;
            if (EndsAt != long.MaxValue) EndsAt += pausedTicks;
            Volatile.Write(ref _startedAt, _startedAt + pausedTicks);
            Volatile.Write(ref _frozenAt, 0);
        }

        public void End()
        {
            if (_frozenAt == 0) Volatile.Write(ref _frozenAt, Stopwatch.GetTimestamp());
        }

        public TimeSpan GetElapsed()
        {
            var start = Volatile.Read(ref _startedAt);
            if (start == 0) return TimeSpan.Zero;
            var frozen = Volatile.Read(ref _frozenAt);
            var elapsed = Stopwatch.GetElapsedTime(start, frozen == 0 ? Stopwatch.GetTimestamp() : frozen);
            return elapsed < TimeSpan.Zero ? TimeSpan.Zero : elapsed;
        }
    }
}
