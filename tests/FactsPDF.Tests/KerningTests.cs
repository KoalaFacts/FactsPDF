using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// Kerning and default ligatures as Chrome applies them in print (HarfBuzz through Blink), pinned to the Chrome 158
/// reference pack for wave C5 (DejaVu Sans; Chrome writes CSS pixels, 1px = 0.75pt). The fixture font copies DejaVu
/// Sans's advances and kerning pairs for the glyphs used, so the expected numbers are Chrome's own measurements:
/// a pair's kerning is its font units times the size over 2048 (AV: -131/2048 x 12pt = -0.767578125pt).
/// Chrome snaps the end of an inline fragment to 1/64 px; FactsPDF does not, so positions after an element
/// boundary that Chrome does not kern across may differ by up to 0.0117pt (<see cref="Snapped"/>).
/// </summary>
[TestFixture]
public sealed class KerningTests
{
    private static readonly PdfFont Classes = PdfFont.FromBytes(KerningFontFixture.Create());
    private static readonly TextStyle Style = new(12, 1.2, new Rgb(0, 0, 0), TextAlignment.Left);
    private const string Sheet = "<style>html,body{margin:0}p{margin:0}</style>";
    private const double Snapped = 0.75 / 64 + 1e-6;

    private static PdfOptions Options(PdfFont font, bool subset = true) => new()
    { Tagged = false, Fonts = [font], PageWidth = 400, PageHeight = 300, Margin = 20, SubsetFonts = subset };

    private static PlacedText[] Runs(string body, PdfFont? font = null) =>
        [.. TableLayoutTests.Layout(Sheet + body, Options(font ?? Classes)).SelectMany(page => page.Runs)];

    private static string Pdf(string body, PdfFont? font = null, bool subset = true) =>
        Encoding.Latin1.GetString(TableLayoutTests.Pdf(Sheet + body, Options(font ?? Classes, subset)));

    private static double Px(double pixels) => pixels * 0.75;

    private static PdfFont Font(KerningFontFixture.Kerning kerning) => PdfFont.FromBytes(KerningFontFixture.Create(kerning));

    // pairs-12 and kern-table-font: "AVAVAVAVAV" spans 20.249999..95.431637pt and "Facilities" 20.249999..71.677731pt;
    // the GPOS class pairs, GPOS glyph pairs and the legacy kern table (no GPOS) all give Chrome's widths.
    [TestCase("gpos-classes")]
    [TestCase("gpos-pairs")]
    [TestCase("kern-table")]
    [TestCase("kern-table-beside-gpos")]
    public void KernedWordsAreAsWideAsInChrome(string table)
    {
        var font = Font(table switch
        {
            "gpos-classes" => KerningFontFixture.Kerning.GposClasses,
            "gpos-pairs" => KerningFontFixture.Kerning.GposPairs,
            "kern-table" => KerningFontFixture.Kerning.LegacyKernTable,
            _ => KerningFontFixture.Kerning.LegacyKernTableBesideGpos,
        });
        Assert.That(Runs("<p>AVAVAVAVAV</p>", font).Single().Width, Is.EqualTo(95.431637 - 20.249999).Within(1e-5));
        Assert.That(Runs("<p>Facilities</p>", font).Single().Width, Is.EqualTo(71.677731 - 20.249999).Within(1e-5));
        // pairs-12 line 1: from the A of "AV" to the a of "Fa".
        Assert.That(Runs("<p>AV To Wa Ty LT P. Fa</p>", font).Single().Width, Is.EqualTo(137.132807 - 20.249999).Within(1e-5));
    }

    // A font without kerning or ligature data keeps every advance (and its byte-identical Tj output).
    [Test]
    public void FontsWithoutLayoutTablesAreNotShaped()
    {
        var plain = Font(KerningFontFixture.Kerning.None);
        Assert.That(Runs("<p>AVAVAVAVAV</p>", plain).Single().Width, Is.EqualTo(10 * 1401 / 2048d * 12).Within(1e-9));
        Assert.That(Pdf("<p>AVAV</p>", PdfFont.FromBytes(KerningFontFixture.Create(KerningFontFixture.Kerning.None, ligatures: false))), Does.Not.Contain("TJ"));
    }

    // Kerning is written as TJ adjustments: the pair's kerning in thousandths of the font size, of opposite sign.
    [Test]
    public void KerningIsWrittenAsTextAdjustments()
    {
        var pdf = Pdf("<p>AV To Fa</p>");
        Assert.That(pdf, Does.Contain("> 63.964844 <"), "AV: 131/2048 of an em");
        Assert.That(pdf, Does.Contain("> 169.921875 <"), "To: 348/2048 of an em");
        Assert.That(pdf, Does.Contain("> 91.796875 <"), "Fa: 188/2048 of an em");
        Assert.That(pdf, Does.Contain("] TJ ET"));
    }

    // kerning-none / kerning-normal / kerning-auto: none drops every pair; normal and auto kern like the default.
    [TestCase("none", 10 * 1401 / 2048d * 12)]
    [TestCase("normal", 95.431637 - 20.249999)]
    [TestCase("auto", 95.431637 - 20.249999)]
    public void FontKerningKeywords(string keyword, double width)
    {
        Assert.That(Runs($"<p style=\"font-kerning:{keyword}\">AVAVAVAVAV</p>").Single().Width, Is.EqualTo(width).Within(1e-5));
        if (keyword == "none") Assert.That(Pdf($"<p style=\"font-kerning:{keyword}\">AVAV</p>"), Does.Not.Contain("TJ"));
    }

    // The font shorthand resets font-kerning to auto; otherwise it is inherited.
    [Test]
    public void FontShorthandResetsFontKerning()
    {
        Assert.That(Runs("<div style=\"font-kerning:none\"><p>AVAV</p></div>").Single().Width, Is.EqualTo(4 * 1401 / 2048d * 12).Within(1e-9));
        Assert.That(Runs("<div style=\"font-kerning:none\"><p style=\"font:12pt serif\">AVAV</p></div>").Single().Width,
            Is.EqualTo((3 * 1270 + 1401) / 2048d * 12).Within(1e-9));
    }

    // liga, input and kern-table-font: "office" draws the ffi ligature (74.044919..106.968746pt in input); "ff."
    // draws the ff ligature, which no pair kerns, while "f." keeps the f. pair.
    [Test]
    public void DefaultLigaturesJoinFfi()
    {
        var shaped = TextShaping.ShapeRun(Classes, Style, "office");
        Assert.That(shaped.Select(g => g.LigatureTail), Is.EqualTo(new[] { false, false, true, true, false, false }));
        Assert.That(shaped[1].GlyphId, Is.EqualTo(23), "the ffi glyph");
        Assert.That(Runs("<p>office</p>").Single().Width, Is.EqualTo(106.968746 - 74.044919).Within(1e-5));
        Assert.That(Runs("<p>ff.</p>").Single().Width, Is.EqualTo((1411 + 651) / 2048d * 12).Within(1e-9));
        Assert.That(Runs("<p>f.</p>").Single().Width, Is.EqualTo((721 - 149 + 651) / 2048d * 12).Within(1e-9));
    }

    // Text extraction: the ligature's code maps back to the three letters it joins.
    [TestCase(true)]
    [TestCase(false)]
    public void LigatureCodesMapToTheirLetters(bool subset)
    {
        var pdf = Pdf("<p>office fi</p>", subset: subset);
        Assert.That(Regex.IsMatch(pdf, @"<[0-9A-F]{4}> <006600660069>"), Is.True, "ffi");
        Assert.That(Regex.IsMatch(pdf, @"<[0-9A-F]{4}> <00660069>"), Is.True, "fi");
    }

    // letter-spacing: Chrome keeps kerning and turns ligatures off (A advances 12.5885315px = 7.44140625pt + 2pt);
    // letter-spacing:0 keeps them. The run is 130.783pt wide in Chrome (the sum of its Td operators).
    [Test]
    public void LetterSpacingKeepsKerningAndDropsLigatures()
    {
        Assert.That(TextShaping.ShapeRun(Classes, Style with { LetterSpacing = 2 }, "office").Any(g => g.LigatureTail), Is.False);
        Assert.That(TextShaping.ShapeRun(Classes, Style with { LetterSpacing = 0 }, "office").Count(g => g.LigatureTail), Is.EqualTo(2));
        Assert.That(Runs("<p style=\"letter-spacing:2pt\">AVAVAV To office</p>").Single().Width, Is.EqualTo(Px(174.3774517)).Within(1e-3));
    }

    // rendering-speed: text-rendering:optimizeSpeed keeps kerning and drops the ligatures; the other keywords change nothing.
    [TestCase("optimizeSpeed", (5211 + 651 + 903 + 1253 + 651 + 1253 + 721 + 721 + 569 + 1126 + 1260) / 2048d * 12)]
    [TestCase("optimizeLegibility", (5211 + 651 + 903 + 1253 + 651 + 1253 + 1980 + 1126 + 1260) / 2048d * 12)]
    [TestCase("geometricPrecision", (5211 + 651 + 903 + 1253 + 651 + 1253 + 1980 + 1126 + 1260) / 2048d * 12)]
    public void TextRenderingSpeedDropsLigatures(string keyword, double width)
    {
        Assert.That(Runs($"<p style=\"text-rendering:{keyword}\">AVAV To office</p>").Single().Width, Is.EqualTo(width).Within(1e-9));
    }

    // span-color, span-size, span-padding, span-background: the same font kerns across an element boundary, a box
    // edge that takes room or another size does not.
    [TestCase("A<span style=\"color:#c00\">V</span>A", 9.921875, 9.921875, 0)]
    [TestCase("A<span style=\"background:#ff0\">V</span>A", 9.921875, 9.921875, 0)]
    [TestCase("A<span style=\"font-size:13pt\">V</span>A", 10.953125, 11.859375, Snapped)]
    [TestCase("A<span style=\"padding-left:3pt\">V</span>A", 14.953125, 9.921875, Snapped)]
    [TestCase("A<b>V</b>A", 10.953125, 10.953125, Snapped)]
    public void KerningAcrossElementBoundaries(string html, double vPixels, double aPixels, double tolerance)
    {
        var runs = Runs($"<p>{html}</p>");
        Assert.That(runs, Has.Length.EqualTo(3));
        Assert.That(runs[1].X - runs[0].X, Is.EqualTo(Px(vPixels)).Within(tolerance + 1e-9));
        Assert.That(runs[2].X - runs[1].X, Is.EqualTo(Px(aPixels)).Within(tolerance + 1e-9));
    }

    // invisibles: a soft hyphen and a wbr are stepped over, so A and V still kern.
    [Test]
    public void DefaultIgnorablesDoNotStopKerning()
    {
        Assert.That(Runs("<p>A&shy;V</p>").Single().Width, Is.EqualTo(Px(9.921875 + 10.9453125)).Within(1e-9));
        var split = Runs("<p>A<wbr>V</p>");
        Assert.That(split[1].X - split[0].X, Is.EqualTo(Px(9.921875)).Within(1e-9));
    }

    // liga-joiners: U+200C stops the fi ligature (i follows f's full 5.6328125px advance); a soft hyphen does not
    // stop ffi.
    [Test]
    public void NonJoinerStopsALigature()
    {
        var runs = Runs("<p>f&zwnj;i</p>");
        Assert.That(runs, Has.Length.EqualTo(2));
        Assert.That(runs[1].X - runs[0].X, Is.EqualTo(Px(5.6328125)).Within(1e-9));
        Assert.That(Runs("<p>of&shy;fice</p>").Single().Width, Is.EqualTo((1253 + 1980 + 1126 + 1260) / 2048d * 12).Within(1e-9));
    }

    // liga-span: Chrome joins f and i across elements that paint differently and draws the ligature in the first
    // element's colour; FactsPDF refuses rather than drawing either side wrong.
    [Test]
    public void LigatureAcrossDifferentlyPaintedElementsFails()
    {
        var error = Assert.Throws<FactsPdfException>(() => Runs("<p>of<span style=\"color:#c00\">f</span>ice</p>"));
        Assert.That(error!.Code, Is.EqualTo("FPDF1305"));
        Assert.That(error.Message, Does.Contain("&zwnj;"));
    }

    // fake-bold and fake-italic: synthesized styles kern inside themselves (fake-bold line 2: 92.328125px).
    [TestCase("b")]
    [TestCase("i")]
    public void SynthesizedStylesKern(string element)
    {
        Assert.That(Runs($"<p><{element}>AVAV To Wa</{element}></p>").Single().Width, Is.EqualTo(Px(92.328125)).Within(1e-9));
    }

    // uppercase: text-transform applies before kerning, so "wave tea lt" kerns W-A, A-V and L-T (103.40625px).
    [Test]
    public void TextTransformAppliesBeforeKerning()
    {
        Assert.That(Runs("<p style=\"text-transform:uppercase\">wave tea lt</p>").Single().Width, Is.EqualTo(Px(103.40625)).Within(1e-9));
    }

    // break-all-60 and break-all-61: Chrome measures with kerning, then shapes the line's end again without the pair
    // that the break splits. At 60pt the first line's eighth glyph then overflows (60.30pt), so the break moves back
    // and the line keeps seven glyphs; later lines start inside a kerned pair with no safe break before their end, so
    // Chrome keeps eight glyphs (60.30pt). At 61pt every line keeps eight.
    [TestCase(60, new[] { "AVAVAVA", "VAVAVAVA", "VAVAVAVA", "V" }, new[] { 73.107419 - 20.249999, 80.548825 - 20.249999, 80.548825 - 20.249999, 28.458983 - 20.249999 })]
    [TestCase(61, new[] { "AVAVAVAV", "AVAVAVAV", "AVAVAVAV" }, new[] { 80.548825 - 20.249999, 80.548825 - 20.249999, 80.548825 - 20.249999 })]
    public void BreakingInsideKernedTextReshapesTheLineEnd(int width, string[] lines, double[] widths)
    {
        var runs = Runs($"<p style=\"width:{width}pt;word-break:break-all\">AVAVAVAVAVAVAVAVAVAVAVAV</p>");
        Assert.That(runs.Select(r => r.Text), Is.EqualTo(lines));
        for (var i = 0; i < lines.Length; i++) Assert.That(runs[i].Width, Is.EqualTo(widths[i]).Within(1e-5), lines[i]);
    }

    // justify: the extra space goes between the kerned words; "To" starts 20.580722pt after "AV" in Chrome, whose
    // expansion is rounded to layout units (within 0.002pt).
    [Test]
    public void JustifiedTextKeepsKerning()
    {
        var runs = Runs("<p style=\"width:200pt;text-align:justify\">AV To Wa Ty LT P. Fa AVAV To Wa Ty LT P. Fa AVAV To Wa Ty</p>");
        var first = runs.Where(r => r.Baseline == runs[0].Baseline).ToArray();
        var to = first.First(r => r.Text.StartsWith("To", StringComparison.Ordinal));
        Assert.That(to.X - first[0].X, Is.EqualTo(40.830721 - 20.249999).Within(0.002));
        Assert.That(first[^1].Text.TrimEnd(), Does.EndWith("Wa"));
    }

    // table-intrinsic: an automatic table's max-content width holds the kerning; the second cell starts 82.484375px
    // after the first.
    [Test]
    public void IntrinsicWidthsHoldKerning()
    {
        var runs = Runs("<table style=\"border-collapse:collapse\"><tr><td style=\"padding:0\">AVAVAV To</td><td style=\"padding:0\">|</td></tr></table>");
        var bar = runs.Single(r => r.Text == "|");
        var text = runs.First(r => r.Text.StartsWith("AV", StringComparison.Ordinal));
        Assert.That(bar.X - text.X, Is.EqualTo(Px(82.484375)).Within(Snapped));
    }

    [TestCase("word-break:break-all")]
    [TestCase("overflow-wrap:break-word")]
    public void BreakingALigaturePicksTheLongestReshapedPrefixThatFits(string wrapping)
    {
        var runs = Runs($"<p style=\"width:9pt;{wrapping}\">ffi</p>");
        Assert.That(runs.Select(r => r.Text), Is.EqualTo(new[] { "ff", "i" }));
        var beforeHead = Runs($"<p style=\"width:16pt;{wrapping}\">affi</p>");
        Assert.That(beforeHead.Select(r => r.Text), Is.EqualTo(new[] { "aff", "i" }));
        var fallBack = Runs($"<p style=\"width:9pt;{wrapping}\">affi</p>");
        Assert.That(fallBack.Select(r => r.Text), Is.EqualTo(new[] { "a", "ff", "i" }));
    }
}
