using MacroZ.Core.Models;

namespace MacroZ.Core.Recording;

public enum MouseEventKind : byte { Move, ButtonDown, ButtonUp, Wheel }

/// <param name="TimeMs">Kayıt başlangıcından bağımsız, tekdüze artan zaman (ms).</param>
public readonly record struct MouseEvent(
    MouseEventKind Kind, int X, int Y, double TimeMs, MouseButtonKind Button = default, int WheelDelta = 0);

/// <summary>Ham fare olaylarını biriktirir ve oynatılabilir adımlara dönüştürür.</summary>
public sealed class MouseRecording(bool recordMoves, int maxSteps = MacroLimits.MaxSteps - 8)
{
    private const double MinMoveIntervalMs = 8;

    private readonly Lock _gate = new();
    private readonly List<MouseEvent> _events = [];
    private double _lastMoveMs = double.NegativeInfinity;

    public int Count { get { lock (_gate) return _events.Count; } }

    /// <returns>Kayıt sınırına ulaşıldıysa <c>false</c>.</returns>
    public bool Add(MouseEvent e)
    {
        lock (_gate)
        {
            if (_events.Count >= maxSteps) return false;
            if (e.Kind == MouseEventKind.Move)
            {
                if (!recordMoves) return true;
                if (e.TimeMs - _lastMoveMs < MinMoveIntervalMs)
                {
                    // Seyreltirken son konumu koru ki yol doğru noktada bitsin.
                    if (_events.Count > 0 && _events[^1].Kind == MouseEventKind.Move)
                        _events[^1] = _events[^1] with { X = e.X, Y = e.Y };
                    return true;
                }
                _lastMoveMs = e.TimeMs;
            }
            _events.Add(e);
            return true;
        }
    }

    /// <param name="trimLastClick">Kayıt arayüz düğmesiyle durdurulduysa o düğmeye yapılan tıklama atılır.</param>
    public IReadOnlyList<MacroStep> Build(bool trimLastClick)
    {
        List<MouseEvent> events;
        lock (_gate) events = [.. _events];

        if (trimLastClick)
        {
            var click = events.FindLastIndex(e => e is { Kind: MouseEventKind.ButtonDown, Button: MouseButtonKind.Left });
            if (click >= 0) events.RemoveRange(click, events.Count - click);
        }
        events = Balance(events);

        var steps = new MacroStep[events.Count];
        for (var i = 0; i < events.Count; i++)
        {
            var e = events[i];
            // Yuvarlama hatası birikmesin diye farklar yuvarlanmış mutlak zamanlardan alınır.
            var delay = i + 1 < events.Count ? Offset(i + 1) - Offset(i) : 0;
            steps[i] = new MacroStep
            {
                Type = e.Kind switch
                {
                    MouseEventKind.Move => StepType.MouseMove,
                    MouseEventKind.Wheel => StepType.MouseWheel,
                    _ => StepType.MouseButton,
                },
                Action = e.Kind == MouseEventKind.ButtonUp ? InputAction.Up
                    : e.Kind == MouseEventKind.ButtonDown ? InputAction.Down : InputAction.Press,
                Button = e.Button,
                X = e.X,
                Y = e.Y,
                WheelDelta = e.WheelDelta,
                DelayMs = (int)Math.Clamp(delay, 0, MacroLimits.MaxDelayMs),
            };
        }
        return steps;

        long Offset(int i) => (long)Math.Round(events[i].TimeMs - events[0].TimeMs);
    }

    /// <summary>Eşi olmayan "bırak" olaylarını atar, basılı kalan düğmeleri kaydın sonunda bırakır.</summary>
    private static List<MouseEvent> Balance(List<MouseEvent> events)
    {
        var down = new HashSet<MouseButtonKind>();
        var result = new List<MouseEvent>(events.Count);
        foreach (var e in events)
        {
            if (e.Kind == MouseEventKind.ButtonDown) down.Add(e.Button);
            else if (e.Kind == MouseEventKind.ButtonUp && !down.Remove(e.Button)) continue;
            result.Add(e);
        }
        if (result.Count > 0)
            foreach (var button in down)
                result.Add(result[^1] with { Kind = MouseEventKind.ButtonUp, Button = button, WheelDelta = 0 });
        return result;
    }
}

/// <summary>Sistem genelindeki fare olaylarının kaynağı.</summary>
public interface IMouseEventSource
{
    /// <summary><paramref name="sink"/> kanca iş parçacığında çağrılır; hızlı dönmelidir.</summary>
    void Start(Action<MouseEvent> sink);
    void Stop();
}
