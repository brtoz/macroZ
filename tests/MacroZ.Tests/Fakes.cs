using System.Collections.Concurrent;
using System.Diagnostics;
using MacroZ.Core;
using MacroZ.Core.Models;
using MacroZ.Core.Playback;
using MacroZ.Core.Recording;

namespace MacroZ.Tests;

internal sealed class FakeSender : IInputSender
{
    public readonly ConcurrentQueue<string> Log = new();
    public readonly HashSet<string> Held = [];
    public volatile bool Blocked;

    public void KeyDown(int vk) => Add($"K+{vk}", $"K{vk}", true);
    public void KeyUp(int vk) => Add($"K-{vk}", $"K{vk}", false);
    public void MouseDown(MouseButtonKind b) => Add($"M+{b}", $"M{b}", true);
    public void MouseUp(MouseButtonKind b) => Add($"M-{b}", $"M{b}", false);
    public void MoveTo(int x, int y) => Add($"@{x},{y}", null, false);
    public void Wheel(int d) => Add($"W{d}", null, false);

    private void Add(string entry, string? id, bool down)
    {
        if (Blocked) throw new InputBlockedException("blocked");
        if (id is not null) lock (Held) { if (down) Held.Add(id); else Held.Remove(id); }
        Log.Enqueue(entry);
    }
}

internal sealed class FakeJournal : IHeldInputJournal
{
    public readonly HashSet<string> Held = [];
    public void SetKey(int vk, bool held) { if (held) Held.Add($"K{vk}"); else Held.Remove($"K{vk}"); }
    public void SetButton(MouseButtonKind b, bool held) { if (held) Held.Add($"M{b}"); else Held.Remove($"M{b}"); }
}

internal sealed class FakeMouse : IMouseEventSource
{
    public Action<MouseEvent>? Sink;
    public void Start(Action<MouseEvent> sink) => Sink = sink;
    public void Stop() => Sink = null;
}

internal sealed class FakeGuard : IPlaybackHotkeyGuard
{
    public int Enabled;
    public void Enable() => Enabled++;
    public void Refresh() { }
}

internal sealed class DirectDispatcher : IInputDispatcher
{
    private readonly Lock _gate = new();
    public void Invoke(Action action) { lock (_gate) action(); }
}

internal static class Wait
{
    public static void Until(Func<bool> condition, int timeoutMs = 3000)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(watch.ElapsedMilliseconds < timeoutMs, "Beklenen durum oluşmadı.");
            Thread.Sleep(1);
        }
    }
}

internal sealed class TempFolder : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("macroz-test-").FullName;
    public string File(string name) => System.IO.Path.Combine(Path, name);
    public void Dispose() { try { Directory.Delete(Path, true); } catch (IOException) { } }
}
