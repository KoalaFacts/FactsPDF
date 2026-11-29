using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>Computed CSS line heights must affect actual line-box/page geometry.</summary>
[TestFixture]
public sealed class LineHeightUnitsTests
{
    private static readonly PdfOptions Options = new()
    {
        PageWidth = 300, PageHeight = 400, Margin = 20
    };

    private static List<Paragraph> Read(string css, string content)
        => HtmlDocumentReader.Read(
            "<style>" + css + "</style><body>" + content + "</body>",
            Options, CancellationToken.None);

    private static byte[] Pdf(string html)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(html, output, Options);
        return output.ToArray();
    }

    private static void Reject(string css)
    {
        using var existing = new MemoryStream();
        existing.Write("existing-target"u8);
        existing.Position = 4;
        var failure = Assert.Throws<FactsPdfException>(
            () => PdfConverter.Convert(css, existing, Options));
        Assert.That(failure!.Code, Is.EqualTo("FPDF1202"));
        Assert.That(existing.ToArray(), Is.EqualTo("existing-target"u8.ToArray()));
        Assert.That(existing.Position, Is.EqualTo(4));
    }

    [Test]
    public void PercentAndEmResolveToElementComputedFontSizeThenInheritAbsoluteLeading()
    {
        var paragraphs = Read(
            "body{font-size:16pt;line-height:150%}" +
            "p{font-size:12pt}p.compact{line-height:1.5em}" +
            "p span{font-size:24pt}",
            "<p>First <span>Big</span></p><p class=compact>Second <span>Large</span></p>");
        Assert.That(paragraphs, Has.Count.EqualTo(2));
        Assert.That(paragraphs[0].Style.FontSize, Is.EqualTo(12));
        Assert.That(paragraphs[0].Style.AbsoluteLineHeight, Is.EqualTo(24).Within(0.000001));
        Assert.That(paragraphs[0].Runs.Single(r => r.Text == "Big").Style.AbsoluteLineHeight,
            Is.EqualTo(24).Within(0.000001));
        Assert.That(paragraphs[1].Style.AbsoluteLineHeight, Is.EqualTo(18).Within(0.000001));
        Assert.That(paragraphs[1].Runs.Single(r => r.Text == "Large").Style.AbsoluteLineHeight,
            Is.EqualTo(18).Within(0.000001));
    }

    [Test]
    public void UnitlessLeadingStillScalesWithDescendantsFontSizes()
    {
        var paragraphs = Read(
            "body{font-size:16pt;line-height:1.5}p{font-size:12pt}p span{font-size:24pt}",
            "<p>Body <span>Large</span></p>");
        Assert.That(paragraphs[0].Style.AbsoluteLineHeight, Is.Null);
        Assert.That(paragraphs[0].Style.LineHeight, Is.EqualTo(1.5));
        var large = paragraphs[0].Runs.Single(r => r.Text == "Large").Style;
        Assert.That(large.AbsoluteLineHeight, Is.Null);
        Assert.That(large.FontSize * large.LineHeight, Is.EqualTo(36));
    }

    [Test]
    public void PercentAndPhysicalPointLeadingProduceByteEqualPdfsButNotUnitlessInheritance()
    {
        const string body = "<body><p>First line<br>Second <span>Large font</span> and more</p>"
            + "<p>Follow-up</p></body>";
        const string prefix = "<style>body{font-size:12pt}p{font-size:12pt;"
            + "margin-bottom:0}p span{font-size:18pt}";
        var percent = Pdf(prefix + "p{line-height:150%}</style>" + body);
        var absolute = Pdf(prefix + "p{line-height:18pt}</style>" + body);
        var unitless = Pdf(prefix + "p{line-height:1.5}</style>" + body);
        Assert.That(percent, Is.EqualTo(absolute));
        Assert.That(percent, Is.Not.EqualTo(unitless),
            "Inherited absolute leading must not scale with a child font.");
    }

    [Test]
    public void ActualPdfBaselinesRespectInheritedPercentRatherThanUnitlessLineSpacing()
    {
        static double Distance(string declaration)
        {
            var paragraphs = Read("body{font-size:16pt;line-height:" + declaration + "}" +
                "p{font-size:12pt;margin-bottom:0}", "<p>First<br>Second</p>");
            var lines = TextLayout.Layout(paragraphs, Options, CancellationToken.None)[0].Runs;
            Assert.That(lines, Has.Count.EqualTo(2));
            return Math.Abs(lines[0].Baseline - lines[1].Baseline);
        }
        Assert.That(Distance("150%"), Is.EqualTo(24).Within(0.000001));
        Assert.That(Distance("1.5"), Is.EqualTo(18).Within(0.000001));
        Assert.That(Distance("24pt"), Is.EqualTo(24).Within(0.000001));
    }

    [Test]
    public void CssWideKeywordsCopyOrResetBothLeadingRepresentations()
    {
        var p = Read("body{font-size:12pt;line-height:24pt}p{font-size:24pt}" +
            "p.inherit{line-height:inherit}p.unset{line-height:unset}" +
            "p.initial{line-height:initial}p.normal{line-height:normal}",
            "<p class=inherit>Inherited</p><p class=unset>Unset</p>" +
            "<p class=initial>Initial</p><p class=normal>Normal</p>");
        Assert.That(p[0].Style.AbsoluteLineHeight, Is.EqualTo(24));
        Assert.That(p[1].Style.AbsoluteLineHeight, Is.EqualTo(24));
        Assert.That(p[2].Style.AbsoluteLineHeight, Is.Null);
        // initial and normal are the font-metrics line height, not the old 1.2 multiplier.
        Assert.That(p[2].Style.LineHeight, Is.EqualTo(TextStyle.NormalLineHeight));
        Assert.That(p[3].Style.AbsoluteLineHeight, Is.Null);
        Assert.That(p[3].Style.LineHeight, Is.EqualTo(TextStyle.NormalLineHeight));
    }

    [TestCase("-20%")]
    [TestCase("-2mm")]
    [TestCase("-1")]
    [TestCase("-0.5em")]
    [TestCase("-1lh")]
    [TestCase("2deg")]
    [TestCase("env(x)")]
    public void UnsupportedOrUnboundedLeadingCannotChangeExistingOutput(string value)
        => Reject("<p style='line-height:" + value + "'>Protected</p>");

    [Test]
    public void ValidSmallRelativeHeightUsesActualComputedFontSizeNotValidationStyle()
    {
        var paragraphs = Read(
            "body{font-size:30pt}p{line-height:0.005em}",
            "<p>Actual computed line height</p>");
        Assert.That(paragraphs, Has.Count.EqualTo(1));
        Assert.That(paragraphs[0].Style.AbsoluteLineHeight,
            Is.EqualTo(0.15).Within(0.000001));

        // Any non-negative line height is valid, as in Chrome, however small the computed font.
        var small = Read("body{font-size:12pt}p{line-height:0.005em}", "<p>Tiny leading</p>");
        Assert.That(small[0].Style.AbsoluteLineHeight, Is.EqualTo(0.06).Within(0.000001));
    }

    [Test]
    public void InvalidUnmatchedStylesheetRuleStillFailsClosed()
        => Reject("<style>#never{line-height:-1em}</style><p>Protected</p>");

    [Test]
    public void LegacyDefaultAndExplicitUnitlessOutputStayByteStable()
    {
        var legacy = Pdf("<p>Unchanged<br>Output</p>");
        Assert.That(Pdf("<p style='line-height:1.2'>Unchanged<br>Output</p>"),
            Is.EqualTo(legacy));
        Assert.That(Pdf("<p style='line-height:normal'>Unchanged<br>Output</p>"),
            Is.EqualTo(legacy));
    }
    // Chrome accepts any non-negative line height: zero, and multipliers and lengths of any size (a line
    // box taller than the page then fails at layout, FPDF1302, like any other oversized line).
    [Test]
    public void ZeroAndLargeLineHeightsAreComputedLikeChrome()
    {
        var p = Read("p{font-size:12pt}.n{line-height:0}.z{line-height:0pt}.p{line-height:0%}" +
            ".big{line-height:1500%}.m{line-height:11}.e{line-height:12em}",
            "<p class=n>N</p><p class=z>Z</p><p class=p>P</p><p class=big>B</p><p class=m>M</p><p class=e>E</p>");
        Assert.That(p[0].Style.LineHeight, Is.Zero);
        Assert.That(p[0].Style.AbsoluteLineHeight, Is.Null);
        Assert.That(p[1].Style.AbsoluteLineHeight, Is.Zero);
        Assert.That(p[2].Style.AbsoluteLineHeight, Is.Zero);
        Assert.That(p[3].Style.AbsoluteLineHeight, Is.EqualTo(180).Within(0.000001));
        Assert.That(p[4].Style.LineHeight, Is.EqualTo(11));
        Assert.That(p[5].Style.AbsoluteLineHeight, Is.EqualTo(144).Within(0.000001));
        Assert.That(Pdf("<p style='line-height:0'>A<br>B</p>"), Is.EqualTo(Pdf("<p style='line-height:0pt'>A<br>B</p>")));
    }

    [Test]
    public void OversizedLineBoxFailsAtLayoutNotAsAnInvalidValue()
    {
        using var output = new MemoryStream();
        var failure = Assert.Throws<FactsPdfException>(
            () => PdfConverter.Convert("<p style='line-height:999999pt'>A</p>", output, Options));
        Assert.That(failure!.Code, Is.EqualTo("FPDF1302"));
    }

    // lh inside line-height is the parent's computed line height (CSS Values 4), even when the element
    // changes its own font size; rlh is the root's.
    [Test]
    public void LhAndRlhResolveAgainstTheParentAndTheRoot()
    {
        var paragraphs = HtmlDocumentReader.Read(
            "<style>html{line-height:15pt}div{font-size:10pt;line-height:1.5}" +
            "p.lh{font-size:20pt;line-height:1lh}p.two{line-height:2lh}p.rlh{line-height:2rlh}</style>" +
            "<body><div><p class=lh>A</p><p class=two>B</p><p class=rlh>C</p></div></body>",
            Options, CancellationToken.None);
        Assert.That(paragraphs[0].Style.AbsoluteLineHeight, Is.EqualTo(15).Within(0.000001));
        Assert.That(paragraphs[1].Style.AbsoluteLineHeight, Is.EqualTo(30).Within(0.000001));
        Assert.That(paragraphs[2].Style.AbsoluteLineHeight, Is.EqualTo(30).Within(0.000001));
    }

    // Zero-height lines must still make progress: thousands of them lay out on one page in bounded time.
    [Test, CancelAfter(20_000)]
    public void ThousandsOfZeroHeightLinesFinishOnOnePage()
    {
        var html = "<p style='line-height:0'>" + string.Concat(Enumerable.Repeat("A<br>", 2000)) + "</p>";
        using var output = new MemoryStream();
        var result = PdfConverter.Convert(html, output, Options);
        Assert.That(result.PageCount, Is.EqualTo(1));
    }
}
