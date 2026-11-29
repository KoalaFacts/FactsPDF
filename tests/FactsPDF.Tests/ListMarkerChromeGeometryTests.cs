using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// List markers as Chrome 158 prints them (the C13 reference pack, DejaVu Sans at 9, 10, 12, 16, 20 and 30pt):
/// an outside marker box holds the marker string with its suffix space ("1. "), rounded up to Blink's 1/64 px
/// layout unit, and ends at its item's border-box left edge (so the 3.2pt gap at 10pt is the space advance,
/// not half an em); a symbol is Blink's square of (ascent * 2/3 + 1) / 2 whole pixels set ascent * 2/3 + 7
/// pixels left of the item; inside, the marker is the first inline content of the line. The geometry is
/// pinned with the built-in font (600-unit advances, 0.8em ascent) and, for the rounding, Chrome's DejaVu numbers.
/// </summary>
[TestFixture]
public sealed class ListMarkerChromeGeometryTests
{
    private static readonly PdfOptions Page = new() { PageWidth = 300, PageHeight = 400, Margin = 20 };
    private const string Reset = "<style>html,body{margin:0}ol,ul{margin:0}</style>";
    // Items start at 20 (page margin) + 30 (the 40px list padding).
    private const double Item = 50;
    private const double Advance = 7.2; // a built-in glyph at 12pt

    private static LayoutPage Layout(string html) =>
        TextLayout.Layout(HtmlDocumentReader.ReadTree(Reset + html, Page, default), Page, default).Single();

    private static PlacedText Run(LayoutPage page, string text) => page.Runs.Single(r => r.Text == text);

    private static FactsPdfException Failure(string html)
    {
        using var output = new MemoryStream();
        return Assert.Throws<FactsPdfException>(() => PdfConverter.Convert(Reset + html, output, Page))!;
    }

    // Chrome's ol-decimal probes: "1. " in DejaVu Sans (2605 units of 2048) at 10, 12 and 20pt starts at
    // 23.03125, 19.640625 and 6.078125px before the 40px content edge, the advance rounded up to 1/64 px.
    [TestCase(10, 1086)]
    [TestCase(12, 1303)]
    [TestCase(20, 2171)]
    public void MarkerBoxRoundsTheAdvanceUpToChromesLayoutUnit(double size, int sixtyFourths)
        => Assert.That(ListLayout.Ceil64(2605d / 2048 * size) * 4 / 3 * 64, Is.EqualTo(sixtyFourths).Within(1e-9));

    [TestCase(12, "1.", 3)]
    [TestCase(20, "1.", 3)]
    public void OutsideMarkerBoxEndsAtTheItemsBorderEdge(double size, string marker, int glyphs)
    {
        var page = Layout($"<ol style='font-size:{size}pt'><li>A</li></ol>");
        var advance = size * 0.6;
        Assert.That(Run(page, marker).X, Is.EqualTo(Item - ListLayout.Ceil64(glyphs * advance)).Within(1e-9));
        Assert.That(Run(page, "A").X, Is.EqualTo(Item).Within(1e-9));
    }

    // Chrome's li-padding-border, li-margin and li-child-margin probes: the marker follows the item's margin but
    // not its border, padding or a nested block's margin.
    [Test]
    public void TheMarkerHangsFromTheItemsBorderBoxNotItsContent()
    {
        var page = Layout("<ol><li style='padding-left:10pt;border-left:2pt solid black'>A</li><li style='margin-left:15pt'>B</li>" +
            "<li><div style='margin-left:20pt'>W</div></li></ol>");
        var markers = page.Runs.Where(r => r.Text.EndsWith('.')).ToArray();
        Assert.That(markers.Select(r => r.X), Is.EqualTo(new[]
        {
            Item - ListLayout.Ceil64(3 * Advance), Item + 15 - ListLayout.Ceil64(3 * Advance), Item - ListLayout.Ceil64(3 * Advance)
        }).Within(1e-9));
        Assert.That(Run(page, "A").X, Is.EqualTo(Item + 12).Within(1e-9));
        Assert.That(Run(page, "W").X, Is.EqualTo(Item + 20).Within(1e-9));
    }

    // Chrome's li-font-size probe: the gap is the space of the marker's (the item's) font, not the list's.
    [Test]
    public void TheMarkerUsesTheItemsFontNotTheLists()
    {
        var page = Layout("<ol style='font-size:10pt'><li style='font-size:20pt'>Big</li></ol>");
        Assert.That(Run(page, "1.").X, Is.EqualTo(Item - ListLayout.Ceil64(3 * 12)).Within(1e-9));
        Assert.That(Run(page, "1.").Style.FontSize, Is.EqualTo(20));
    }

    // Chrome's ul-disc, ul-circle and ul-square probes: at 12pt (16px, ascent 13px with the built-in 0.8em) the
    // symbol is 4px square, 15px left of the item and 6px to 2px above the baseline; at 24pt (32px, ascent 26px)
    // 9px square, 24px left and 13px to 4px above it.
    [TestCase("disc", 12, 15, 4, 6)]
    [TestCase("circle", 12, 15, 4, 6)]
    [TestCase("square", 12, 15, 4, 6)]
    [TestCase("disc", 24, 24, 9, 13)]
    public void OutsideSymbolsUseBlinksWholePixelGeometry(string type, double size, int leftPixels, int sidePixels, int risePixels)
    {
        var page = Layout($"<ul style='list-style-type:{type};font-size:{size}pt'><li>A</li></ul>");
        var disc = page.Discs.Single();
        var baseline = Run(page, "A").Baseline;
        var radius = sidePixels * 0.75 / 2;
        Assert.That(disc.Radius, Is.EqualTo(radius).Within(1e-9));
        Assert.That(disc.X - radius, Is.EqualTo(Item - leftPixels * 0.75).Within(1e-9));
        Assert.That(disc.Y + radius, Is.EqualTo(baseline + risePixels * 0.75).Within(1e-9));
    }

    // Chrome's ol-inside and ul-inside probes: inside, a text marker's box (with its space) precedes the text;
    // a symbol sits at the line start and the text follows its side + 1px + 1em, rounded down to 1/64 px.
    [Test]
    public void InsideMarkersAreTheFirstInlineContent()
    {
        var text = Layout("<ol style='list-style-position:inside'><li>A</li></ol>");
        Assert.That(Run(text, "1.").X, Is.EqualTo(Item).Within(1e-9));
        Assert.That(Run(text, "A").X, Is.EqualTo(Item + ListLayout.Ceil64(3 * Advance)).Within(1e-9));
        var symbol = Layout("<ul style='list-style-position:inside'><li>A</li></ul>");
        Assert.That(symbol.Discs.Single().X - symbol.Discs.Single().Radius, Is.EqualTo(Item).Within(1e-9));
        Assert.That(Run(symbol, "A").X, Is.EqualTo(Item + (4 + 1 + 16) * 0.75).Within(1e-9));
    }

    // Chrome's ul-nested-default probe: the third level of unordered lists is square.
    [Test]
    public void ThirdLevelUnorderedListsAreSquare()
    {
        var page = Layout("<ul><li>A<ul><li>B<ul><li>W</li></ul></li></ul></li></ul>");
        Assert.That(page.Discs.Select(d => d.Kind), Is.EqualTo(new[] { ListMarkerKind.Disc, ListMarkerKind.Circle, ListMarkerKind.Square }));
    }

    // Chrome's type-string probes: the string is the whole marker (no suffix is added); an empty string has no marker.
    [Test]
    public void StringMarkersAreTheWholeMarker()
    {
        var page = Layout("<ul style=\"list-style-type:'-'\"><li>A</li></ul><ul style=\"list-style-type:''\"><li>B</li></ul>" +
            "<ul style=\"list-style:inside 'W '\"><li>i</li></ul>");
        Assert.That(Run(page, "-").X, Is.EqualTo(Item - ListLayout.Ceil64(Advance)).Within(1e-9));
        Assert.That(page.Runs.Select(r => r.Text), Is.EqualTo(new[] { "-", "A", "B", "W", "i" }));
        Assert.That(Run(page, "i").X, Is.EqualTo(Item + ListLayout.Ceil64(2 * Advance)).Within(1e-9));
        Assert.That(page.Discs, Is.Empty);
    }

    // Chrome's marker-color, marker-font-size, marker-content-* and marker-one-item probes.
    [Test]
    public void MarkerPseudoElementStylesAndReplacesTheMarker()
    {
        var page = Layout("<style>li::marker{color:#c00000}li.big::marker{font-size:20pt}li.paren::marker{content:'(' counter(list-item) ') '}" +
            "li.none::marker{content:none}</style><ol><li>A</li><li class='big'>B</li><li class='paren'>W</li><li class='none'>i</li></ol>");
        Assert.That(Run(page, "1.").Style.Color, Is.EqualTo(new Rgb(0xc0 / 255d, 0, 0)));
        Assert.That(Run(page, "A").Style.Color, Is.EqualTo(new Rgb(0, 0, 0)));
        Assert.That(Run(page, "2.").X, Is.EqualTo(Item - ListLayout.Ceil64(3 * 12)).Within(1e-9));
        Assert.That(Run(page, "(3)").X, Is.EqualTo(Item - ListLayout.Ceil64(4 * Advance)).Within(1e-9));
        Assert.That(page.Runs.Select(r => r.Text), Is.EqualTo(new[] { "1.", "A", "2.", "B", "(3)", "W", "i" }));
    }

    [Test]
    public void MarkerPseudoElementIgnoresBoxPropertiesAndFailsOnUnmodelledTextProperties()
    {
        Assert.DoesNotThrow(() => Layout("<style>li::marker{padding:4pt;background:red;display:block}</style><ol><li>A</li></ol>"));
        Assert.That(Failure("<style>li::marker{text-transform:uppercase}</style><ol><li>A</li></ol>").Code, Is.EqualTo("FPDF1202"));
        Assert.That(Failure("<style>summary::marker{color:red}</style><details><summary>S</summary></details>").Code, Is.EqualTo("FPDF1201"));
    }

    // Chrome's type-* probes: each predefined style's text, suffix and out-of-range fallback.
    [TestCase(ListMarkerKind.DecimalLeadingZero, -3, "-3. ")]
    [TestCase(ListMarkerKind.DecimalLeadingZero, 0, "00. ")]
    [TestCase(ListMarkerKind.Decimal, -5, "-5. ")]
    [TestCase(ListMarkerKind.LowerAlpha, 0, "0. ")]
    [TestCase(ListMarkerKind.LowerAlpha, 703, "aaa. ")]
    [TestCase(ListMarkerKind.LowerAlpha, 18279, "aaaa. ")]
    [TestCase(ListMarkerKind.LowerGreek, 17, "ρ. ")]
    [TestCase(ListMarkerKind.LowerGreek, 24, "ω. ")]
    [TestCase(ListMarkerKind.LowerGreek, 25, "αα. ")]
    [TestCase(ListMarkerKind.LowerGreek, 0, "0. ")]
    [TestCase(ListMarkerKind.Armenian, 99, "ՂԹ. ")]
    [TestCase(ListMarkerKind.Armenian, 999, "ՋՂԹ. ")]
    [TestCase(ListMarkerKind.Armenian, 1000, "Ռ. ")]
    [TestCase(ListMarkerKind.LowerArmenian, 1, "ա. ")]
    [TestCase(ListMarkerKind.Georgian, 99, "ჟთ. ")]
    [TestCase(ListMarkerKind.Georgian, 1000, "ჩ. ")]
    [TestCase(ListMarkerKind.Georgian, 20000, "20000. ")]
    [TestCase(ListMarkerKind.CjkDecimal, 0, "〇、")]
    [TestCase(ListMarkerKind.CjkDecimal, 10, "一〇、")]
    [TestCase(ListMarkerKind.CjkDecimal, -1, "-1、")]
    [TestCase(ListMarkerKind.CjkEarthlyBranch, 12, "亥、")]
    [TestCase(ListMarkerKind.CjkEarthlyBranch, 13, "一三、")]
    [TestCase(ListMarkerKind.CjkHeavenlyStem, 10, "癸、")]
    [TestCase(ListMarkerKind.CjkHeavenlyStem, 0, "〇、")]
    [TestCase(ListMarkerKind.Hiragana, 46, "ゑ、")]
    [TestCase(ListMarkerKind.Hiragana, 48, "ん、")]
    [TestCase(ListMarkerKind.Hiragana, 100, "いえ、")]
    [TestCase(ListMarkerKind.Hiragana, 0, "0、")]
    [TestCase(ListMarkerKind.Katakana, 47, "ヲ、")]
    [TestCase(ListMarkerKind.HiraganaIroha, 47, "す、")]
    [TestCase(ListMarkerKind.KatakanaIroha, 48, "イイ、")]
    public void PredefinedStylesPrintChromesMarkerText(ListMarkerKind kind, int ordinal, string expected)
        => Assert.That(ListMarkerTypes.MarkerText(kind, ordinal, 0), Is.EqualTo(expected));

    [Test]
    public void ArmenianFromTenThousandFailsExplicitly()
        => Assert.That(Assert.Throws<FactsPdfException>(() => ListMarkerTypes.MarkerText(ListMarkerKind.Armenian, 10000, 7))!.Code,
            Is.EqualTo("FPDF1202"));

    // Chrome's counter-attr and attr-variants probes: attr() prints the attribute (matched ASCII
    // case-insensitively), a missing one prints nothing.
    [Test]
    public void AttrPrintsTheOriginatingElementsAttribute()
    {
        var page = Layout("<style>p{margin:0}p::before{content:attr(title) '/' attr(TITLE) '/' attr(data-missing) '|'}</style><p title='W'>A</p>");
        Assert.That(string.Concat(page.Runs.Select(r => r.Text)), Is.EqualTo("W/W/|A"));
    }
}
