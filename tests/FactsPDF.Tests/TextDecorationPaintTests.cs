using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>Real searchable-PDF text-decoration paint: line, ink, stroke and layout budgets.</summary>
[TestFixture]
public sealed class TextDecorationPaintTests
{
    private static readonly PdfOptions Page = new()
    {
        PageWidth = 170, PageHeight = 128, Margin = 10
    };

    private static byte[] Pdf(string html, PdfOptions? options = null)
    {
        using var stream = new MemoryStream();
        PdfConverter.Convert(html, stream, options ?? Page);
        return stream.ToArray();
    }

    private static List<LayoutPage> Layout(string html, PdfOptions? options = null)
    {
        var o = options ?? Page;
        return TextLayout.Layout(HtmlDocumentReader.ReadTree(html, o, default), o, default);
    }

    private static void Reject(string html, string code, PdfOptions? options = null)
    {
        using var output = new MemoryStream();
        output.Write("original-pdf-sentinel"u8);
        output.Position = 4;
        var ex = Assert.Throws<FactsPdfException>(() =>
            PdfConverter.Convert(html, output, options ?? Page));
        Assert.That(ex!.Code, Is.EqualTo(code));
        Assert.That(output.ToArray(), Is.EqualTo("original-pdf-sentinel"u8.ToArray()));
        Assert.That(output.Position, Is.EqualTo(4));
    }

    [Test]
    public void DefaultSolidCurrentcolorStillUsesByteIdenticalLegacyRectangle()
    {
        const string legacy = "<p style='color:blue;text-decoration:underline'>AB</p>";
        Assert.That(Pdf(legacy),
            Is.EqualTo(Pdf("<p style='color:blue;text-decoration:underline;" +
                "text-decoration-color:currentcolor;text-decoration-style:solid'>AB</p>")));
        var stream = Encoding.Latin1.GetString(Pdf(legacy));
        Assert.That(stream, Does.Contain("0 0 1 rg "));
        Assert.That(Regex.Count(stream, @" re f Q"), Is.EqualTo(1));
        Assert.That(stream, Does.Not.Contain(" re W n "));
    }

    [TestCase("underline", -0.05)]
    [TestCase("line-through", 0.395)]
    [TestCase("overline", 0.905)]
    public void SolidCustomInkPaintsAtRealFontMeasuredGlyphPosition(string kind, double baselineFactor)
    {
        var html = "<p style='font-size:10pt;color:blue;text-decoration-line:" +
            kind + ";text-decoration-color:red'>AB</p>";
        var glyph = Layout(html).Single().Runs.Single();
        Assert.That(glyph.Width, Is.EqualTo(12).Within(0.000001));
        var pdf = Encoding.Latin1.GetString(Pdf(html));
        var rectY = glyph.Baseline + baselineFactor * glyph.Style.FontSize - 0.3;
        var rectText = glyph.X.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)
            + " " + rectY.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)
            + " 12 0.6 re f Q";
        Assert.That(pdf, Does.Contain("1 0 0 rg " + rectText));
        Assert.That(pdf, Does.Contain("0 0 1 rg "));
        Assert.That(pdf, Does.Contain("<4142> Tj ET"));
    }

    [Test]
    public void AnOutsideListMarkerTakesNoLineFromItsList()
    {
        const string list = "<ol style='padding-left:40px;text-decoration:underline'><li style='list-style-position:{0}'>AB</li></ol>";
        Assert.That(Regex.Count(Encoding.Latin1.GetString(Pdf(list.Replace("{0}", "outside"))), " re f Q"), Is.EqualTo(1));
        Assert.That(Regex.Count(Encoding.Latin1.GetString(Pdf(list.Replace("{0}", "inside"))), " re f Q"), Is.EqualTo(2));
    }

    [Test]
    public void AnInheritedLineKeepsTheThicknessOfTheTextThatDeclaredIt()
    {
        var options = Page with { Fonts = [PdfFont.FromBytes(FontFixture.Create())] };
        var pdf = Encoding.Latin1.GetString(Pdf("<p style='font-size:30pt;text-decoration:underline'>A<span>A</span><span style='font-size:15pt'>A</span></p>", options));
        var lines = Regex.Matches(pdf, @" ([\d.]+) [\d.]+ ([\d.]+) re f Q").Select(m => (m.Groups[1].Value, m.Groups[2].Value)).ToArray();
        Assert.That(lines, Has.Length.EqualTo(3));
        Assert.That(lines, Is.All.EqualTo((lines[0].Item1, "3")));
    }

    [TestCase("dashed", "] 0 d ")]
    [TestCase("dotted", "] 0 d ")]
    public void PatternedTextRuleUsesClippedPdfStrokeAndNotAFakeTextRun(string stroke, string marker)
    {
        var html = "<p style='font-size:10pt;text-decoration:overline " +
            stroke + " #ff0000'>ABCD</p>";
        var run = Layout(html).Single().Runs.Single();
        var data = Encoding.Latin1.GetString(Pdf(html));
        Assert.That(data, Does.Contain("1 0 0 RG "));
        Assert.That(data, Does.Contain(marker));
        Assert.That(data, Does.Contain(" re W n "));
        Assert.That(data, Does.Contain(" l S Q"));
        Assert.That(data, Does.Not.Contain(" re f Q"));
        Assert.That(data, Does.Contain("<41424344> Tj ET"));
        Assert.That(run.Width, Is.EqualTo(24).Within(0.000001));
        Assert.That(Pdf(html), Is.Not.EqualTo(Pdf("<p>ABCD</p>")));
    }

    // Measured in Chrome 159: an underline 28px long.
    [TestCase("dotted", 1, "[0.75 0.75] 0 d ")]
    [TestCase("dotted", 3, "[2.25 2.25] 0 d ")]
    [TestCase("dotted", 4, "1 J [0.001 ")]
    [TestCase("dashed", 1, "[2.25 1.5] 0 d ")]
    [TestCase("dashed", 2, "[4.5 3.75] 0 d ")]
    [TestCase("dashed", 3, "[4.5 1] 0 d ")]
    [TestCase("dashed", 6, "[8.4 4.2] 0 d ")]
    public void PatternedLinesHaveTheDashesAndDotsOfABorder(string style, int thickness, string pattern)
    {
        // Seven Courier letters of 3pt from x = 26.25pt, which is 35px.
        var pdf = Encoding.Latin1.GetString(Pdf("<p style='margin:0;font-size:5pt;text-decoration:underline " + style
            + " #ff0000;text-decoration-thickness:" + thickness + "px'>AAAAAAA</p>", Page with { Margin = 20.25 }));
        Assert.That(pdf, Does.Contain(pattern));
        Assert.That(pdf, Does.Contain(" 26.25 "));
    }

    [Test]
    public void ShorthandResetsOmittedInkAndPatternAndLonghandsCascadeIndependently()
    {
        var reset = Pdf("<p style='text-decoration:underline;text-decoration-color:red;" +
            "text-decoration-style:dotted;text-decoration:overline'>AB</p>");
        Assert.That(reset, Is.EqualTo(Pdf("<p style='text-decoration-line:overline'>AB</p>")));

        var sheet = "<style>.flag{text-decoration-color:blue!important;" +
            "text-decoration-style:dashed}p.flag{text-decoration:underline dotted red}</style>";
        var actual = Pdf(sheet + "<p class='flag'>AB</p>");
        var expected = Pdf("<p style='text-decoration-line:underline;" +
            "text-decoration-style:dotted;text-decoration-color:blue'>AB</p>");
        Assert.That(actual, Is.EqualTo(expected));
    }

    [Test]
    public void CssWideKeywordsResetOrInheritInkAndStrokeOnInlineRuns()
    {
        var initial = Pdf("<p style='color:blue;text-decoration:underline;" +
            "text-decoration-color:red;text-decoration-style:dotted'>" +
            "<span style='text-decoration-color:initial;text-decoration-style:initial'>AB</span></p>");
        var expected = Pdf("<p style='color:blue;text-decoration:underline;" +
            "text-decoration-color:red;text-decoration-style:dotted'>" +
            "<span style='text-decoration-color:currentcolor;text-decoration-style:solid'>AB</span></p>");
        Assert.That(initial, Is.EqualTo(expected));

        var inherited = Pdf("<p style='text-decoration:underline dashed red'>" +
            "<span style='text-decoration-color:inherit;text-decoration-style:inherit'>AB</span></p>");
        var direct = Pdf("<p style='text-decoration:underline dashed red'><span>AB</span></p>");
        Assert.That(inherited, Is.EqualTo(direct));
    }

    [Test]
    public void TrueTypeInlineSpansAndLongReportKeepRealGlyphAdvanceAndPagedStroke()
    {
        var font = PdfFont.FromBytes(FontFixture.Create());
        var options = Page with { PageWidth = 96, PageHeight = 128, Margin = 8, Fonts = [font] };
        var sample = "<p style='font-size:10pt;text-decoration:underline dashed red'>" +
            "A<span style='text-decoration-color:blue'>B</span>A</p>";
        var runs = Layout(sample, options).Single().Runs;
        Assert.That(runs.Select(r => r.Text), Is.EqualTo(new[] { "A", "B", "A" }));
        Assert.That(runs.All(r => ReferenceEquals(r.Font, font)), Is.True);
        Assert.That(runs[1].X, Is.EqualTo(runs[0].X + runs[0].Width).Within(0.000001));
        Assert.That(runs[2].X, Is.EqualTo(runs[1].X + runs[1].Width).Within(0.000001));
        var pdf = Encoding.Latin1.GetString(Pdf(sample, options));
        Assert.That(Regex.Count(pdf, @" re W n "), Is.EqualTo(3));

        var html = string.Concat(Enumerable.Repeat(
            "<p style='font-size:10pt;margin-bottom:0pt;text-decoration:underline dotted red'>ABA</p>", 45));
        var pages = Layout(html, options);
        Assert.That(pages.Count, Is.GreaterThan(2));
        var expectedCount = pages.Sum(p => p.Runs.Count(r => r.Style.Decoration != TextDecoration.None));
        var paged = Encoding.Latin1.GetString(Pdf(html, options));
        Assert.That(Regex.Count(paged, @" re W n "), Is.EqualTo(expectedCount));
    }

    // Chrome's printed line centres in CSS pixels, read from its PDF output for DejaVu Sans (ascent 0.928em).
    [TestCase("underline", 16, null, -1.5, 1)]
    [TestCase("underline", 24, null, -3, 2)]
    [TestCase("underline", 16, 5, -5.5, 5)]
    [TestCase("line-through", 12, null, 3.5, 1)]
    [TestCase("line-through", 16, null, 5.5, 1)]
    [TestCase("line-through", 24, null, 8, 2)]
    [TestCase("line-through", 16, 5, 4.5, 5)]
    [TestCase("overline", 16, null, 15.5, 1)]
    [TestCase("overline", 40, null, 39, 4)]
    [TestCase("overline", 24, 5, 24.5, 5)]
    public void EmbeddedFaceDecorationMatchesLinesReadFromChrome(string kind, double fontPixels, double? thicknessPixels, double centre, double thickness)
    {
        var line = kind switch
        {
            "underline" => TextDecoration.Underline,
            "overline" => TextDecoration.Overline,
            _ => TextDecoration.LineThrough
        };
        var actual = PdfPaintSerializer.ChromeDecoration(line, fontPixels * 0.75, 0.928, thicknessPixels * 0.75, fontPixels * 0.75);
        Assert.That(actual.Centre, Is.EqualTo(centre * 0.75).Within(1e-9));
        Assert.That(actual.Thickness, Is.EqualTo(thickness * 0.75).Within(1e-9));
    }

    [TestCase("underline", -1.125, 0.75)]
    [TestCase("line-through", 2.625, 0.75)]
    [TestCase("overline", 8.625, 0.75)]
    public void EmbeddedFaceDecorationDefaultsFollowChromeGeometry(string kind, double expectedCentre, double expectedThickness)
    {
        var font = PdfFont.FromBytes(FontFixture.Create());
        var options = Page with { PageWidth = 170, PageHeight = 128, Margin = 10, Fonts = [font] };
        const string html = "<p style='font-size:10pt;color:blue;text-decoration-line:KIND;text-decoration-color:red'>AB</p>";
        var run = Layout(html.Replace("KIND", kind), options).Single().Runs.Single();
        LineSnapping.Snap([run], options.PageHeight); // the writer paints the snapped baseline
        var pdf = Encoding.Latin1.GetString(Pdf(html.Replace("KIND", kind), options));
        var y = run.Baseline + expectedCentre - expectedThickness / 2;
        var rect = run.X.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + " "
            + y.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + " 12 "
            + expectedThickness.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + " re f Q";
        Assert.That(pdf, Does.Contain("1 0 0 rg " + rect));
    }

    [Test]
    public void DeprecatedBlinkIsIgnoredAndErrorMarkersPaintWavyStrokes()
    {
        Assert.That(Pdf("<p style='text-decoration-line:underline blink'>AB</p>"),
            Is.EqualTo(Pdf("<p style='text-decoration-line:underline'>AB</p>")));
        Assert.That(Pdf("<p style='text-decoration-line:underline overline line-through blink'>AB</p>"),
            Is.EqualTo(Pdf("<p style='text-decoration-line:underline overline line-through'>AB</p>")));
        var grammar = Encoding.Latin1.GetString(Pdf("<p style='text-decoration-line:grammar-error'>AB</p>"));
        Assert.That(grammar, Does.Contain("0.753 0.753 0.753 RG "));
        Assert.That(grammar, Does.Contain(" c S Q"));
        Assert.That(grammar, Does.Not.Contain(" re f Q"));
        var spelling = Encoding.Latin1.GetString(Pdf("<p style='text-decoration-line:spelling-error'>AB</p>"));
        Assert.That(spelling, Does.Contain("1 0 0 RG "));
        Assert.That(spelling, Does.Contain(" c S Q"));
        Assert.That(spelling, Is.Not.EqualTo(grammar));
    }

    [TestCase("text-decoration:underline wavy", "FPDF1202")]
    [TestCase("text-decoration:underline dashed dotted", "FPDF1202")]
    [TestCase("text-decoration:underline red blue", "FPDF1202")]
    [TestCase("text-decoration:underline line-through underline", "FPDF1202")]
    [TestCase("text-decoration:none red", "FPDF1202")]
    [TestCase("text-decoration-style:double", "FPDF1202")]
    [TestCase("text-decoration:underline dashed rgba(255,0,0,none)", "FPDF1202")]
    public void UnsupportedDecorationValuesFailEvenInUnmatchedRulesWithoutTouchingDestination(string css, string code)
        => Reject("<style>.absent{" + css + "}</style><p>Safe output</p>", code);

    [TestCase("text-decoration-style:dotted")]
    [TestCase("text-decoration-color:red")]
    [TestCase("text-decoration-line:overline")]
    [TestCase("text-decoration:underline dashed red")]
    public void DecorationStylesOnStandaloneImagesAreNotSilentlyAccepted(string declaration)
        => Reject("<img src='brand' style='" + declaration + "'>", "FPDF1201");

    [Test]
    public void OneStrokeConsumesOneRealDisplayCommandAndProtectsOriginalFile()
    {
        const string html = "<p style='text-decoration:overline dotted red'>AB</p>";
        Reject(html, "FPDF1401", Page with { MaxDisplayCommands = 1 });
        Assert.That(Pdf(html, Page with { MaxDisplayCommands = 2 }), Is.Not.Empty);
    }
}

