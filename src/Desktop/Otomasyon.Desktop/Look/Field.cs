using System.Windows;
using System.Windows.Controls;

namespace Otomasyon.Desktop.Look;

/// <summary>What our text boxes and password boxes can show beside what is typed: a hint while they are empty, and an icon in front.</summary>
public static class Field
{
    /// <summary>It is the name of the box for a screen reader too, unless the box has one of its own.</summary>
    public static readonly DependencyProperty HintProperty = DependencyProperty.RegisterAttached(
        "Hint", typeof(string), typeof(Field), new PropertyMetadata(null, OnHintChanged));

    /// <summary>One of MudBlazor's icon texts.</summary>
    public static readonly DependencyProperty IconProperty = DependencyProperty.RegisterAttached("Icon", typeof(string), typeof(Field));

    private static readonly DependencyPropertyKey IsEmptyKey = DependencyProperty.RegisterAttachedReadOnly(
        "IsEmpty", typeof(bool), typeof(Field), new PropertyMetadata(true));

    /// <summary>A password box does not say as a property whether something is in it. Only kept for a box with a hint.</summary>
    public static readonly DependencyProperty IsEmptyProperty = IsEmptyKey.DependencyProperty;

    public static string? GetHint(DependencyObject box) => (string?)box.GetValue(HintProperty);

    public static void SetHint(DependencyObject box, string? value) => box.SetValue(HintProperty, value);

    public static string? GetIcon(DependencyObject box) => (string?)box.GetValue(IconProperty);

    public static void SetIcon(DependencyObject box, string? value) => box.SetValue(IconProperty, value);

    public static bool GetIsEmpty(DependencyObject box) => (bool)box.GetValue(IsEmptyProperty);

    private static void OnHintChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        // Taken off first: a hint may change, and one box is watched once.
        switch (d)
        {
            case TextBox text:
                text.TextChanged -= OnTextChanged;
                text.TextChanged += OnTextChanged;
                text.SetValue(IsEmptyKey, text.Text.Length == 0);
                break;
            case PasswordBox password:
                password.PasswordChanged -= OnPasswordChanged;
                password.PasswordChanged += OnPasswordChanged;
                OnPasswordChanged(password, e);
                break;
        }
    }

    private static void OnTextChanged(object sender, TextChangedEventArgs e) => ((TextBox)sender).SetValue(IsEmptyKey, ((TextBox)sender).Text.Length == 0);

    private static void OnPasswordChanged(object sender, object e)
    {
        var box = (PasswordBox)sender;

        // Not Password: that would leave the password readable in the memory with every letter typed.
        using var hidden = box.SecurePassword;
        box.SetValue(IsEmptyKey, hidden.Length == 0);
    }
}
