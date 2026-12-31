namespace Bread.Desktop.Tests;

using System.Xml.Linq;

/// <summary>
/// Locks the shared design tokens and page styles in <c>Themes/Theme.xaml</c> without loading WPF.
/// Reads the snapshot copied next to the test assembly.
/// </summary>
public sealed class ThemeContractTests
{
    private static readonly XNamespace Wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    // Lazy so a missing snapshot surfaces the File.Exists assertion, not a TypeInitializationException.
    private static readonly Lazy<XDocument> Theme = new(LoadTheme, LazyThreadSafetyMode.ExecutionAndPublication);

    private static XDocument LoadTheme()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "UiSnapshot", "Theme.xaml");
        Assert.True(File.Exists(path), $"Theme snapshot not found at '{path}'.");
        return XDocument.Load(path);
    }

    private static XElement Resource(string key)
    {
        var matches = Theme.Value.Root!.Elements()
            .Where(element => (string?)element.Attribute(Xaml + "Key") == key)
            .ToList();
        Assert.True(matches.Count == 1, $"Expected exactly one resource named '{key}', found {matches.Count}.");
        return matches[0];
    }

    private static XElement Style(string key)
    {
        var element = Resource(key);
        Assert.Equal("Style", element.Name.LocalName);
        return element;
    }

    private static string TokenValue(string key) => Resource(key).Value.Trim();

    private static string? FindSetterValue(XElement style, string property)
    {
        var matches = style.Elements(Wpf + "Setter")
            .Where(element => (string?)element.Attribute("Property") == property)
            .ToList();
        Assert.True(
            matches.Count <= 1,
            $"Expected at most one '{property}' setter on style '{(string?)style.Attribute(Xaml + "Key")}', found {matches.Count}.");
        return matches.Count == 0 ? null : ((string?)matches[0].Attribute("Value") ?? string.Empty).Trim();
    }

    private static string SetterValue(XElement style, string property)
    {
        var value = FindSetterValue(style, property);
        Assert.True(
            value is not null,
            $"Expected a '{property}' setter on style '{(string?)style.Attribute(Xaml + "Key")}'.");
        return value!;
    }

    private static void AssertStyleTarget(XElement style, string targetType)
    {
        Assert.Equal($"{{x:Type {targetType}}}", (string?)style.Attribute("TargetType"));
    }

    [Theory]
    [InlineData("PageContentPadding", "32,28,32,32")]
    [InlineData("CardPadding", "24")]
    [InlineData("CardMargin", "0,0,0,16")]
    [InlineData("ActionRowMargin", "0,20,0,0")]
    [InlineData("ControlMinHeight", "36")]
    [InlineData("PageContentMaxWidth", "1680")]
    public void SpacingTokens_HoldLockedValues(string key, string expected)
    {
        Assert.Equal(expected, TokenValue(key));
    }

    [Fact]
    public void PageHeaderStyle_IsAVerticalStackWithBottomGap()
    {
        var style = Style("PageHeader");

        AssertStyleTarget(style, "StackPanel");
        // StackPanel defaults to Vertical; an explicit setter must agree if someone adds one.
        var orientation = FindSetterValue(style, "Orientation");
        Assert.True(
            orientation is null or "Vertical",
            $"PageHeader Orientation must be absent (default Vertical) or 'Vertical', found '{orientation}'.");
        Assert.Equal("0,0,0,24", SetterValue(style, "Margin"));
    }

    [Fact]
    public void ActionRowStyle_IsHorizontalWithActionRowMargin()
    {
        var style = Style("ActionRow");

        AssertStyleTarget(style, "StackPanel");
        Assert.Equal("Horizontal", SetterValue(style, "Orientation"));
        Assert.Equal("{StaticResource ActionRowMargin}", SetterValue(style, "Margin"));
    }

    [Fact]
    public void SectionDividerStyle_IsATopHairline()
    {
        var style = Style("SectionDivider");

        AssertStyleTarget(style, "Border");
        Assert.Equal("0,1,0,0", SetterValue(style, "BorderThickness"));
        Assert.Equal("{DynamicResource CardStrokeColorDefaultBrush}", SetterValue(style, "BorderBrush"));
        Assert.Equal("0,16,0,0", SetterValue(style, "Margin"));
    }

    [Fact]
    public void SectionCardStyle_IsPresentWithCardPaddingAndBorder()
    {
        var style = Style("SectionCard");

        AssertStyleTarget(style, "Border");
        Assert.Equal("{StaticResource CardPadding}", SetterValue(style, "Padding"));
        Assert.Equal("{StaticResource CardMargin}", SetterValue(style, "Margin"));
        Assert.Equal("1", SetterValue(style, "BorderThickness"));
        Assert.Equal("{DynamicResource CardStrokeColorDefaultBrush}", SetterValue(style, "BorderBrush"));
    }

    [Fact]
    public void ButtonStyles_HoldMinimumHeightAndHorizontalPadding()
    {
        var action = Style("PageActionButton");
        AssertStyleTarget(action, "ui:Button");
        Assert.Equal("{StaticResource ControlMinHeight}", SetterValue(action, "MinHeight"));
        Assert.Equal("16,0", SetterValue(action, "Padding"));

        var primary = Style("PagePrimaryButton");
        AssertStyleTarget(primary, "ui:Button");
        Assert.Equal("{StaticResource PageActionButton}", (string?)primary.Attribute("BasedOn"));
        Assert.Equal("Primary", SetterValue(primary, "Appearance"));

        var danger = Style("PageDangerButton");
        AssertStyleTarget(danger, "ui:Button");
        Assert.Equal("{StaticResource PageActionButton}", (string?)danger.Attribute("BasedOn"));
        Assert.Equal("Danger", SetterValue(danger, "Appearance"));
    }

    [Fact]
    public void ImplicitUiButtonStyle_KeepsUnstyledButtonsOnTheSameRhythm()
    {
        var style = Theme.Value.Root!.Elements(Wpf + "Style")
            .Single(element => element.Attribute("TargetType")?.Value == "{x:Type ui:Button}"
                && element.Attribute(Xaml + "Key") is null);

        Assert.Equal("{StaticResource DefaultUiButtonStyle}", (string?)style.Attribute("BasedOn"));
        Assert.Equal("{StaticResource ControlMinHeight}", SetterValue(style, "MinHeight"));
        Assert.Equal("16,0", SetterValue(style, "Padding"));
    }

    [Theory]
    [InlineData("FieldLabel")]
    [InlineData("CaptionText")]
    [InlineData("PageTitleText")]
    [InlineData("PageSubtitleText")]
    [InlineData("SectionTitleText")]
    [InlineData("SectionBodyText")]
    [InlineData("EmptyState")]
    [InlineData("InlineEmptyState")]
    public void TextStyles_Exist(string key)
    {
        var style = Style(key);

        AssertStyleTarget(style, "ui:TextBlock");
    }
}
