using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Nextended.Core.Extensions;

namespace Bread.Aim.UI.Pages;

internal static class PageHelpers
{
    public static Style? FindStyle(string key) => Application.Current?.TryFindResource(key) as Style;

    public static Brush Brush(string key, Color fallback)
    {
        if (Application.Current?.TryFindResource(key) is Brush b) return b;
        return new SolidColorBrush(fallback);
    }

    /// <summary>Adds a new FluentCard with an empty StackPanel and returns that panel.</summary>
    public static StackPanel AddCard(this Panel parent, Thickness? margin = null)
    {
        var panel = new StackPanel();
        var border = new Border
        {
            Style = FindStyle("FluentCard"),
            Child = panel,
        };
        if (margin.HasValue) border.Margin = margin.Value;
        parent.Children.Add(border);
        return panel;
    }

    public static TextBlock AddHeading(this Panel parent, string text, double size = 22)
    {
        var tb = new TextBlock
        {
            Text = text,
            FontFamily = new FontFamily("Segoe UI Variable Display"),
            FontWeight = FontWeights.SemiBold,
            FontSize = size,
            Foreground = Brush("FluentTextPrimary", Colors.White),
            Margin = new Thickness(2, 0, 0, 2),
        };
        parent.Children.Add(tb);
        return tb;
    }

    public static TextBlock AddSubtleText(this Panel parent, string text, double size = 12, Thickness? margin = null)
    {
        var tb = new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            FontFamily = new FontFamily("Segoe UI Variable Text"),
            FontSize = size,
            Foreground = Brush("FluentTextSecondary", Colors.Gray),
            Margin = margin ?? new Thickness(2, 0, 2, 6),
        };
        parent.Children.Add(tb);
        return tb;
    }

    public static TextBlock AddMonoText(this Panel parent, string text, double size = 12)
    {
        var tb = new TextBlock
        {
            Text = text,
            FontFamily = new FontFamily("Cascadia Mono,Consolas"),
            FontSize = size,
            Foreground = Brush("FluentTextSecondary", Colors.Gray),
            Margin = new Thickness(2, 1, 2, 1),
        };
        parent.Children.Add(tb);
        return tb;
    }

    public static StackPanel AddRow(this Panel parent)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 4) };
        parent.Children.Add(row);
        return row;
    }

    public static Button AddActionButton(this Panel parent, string text, Action onClick, bool accent = false)
    {
        var b = new Button
        {
            Content = text,
            Style = FindStyle(accent ? "FluentAccentButton" : "FluentStandardButton"),
            Margin = new Thickness(0, 2, 8, 2),
        };
        b.Click += (_, _) => onClick();
        parent.Children.Add(b);
        return b;
    }

    public static TextBox AddTextBox(this Panel parent, string text, Action<string> onChanged, bool multiline = false)
    {
        var box = new TextBox
        {
            Text = text,
            FontFamily = new FontFamily("Segoe UI Variable Text"),
            FontSize = 13,
            MinHeight = 32,
            Margin = new Thickness(2, 4, 2, 6),
            TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
            AcceptsReturn = multiline,
        };
        box.TextChanged += (_, _) => onChanged(box.Text);
        parent.Children.Add(box);
        return box;
    }

    public static Border Badge(string text, Brush foreground)
    {
        return new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(8, 2, 8, 2),
            Margin = new Thickness(0, 0, 6, 0),
            Background = Brush("FluentSurface3", Colors.DimGray),
            BorderBrush = Brush("FluentStroke", Colors.DimGray),
            BorderThickness = new Thickness(1),
            Child = new TextBlock
            {
                Text = text,
                FontSize = 11,
                FontFamily = new FontFamily("Segoe UI Variable Small"),
                Foreground = foreground,
            },
        };
    }
}
