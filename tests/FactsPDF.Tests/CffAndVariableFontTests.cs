using System.Text;
using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// OpenType fonts with CFF outlines (OTTO), plain and CID-keyed, print with the same metrics as their
/// TrueType twins and embed whole as FontFile3/OpenType; variable TrueType fonts print their default
/// instance wherever Chrome would draw that instance, and fail FPDF1502 where Chrome would move an axis.
/// All fonts are synthetic (FontFixture): the same rectangles as glyf outlines or Type 2 charstrings.
/// </summary>
[TestFixture]
public sealed class CffAndVariableFontTests
{
    private static readonly PdfOptions Page = new() { Tagged = false, PageWidth = 300, PageHeight = 300, Margin = 20 };

    private static byte[] Pdf(string html, PdfOptions options)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(html, output, options);
        return output.ToArray();
    }

    private static List<LayoutPage> Layout(string html, PdfOptions options)
        => TextLayout.Layout(HtmlDocumentReader.ReadTree(html, options, default), options, default);

    private static void Fails(string html, PdfOptions options, string code)
        => Assert.That(Assert.Throws<FactsPdfException>(() => Pdf(html, options))!.Code, Is.EqualTo(code));

    private static ushort[] Cids => [.. Enumerable.Range(0, 12).Select(g => (ushort)(g == 0 ? 0 : 100 + g))];

    [Test]
    public void ACffFontHasTheMetricsAndInkBoundsOfItsTrueTypeTwin()
    {
        var trueType = PdfFont.FromBytes(FontFixture.Create());
        var cff = PdfFont.FromBytes(FontFixture.Create(cff: true));
        Assert.That(cff.Cff, Is.Not.Null);
        Assert.That(cff.Cff!.IsCidKeyed, Is.False);
        Assert.That(trueType.Cff, Is.Null);
        foreach (var scalar in new[] { 'A', 'B', ' ', 'i', 'W' })
        {
            var glyph = cff.GlyphFor(scalar);
            Assert.That(glyph, Is.EqualTo(trueType.GlyphFor(scalar)));
            Assert.That(cff.Width1000(glyph), Is.EqualTo(trueType.Width1000(glyph)));
            Assert.That(cff.GlyphVerticalBounds1000(glyph), Is.EqualTo(trueType.GlyphVerticalBounds1000(glyph)), $"'{scalar}'");
        }
        Assert.That(cff.GlyphVerticalBounds1000(cff.GlyphFor('A')), Is.EqualTo((0d, 700d)));
        Assert.That((cff.Ascent1000, cff.Descent1000, cff.XHeight1000, cff.CapHeight1000),
            Is.EqualTo((trueType.Ascent1000, trueType.Descent1000, trueType.XHeight1000, trueType.CapHeight1000)));
    }

    [Test]
    public void CffTextLaysOutExactlyAsTheTrueTypeTwin()
    {
        const string html = "<p>AB iW AB iW AB iW AB iW AB iW AB iW AB iW AB iW AB iW AB iW</p>";
        var cff = Layout(html, Page with { Fonts = [PdfFont.FromBytes(FontFixture.Create(cff: true))] });
        var trueType = Layout(html, Page with { Fonts = [PdfFont.FromBytes(FontFixture.Create())] });
        Assert.That(cff.SelectMany(p => p.Runs).Select(r => (r.Text, r.X, r.Baseline, r.Width)),
            Is.EqualTo(trueType.SelectMany(p => p.Runs).Select(r => (r.Text, r.X, r.Baseline, r.Width))));
    }

    [Test]
    public void ACffFontEmbedsWholeAsAnOpenTypeFontFile3ShownByGlyphIndex()
    {
        var font = PdfFont.FromBytes(FontFixture.Create(cff: true));
        foreach (var subset in new[] { false, true })
        {
            var pdf = Encoding.Latin1.GetString(Pdf("<p>AB</p>", Page with { Fonts = [font], SubsetFonts = subset }));
            Assert.That(pdf, Does.Contain("/Subtype /CIDFontType0 "));
            Assert.That(pdf, Does.Contain("/FontFile3 "));
            Assert.That(pdf, Does.Contain("/Subtype /OpenType"));
            Assert.That(pdf, Does.Not.Contain("/CIDToGIDMap"));
            Assert.That(pdf, Does.Not.Contain("/FontFile2"));
            // Glyphs 2 (A) and 3 (B), 600 units each: CIDs are glyph indices.
            Assert.That(pdf, Does.Contain("/W [2 [600] 3 [600]]"));
            Assert.That(pdf, Does.Contain("<0002> <0041>"));
            Assert.That(pdf, Does.Contain("<0003> <0042>"));
        }
    }

    [Test]
    public void ACidKeyedCffFontIsShownByTheCidsOfItsCharset()
    {
        var font = PdfFont.FromBytes(FontFixture.Create(cff: true, cids: Cids));
        Assert.That(font.Cff!.IsCidKeyed, Is.True);
        Assert.That(font.Cff.CodeFor(font.GlyphFor('A')), Is.EqualTo(102));
        Assert.That(font.GlyphVerticalBounds1000(font.GlyphFor('A')), Is.EqualTo((0d, 700d)));
        var pdf = Encoding.Latin1.GetString(Pdf("<p>AB</p>", Page with { Fonts = [font] }));
        Assert.That(pdf, Does.Contain("/W [102 [600] 103 [600]]"));
        Assert.That(pdf, Does.Contain("<0066> <0041>"));
    }

    [Test]
    public void CffFontsLoadFromWoffToo()
    {
        var woff = FontContainerTests.Woff(FontFixture.Create(cff: true));
        Encoding.ASCII.GetBytes("OTTO").CopyTo(woff, 4); // the WOFF flavor
        Assert.That(PdfFont.FromBytes(woff).Cff, Is.Not.Null);
    }

    [Test]
    public void CffFontsThatCannotPrintAsChromeDoesFail()
    {
        // A FontMatrix that does not scale charstrings to the unitsPerEm of head (2048 here, 1/1000 in the CFF).
        var mismatched = FontFixture.Create(cff: true);
        FontFixture.U16(mismatched, FontFixture.Table(mismatched, "head") + 18, 2048);
        Assert.That(Assert.Throws<FactsPdfException>(() => PdfFont.FromBytes(mismatched))!.Code, Is.EqualTo("FPDF1502"));
        // Variable CFF2 outlines.
        var cff2 = FontFixture.Create(cff: true);
        Rename(cff2, "CFF ", "CFF2");
        Assert.That(Assert.Throws<FactsPdfException>(() => PdfFont.FromBytes(cff2))!.Code, Is.EqualTo("FPDF1502"));
        // An OTTO font without a CFF table is malformed.
        var empty = FontFixture.Create(); Encoding.ASCII.GetBytes("OTTO").CopyTo(empty, 0);
        Assert.That(Assert.Throws<FactsPdfException>(() => PdfFont.FromBytes(empty))!.Code, Is.EqualTo("FPDF1501"));
        // A charstring count that disagrees with maxp.
        var miscounted = FontFixture.Create(cff: true);
        FontFixture.U16(miscounted, FontFixture.Table(miscounted, "maxp") + 4, 13);
        Assert.That(Assert.Throws<FactsPdfException>(() => PdfFont.FromBytes(miscounted))!.Code, Is.EqualTo("FPDF1501"));
    }

    internal static void Rename(byte[] font, string from, string to)
    {
        var count = (font[4] << 8) | font[5];
        for (var at = 12; at < 12 + 16 * count; at += 16)
            if (Encoding.ASCII.GetString(font, at, 4) == from) { Encoding.ASCII.GetBytes(to).CopyTo(font, at); return; }
        throw new InvalidOperationException(from);
    }

    private static PdfFont Variable(params (string Tag, double Minimum, double Default, double Maximum)[] axes)
        => PdfFont.FromBytes(FontFixture.Create(axes: axes));

    [Test]
    public void AVariableFontPrintsItsDefaultInstanceLikeTheStaticFont()
    {
        var variable = Variable(("wght", 100, 400, 900), ("wdth", 75, 100, 125), ("GRAD", -200, 0, 150));
        Assert.That(variable.Axes!.Select(a => a.Tag), Is.EqualTo(new[] { "wght", "wdth", "GRAD" }));
        var fixedFont = PdfFont.FromBytes(FontFixture.Create());
        const string html = "<p>AB iW <span style='font-weight:400;font-stretch:100%'>AB</span></p>";
        // Subsetting keeps no fvar: the embedded default instance is the static font.
        Assert.That(Pdf(html, Page with { Fonts = [variable], SubsetFonts = true }),
            Is.EqualTo(Pdf(html, Page with { Fonts = [fixedFont], SubsetFonts = true })));
    }

    // Chrome sets wght from font-weight, wdth from font-stretch, slnt/ital for italic and oblique text and
    // opsz to the CSS pixel size; any of those off the axis default needs an instance FactsPDF lacks.
    [TestCase("wght", 100, 400, 900, "<p><b>A</b></p>")]
    [TestCase("wght", 100, 400, 900, "<p style='font-weight:300'>A</p>")]
    [TestCase("wdth", 75, 100, 125, "<p style='font-stretch:condensed'>A</p>")]
    [TestCase("slnt", -12, 0, 0, "<p><i>A</i></p>")]
    [TestCase("ital", 0, 0, 1, "<p style='font-style:oblique'>A</p>")]
    [TestCase("opsz", 8, 12, 72, "<p style='font-size:12pt'>A</p>")]
    [TestCase("wght", 100, 300, 900, "<p>A</p>")]
    public void TextThatMovesARegisteredAxisFails(string tag, double minimum, double @default, double maximum, string html)
        => Fails(html, Page with { Fonts = [Variable((tag, minimum, @default, maximum))] }, "FPDF1502");

    // Over-correction guards: at the defaults, and for axes Chrome never sets, the font prints.
    [TestCase("opsz", 8, 12, 72, "<p style='font-size:9pt'>A</p>")]
    [TestCase("GRAD", -200, 0, 150, "<p><b>A</b><i>A</i></p>")]
    [TestCase("slnt", -12, 0, 0, "<p>A</p>")]
    [TestCase("wght", 100, 400, 900, "<p style='font-weight:normal'>A</p>")]
    public void TextAtTheDefaultsOrOnOtherAxesPrints(string tag, double minimum, double @default, double maximum, string html)
        => Assert.That(Pdf(html, Page with { Fonts = [Variable((tag, minimum, @default, maximum))] }), Is.Not.Empty);

    [Test]
    public void AnAtFontFaceRangeThatLeavesOutTheDefaultFails()
    {
        var variable = Variable(("wght", 100, 400, 900));
        var writer = FactsPDF.Pdf.Write().WithFonts(f => f.Regular(PdfFont.FromBytes(FontFixture.Create())))
            .WithFontResource("v.ttf", variable);
        Assert.That(Assert.Throws<FactsPdfException>(() => writer.ToBytes(
            "<style>@font-face{font-family:V;src:url(v.ttf);font-weight:700}p{font-family:V;font-weight:700}</style><p>A</p>"))!.Code,
            Is.EqualTo("FPDF1502"));
        Assert.That(writer.ToBytes("<style>@font-face{font-family:V;src:url(v.ttf);font-weight:100 900}p{font-family:V}</style><p>A</p>"),
            Is.Not.Empty);
    }

    [Test]
    public void AGvarTableNeedsItsFvar()
    {
        var font = FontFixture.Create();
        Rename(font, "post", "gvar");
        Assert.That(Assert.Throws<FactsPdfException>(() => PdfFont.FromBytes(font))!.Code, Is.EqualTo("FPDF1501"));
    }
}
