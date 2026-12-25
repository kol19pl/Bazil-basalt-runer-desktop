using System.Windows;
using System.Windows.Input;

namespace BasaltRunner;

/// <summary>Przypisuje komendę do kliknięcia (i Enter/Spacji) elementu Border.</summary>
public static class BorderInput
{
    public static readonly DependencyProperty SelectCommandProperty =
        DependencyProperty.RegisterAttached("SelectCommand", typeof(ICommand), typeof(BorderInput),
            new PropertyMetadata(null, OnSelectCommandChanged));

    public static ICommand? GetSelectCommand(DependencyObject obj) => (ICommand?)obj.GetValue(SelectCommandProperty);
    public static void SetSelectCommand(DependencyObject obj, ICommand? value) => obj.SetValue(SelectCommandProperty, value);

    public static readonly DependencyProperty CommandParameterProperty =
        DependencyProperty.RegisterAttached("CommandParameter", typeof(object), typeof(BorderInput),
            new PropertyMetadata(null));

    public static object? GetCommandParameter(DependencyObject obj) => obj.GetValue(CommandParameterProperty);
    public static void SetCommandParameter(DependencyObject obj, object? value) => obj.SetValue(CommandParameterProperty, value);

    private static void OnSelectCommandChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement el) return;
        el.MouseLeftButtonUp += (_, _) =>
        {
            if (GetSelectCommand(el) is { } cmd && cmd.CanExecute(GetCommandParameter(el)))
                cmd.Execute(GetCommandParameter(el));
        };
        // obsługa klawiatury: Border nie jest fokusalny domyślnie — ustaw by nie przechwytywał fokusu
        // i reaguj na Enter/Spacja, gdy element jest podyrektowo oznaczony (Focusable w XAML)
        el.PreviewKeyDown += (_, keyEvent) =>
        {
            if (keyEvent.Key is not (Key.Enter or Key.Space)) return;
            if (GetSelectCommand(el) is not { } cmd) return;
            if (!cmd.CanExecute(GetCommandParameter(el))) return;
            cmd.Execute(GetCommandParameter(el));
            keyEvent.Handled = true;
        };
    }
}