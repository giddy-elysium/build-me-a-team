using Avalonia;
using Avalonia.Controls;

namespace Clubhouse.Desktop.Controls;

/// <summary>
/// Adds one style class from a bound value, replacing the one it added before:
/// <c>&lt;Border Classes="chip" c:Kind.Class="{Binding StatusKind}" /&gt;</c> gives the chip <c>.good</c>, <c>.bad</c> and so on.
/// </summary>
public static class Kind
{
    public static readonly AttachedProperty<string?> ClassProperty =
        AvaloniaProperty.RegisterAttached<StyledElement, string?>("Class", typeof(Kind));

    static Kind() => ClassProperty.Changed.AddClassHandler<StyledElement>((element, e) =>
    {
        if (e.OldValue is string { Length: > 0 } old) element.Classes.Remove(old);
        if (e.NewValue is string { Length: > 0 } now) element.Classes.Add(now);
    });

    public static string? GetClass(StyledElement element) => element.GetValue(ClassProperty);
    public static void SetClass(StyledElement element, string? value) => element.SetValue(ClassProperty, value);
}
