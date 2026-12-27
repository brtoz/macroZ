using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace MacroZ.App.Controls;

/// <summary>Bir TextBox'ı yalnızca tam sayı kabul edecek hâle getiren ekli özellik.</summary>
public static class NumberInput
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(NumberInput), new(false, OnChanged));

    public static readonly DependencyProperty AllowNegativeProperty = DependencyProperty.RegisterAttached(
        "AllowNegative", typeof(bool), typeof(NumberInput), new(false));

    public static bool GetIsEnabled(DependencyObject d) => (bool)d.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(DependencyObject d, bool value) => d.SetValue(IsEnabledProperty, value);
    public static bool GetAllowNegative(DependencyObject d) => (bool)d.GetValue(AllowNegativeProperty);
    public static void SetAllowNegative(DependencyObject d, bool value) => d.SetValue(AllowNegativeProperty, value);

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox box || e.NewValue is not true) return;
        InputMethod.SetIsInputMethodEnabled(box, false);
        box.PreviewTextInput += (_, a) => a.Handled = !IsAllowed(box, a.Text);
        box.PreviewKeyDown += (_, a) => { if (a.Key == Key.Space) a.Handled = true; };
        box.GotKeyboardFocus += (_, _) => box.SelectAll();
        // Boş veya geçersiz bırakılan kutu son geçerli değere döner.
        box.LostKeyboardFocus += (_, _) => box.GetBindingExpression(TextBox.TextProperty)?.UpdateTarget();
        DataObject.AddPastingHandler(box, (_, a) =>
        {
            if (a.DataObject.GetData(DataFormats.UnicodeText) is not string text || !IsAllowed(box, text.Trim())) a.CancelCommand();
        });
    }

    private static bool IsAllowed(TextBox box, string text) =>
        text.All(char.IsAsciiDigit)
        || (GetAllowNegative(box) && text.StartsWith('-') && box.SelectionStart == 0 && text[1..].All(char.IsAsciiDigit));
}
