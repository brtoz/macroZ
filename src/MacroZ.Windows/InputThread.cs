using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
using MacroZ.Core;
using static MacroZ.Windows.NativeMethods;

namespace MacroZ.Windows;

/// <summary>
/// Kısayollara ve düşük seviyeli kancalara ayrılmış, kendi ileti döngüsü olan iş parçacığı.
/// Arayüzden ve makro motorundan bağımsızdır; onlar meşgulken de yanıt verir.
/// </summary>
public sealed class InputThread : IInputDispatcher, IDisposable
{
    private readonly Thread _thread;
    private readonly ConcurrentQueue<Action> _queue = new();
    private readonly ManualResetEventSlim _ready = new();
    private uint _threadId;
    private volatile bool _stopped;

    /// <summary>WM_HOTKEY kimliğiyle, bu iş parçacığında tetiklenir.</summary>
    internal event Action<int>? HotkeyMessage;

    /// <summary>Kuyruktaki bir iş veya kısayol işleyicisi hata fırlatınca tetiklenir; döngü çalışmaya devam eder.</summary>
    public event Action<Exception>? UnhandledError;

    public InputThread()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "MacroZ input", Priority = ThreadPriority.Highest };
        _thread.Start();
        _ready.Wait();
    }

    public bool IsCurrent => Thread.CurrentThread == _thread;

    public void Post(Action action)
    {
        if (_stopped) return;
        _queue.Enqueue(action);
        PostThreadMessage(_threadId, WM_APP, 0, 0);
    }

    public void Invoke(Action action)
    {
        if (IsCurrent)
        {
            action();
            return;
        }
        if (_stopped) return;

        ExceptionDispatchInfo? error = null;
        using var done = new ManualResetEventSlim();
        Post(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ExceptionDispatchInfo.Capture(ex); }
            finally { done.Set(); }
        });
        while (!done.Wait(200))
            if (!_thread.IsAlive) return;
        error?.Throw();
    }

    public void Dispose()
    {
        if (_stopped) return;
        _stopped = true;
        PostThreadMessage(_threadId, WM_QUIT, 0, 0);
        if (!IsCurrent) _thread.Join(2000);
    }

    private void Run()
    {
        _threadId = GetCurrentThreadId();
        PeekMessage(out _, 0, 0, 0, 0); // ileti kuyruğunu oluşturur
        _ready.Set();

        while (GetMessage(out var msg, 0, 0, 0) > 0)
        {
            try
            {
                if (msg.Message == WM_HOTKEY) HotkeyMessage?.Invoke((int)msg.WParam);
                while (_queue.TryDequeue(out var action)) action();
            }
            catch (Exception ex)
            {
                UnhandledError?.Invoke(ex);
            }
        }
    }
}
