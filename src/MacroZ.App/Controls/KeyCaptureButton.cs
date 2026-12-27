using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using MacroZ.Core.Hotkeys;
using MacroZ.Core.Models;

namespace MacroZ.App.Controls;

/// <summary>Tıklanınca klavyeyi dinler ve basılan tuş veya bileşimi <see cref="ButtonBase.Command"/>'a iletir.</summary>
public sealed class KeyCaptureButton : ButtonBase
{
    public static readonly DependencyProperty IsCapturingProperty = DependencyProperty.Register(
        nameof(IsCapturing), typeof(bool), typeof(KeyCaptureButton), new(false, (d, _) => ((KeyCaptureButton)d).OnCapturingChanged()));

    public static readonly DependencyProperty CaptureCommandProperty = DependencyProperty.Register(
        nameof(CaptureCommand), typeof(ICommand), typeof(KeyCaptureButton));

    public static readonly DependencyProperty CapturingTextProperty = DependencyProperty.Register(
        nameof(CapturingText), typeof(string), typeof(KeyCaptureButton));

    public static readonly DependencyProperty IsContinuousProperty = DependencyProperty.Register(
        nameof(IsContinuous), typeof(bool), typeof(KeyCaptureButton));

    private int _pendingModifier;

    /// <summary>Herhangi bir yakalama başlayınca/bitince tetiklenir; bu sırada genel kısayollar askıya alınır.</summary>
    public static event Action<bool>? CapturingChanged;

    public KeyCaptureButton()
    {
        IsEnabledChanged += (_, _) => { if (!IsEnabled) IsCapturing = false; };
        Unloaded += (_, _) => IsCapturing = false;
    }

    public bool IsCapturing { get => (bool)GetValue(IsCapturingProperty); set => SetValue(IsCapturingProperty, value); }
    public ICommand? CaptureCommand { get => (ICommand?)GetValue(CaptureCommandProperty); set => SetValue(CaptureCommandProperty, value); }
    public string? CapturingText { get => (string?)GetValue(CapturingTextProperty); set => SetValue(CapturingTextProperty, value); }

    /// <summary>
    /// Açıkken art arda tuş alınır; Esc ve tek başına değiştiriciler de tuş sayılır (klavye makrosu).
    /// Kapalıyken ilk geçerli bileşimde biter ve Esc vazgeçer (kısayol atama).
    /// </summary>
    public bool IsContinuous { get => (bool)GetValue(IsContinuousProperty); set => SetValue(IsContinuousProperty, value); }

    protected override void OnClick()
    {
        base.OnClick();
        if (!IsCapturing) Focus();
        IsCapturing = !IsCapturing;
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        IsCapturing = false;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (!IsCapturing) return;
        e.Handled = true;
        if (e.IsRepeat) return;

        var key = GetKey(e);
        if (key == Key.Escape && !IsContinuous)
        {
            IsCapturing = false;
            return;
        }
        var vk = KeyInterop.VirtualKeyFromKey(key);
        if (VirtualKeys.IsModifier(vk))
        {
            _pendingModifier = vk;
            return;
        }
        _pendingModifier = 0;
        Submit(vk);
    }

    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        base.OnPreviewKeyUp(e);
        if (!IsCapturing) return;
        e.Handled = true;

        var key = GetKey(e);
        var vk = KeyInterop.VirtualKeyFromKey(key);
        if (key == Key.Snapshot) Submit(vk); // Windows bu tuş için yalnızca "bırakma" iletir
        else if (IsContinuous && vk != 0 && vk == _pendingModifier)
        {
            _pendingModifier = 0;
            CaptureCommand?.Execute(new HotkeyGesture(vk));
        }
    }

    private void Submit(int vk)
    {
        if (!VirtualKeys.IsKeyboardKey(vk)) return;
        var modifiers = KeyModifiers.None;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) modifiers |= KeyModifiers.Control;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) modifiers |= KeyModifiers.Alt;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) modifiers |= KeyModifiers.Shift;
        if (Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin)) modifiers |= KeyModifiers.Windows;

        // Önce yakalamayı bitir ki atama sırasında kısayollar yeniden etkin olsun.
        if (!IsContinuous) IsCapturing = false;
        CaptureCommand?.Execute(new HotkeyGesture(vk, modifiers));
    }

    private static Key GetKey(KeyEventArgs e) => e.Key switch
    {
        Key.System => e.SystemKey,
        Key.ImeProcessed => e.ImeProcessedKey,
        Key.DeadCharProcessed => e.DeadCharProcessedKey,
        _ => e.Key,
    };

    private void OnCapturingChanged()
    {
        _pendingModifier = 0;
        CapturingChanged?.Invoke(IsCapturing);
    }
}
