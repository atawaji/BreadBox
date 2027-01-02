namespace Bread.Desktop.Controls;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;

/// <summary>
/// Avalonia does not expose WPF's <c>DisplayMemberPath</c>; this attached property builds the
/// equivalent text template from a property path so ported views keep their bindings.
/// </summary>
public static class ItemsControlAssist
{
    public static readonly AttachedProperty<string?> DisplayMemberPathProperty =
        AvaloniaProperty.RegisterAttached<ItemsControl, Control, string?>("DisplayMemberPath");

    static ItemsControlAssist()
    {
        DisplayMemberPathProperty.Changed.AddClassHandler<Control>((control, args) =>
            Apply(control, args.NewValue as string));
    }

    public static string? GetDisplayMemberPath(Control control) =>
        control.GetValue(DisplayMemberPathProperty);

    public static void SetDisplayMemberPath(Control control, string? value) =>
        control.SetValue(DisplayMemberPathProperty, value);

    private static void Apply(Control control, string? path)
    {
        if (control is not ItemsControl itemsControl)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        var template = CreateTemplate(path);
        itemsControl.ItemTemplate = template;
        if (itemsControl is ComboBox comboBox)
        {
            comboBox.SelectionBoxItemTemplate = template;
        }
    }

    private static IDataTemplate CreateTemplate(string path) =>
        new FuncDataTemplate<object?>((data, _) =>
        {
            var text = new TextBlock();
            text.Bind(TextBlock.TextProperty, new Binding(path));
            return text;
        });
}
