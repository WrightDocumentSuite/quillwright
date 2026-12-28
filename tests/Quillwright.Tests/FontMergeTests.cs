using Quillwright.Styles;

namespace Quillwright.Tests;

/// <summary>
/// A font is named outright or through a slot of the theme, and the nearest layer that does either
/// has the last word. The expectations are Word's, measured on what it prints.
/// </summary>
public class FontMergeTests
{
    private static readonly RunFormat Named = RunFormat.Default with { FontAscii = "Arial", FontHighAnsi = "Arial" };

    private static readonly RunFormat Themed = RunFormat.Default with { FontAsciiTheme = "minorHAnsi", FontHighAnsiTheme = "minorHAnsi" };

    [Fact]
    public void AThemeSlotTakesThePlaceOfAFontNamedBelowIt()
    {
        RunFormat merged = Named.Merge(Themed);

        Assert.Null(merged.FontAscii);
        Assert.Null(merged.FontHighAnsi);
        Assert.Equal("minorHAnsi", merged.FontAsciiTheme);
    }

    [Fact]
    public void ANamedFontTakesThePlaceOfAThemeSlotBelowIt()
    {
        RunFormat merged = Themed.Apply(Named);

        Assert.Equal("Arial", merged.FontAscii);
        Assert.Null(merged.FontAsciiTheme);
        Assert.Null(merged.FontHighAnsiTheme);
    }

    [Fact]
    public void ALayerThatStatesBothKeepsBoth()
    {
        RunFormat both = Named with { FontAsciiTheme = "minorHAnsi" };

        RunFormat merged = RunFormat.Default.Merge(both).Merge(RunFormat.Default with { Bold = true });

        Assert.Equal("Arial", merged.FontAscii);
        Assert.Equal("minorHAnsi", merged.FontAsciiTheme);
    }

    [Fact]
    public void TheFourSlotsAreIndependent()
    {
        RunFormat merged = Themed.Merge(RunFormat.Default with { FontComplexScript = "David", FontEastAsiaTheme = "minorEastAsia" });

        Assert.Equal("minorHAnsi", merged.FontAsciiTheme);
        Assert.Equal("David", merged.FontComplexScript);
        Assert.Equal("minorEastAsia", merged.FontEastAsiaTheme);
    }
}
