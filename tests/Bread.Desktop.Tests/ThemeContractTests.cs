namespace Bread.Desktop.Tests;

using System.Xml.Linq;

/// <summary>
/// Locks the shared design tokens in <c>Themes/Theme.axaml</c> and the class-based page
/// styles in <c>Themes/Styles.axaml</c> without loading the UI stack. Reads the snapshots
/// copied next to the test assembly.
/// </summary>
public sealed class ThemeContractTests
{
    private static readonly XNamespace Avalonia = "https://github.com/avaloniaui";
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly XNamespace ShadUi = "clr-namespace:ShadUI;assembly=ShadUI";

    // Lazy so a missing snapshot surfaces the File.Exists assertion, not a TypeInitializationException.
    private static readonly Lazy<XDocument> Theme = new(() => Load("Theme.axaml"), LazyThreadSafetyMode.ExecutionAndPublication);
    private static readonly Lazy<XDocument> Styles = new(() => Load("Styles.axaml"), LazyThreadSafetyMode.ExecutionAndPublication);
    private static readonly Lazy<XDocument> App = new(() => Load("App.axaml"), LazyThreadSafetyMode.ExecutionAndPublication);

    private static XDocument Load(string fileName)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "UiSnapshot", fileName);
        Assert.True(File.Exists(path), $"UI snapshot not found at '{path}'.");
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

    private static XElement ClassStyle(string selector)
    {
        var matches = Styles.Value.Root!.Elements(Avalonia + "Style")
            .Where(element => (string?)element.Attribute("Selector") == selector)
            .ToList();
        Assert.True(matches.Count == 1, $"Expected exactly one style with selector '{selector}', found {matches.Count}.");
        return matches[0];
    }

    private static string TokenValue(string key) => Resource(key).Value.Trim();

    private static string? FindSetterValue(XElement style, string property)
    {
        var matches = style.Elements(Avalonia + "Setter")
            .Where(element => (string?)element.Attribute("Property") == property)
            .ToList();
        Assert.True(
            matches.Count <= 1,
            $"Expected at most one '{property}' setter on style '{(string?)style.Attribute("Selector")}', found {matches.Count}.");
        return matches.Count == 0 ? null : ((string?)matches[0].Attribute("Value") ?? string.Empty).Trim();
    }

    private static string SetterValue(XElement style, string property)
    {
        var value = FindSetterValue(style, property);
        Assert.True(
            value is not null,
            $"Expected a '{property}' setter on style '{(string?)style.Attribute("Selector")}'.");
        return value!;
    }

    private static void AssertStyleSelector(XElement style, string expectedSelector)
    {
        Assert.Equal(expectedSelector, (string?)style.Attribute("Selector"));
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
    public void ThemeVariants_DefineTheSamePaletteKeys()
    {
        var dictionaries = Theme.Value.Root!.Element(Avalonia + "ResourceDictionary.ThemeDictionaries");
        Assert.NotNull(dictionaries);

        var light = dictionaries!.Elements(Avalonia + "ResourceDictionary")
            .Single(dictionary => (string?)dictionary.Attribute(Xaml + "Key") == "Light");
        var dark = dictionaries.Elements(Avalonia + "ResourceDictionary")
            .Single(dictionary => (string?)dictionary.Attribute(Xaml + "Key") == "Dark");

        var lightKeys = light.Elements().Select(element => (string?)element.Attribute(Xaml + "Key")).OrderBy(key => key).ToList();
        var darkKeys = dark.Elements().Select(element => (string?)element.Attribute(Xaml + "Key")).OrderBy(key => key).ToList();

        Assert.NotEmpty(lightKeys);
        Assert.All(lightKeys, key => Assert.False(string.IsNullOrWhiteSpace(key)));
        Assert.Equal(lightKeys, darkKeys);
    }

    [Fact]
    public void AppTheme_InstallsShadUiAndSharedClassStyles()
    {
        var root = App.Value.Root!;
        Assert.Equal("Application", root.Name.LocalName);

        var styles = root.Element(Avalonia + "Application.Styles");
        Assert.NotNull(styles);
        Assert.Contains(styles!.Elements(), element => element.Name == ShadUi + "ShadTheme");
        Assert.Contains(
            styles.Elements(Avalonia + "StyleInclude"),
            element => (string?)element.Attribute("Source") == "avares://Bread/Themes/Styles.axaml");

        var resources = root.Element(Avalonia + "Application.Resources");
        Assert.NotNull(resources);
        Assert.Contains(
            resources!.Descendants(Avalonia + "ResourceInclude"),
            element => (string?)element.Attribute("Source") == "avares://Bread/Themes/Theme.axaml");
    }

    [Fact]
    public void PageHeaderStyle_IsAVerticalStackWithBottomGap()
    {
        var style = ClassStyle("StackPanel.PageHeader");

        Assert.Equal("Vertical", FindSetterValue(style, "Orientation") ?? "Vertical");
        Assert.Equal("0,0,0,24", SetterValue(style, "Margin"));
    }

    [Fact]
    public void ActionRowStyle_IsHorizontalWithActionRowMargin()
    {
        var style = ClassStyle("StackPanel.ActionRow");

        AssertStyleSelector(style, "StackPanel.ActionRow");
        Assert.Equal("Horizontal", SetterValue(style, "Orientation"));
        Assert.Equal("{StaticResource ActionRowMargin}", SetterValue(style, "Margin"));
    }

    [Fact]
    public void SectionDividerStyle_IsATopHairline()
    {
        var style = ClassStyle("Border.SectionDivider");

        Assert.Equal("0,1,0,0", SetterValue(style, "BorderThickness"));
        Assert.Equal("{DynamicResource CardStrokeColorDefaultBrush}", SetterValue(style, "BorderBrush"));
        Assert.Equal("0,16,0,0", SetterValue(style, "Margin"));
    }

    [Fact]
    public void SectionCardStyle_IsPresentWithCardPaddingAndBorder()
    {
        var style = ClassStyle("Border.SectionCard");

        Assert.Equal("{StaticResource CardPadding}", SetterValue(style, "Padding"));
        Assert.Equal("{StaticResource CardMargin}", SetterValue(style, "Margin"));
        Assert.Equal("1", SetterValue(style, "BorderThickness"));
        Assert.Equal("{DynamicResource CardStrokeColorDefaultBrush}", SetterValue(style, "BorderBrush"));
    }

    [Fact]
    public void ListStyles_UseTheSharedItemThemes()
    {
        var resources = Styles.Value.Root!.Element(Avalonia + "Styles.Resources");
        Assert.NotNull(resources);
        var listBoxItemTheme = resources!.Elements(Avalonia + "ControlTheme")
            .Single(theme => (string?)theme.Attribute(Xaml + "Key") == "BreadListBoxItemTheme");
        Assert.Equal("ListBoxItem", (string?)listBoxItemTheme.Attribute("TargetType"));

        var logListBoxItemTheme = resources.Elements(Avalonia + "ControlTheme")
            .Single(theme => (string?)theme.Attribute(Xaml + "Key") == "LogListBoxItemTheme");
        Assert.Equal("ListBoxItem", (string?)logListBoxItemTheme.Attribute("TargetType"));

        var listBox = ClassStyle("ListBox");
        Assert.Equal("{StaticResource BreadListBoxItemTheme}", SetterValue(listBox, "ItemContainerTheme"));
        var logListBox = ClassStyle("ListBox.LogListBox");
        Assert.Equal("{StaticResource LogListBoxItemTheme}", SetterValue(logListBox, "ItemContainerTheme"));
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
    public void TextStyles_ExistAsTextBlockClasses(string key)
    {
        var style = ClassStyle($"TextBlock.{key}");

        AssertStyleSelector(style, $"TextBlock.{key}");
        Assert.NotNull(FindSetterValue(style, "Foreground"));
    }

    [Fact]
    public void ErrorTextOverride_WinsOverBaseTextClassesByDeclarationOrder()
    {
        var styles = Styles.Value.Root!.Elements(Avalonia + "Style").ToList();
        var baseCaption = styles.FindIndex(style => (string?)style.Attribute("Selector") == "TextBlock.CaptionText");
        var error = styles.FindIndex(style => (string?)style.Attribute("Selector") == "TextBlock.error");

        Assert.True(baseCaption >= 0);
        Assert.True(error > baseCaption, "TextBlock.error must be declared after base text classes.");
    }
}
