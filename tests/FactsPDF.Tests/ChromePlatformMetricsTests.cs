using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>Text heights per platform. The expected pixels were read from Chrome 159 on Windows and macOS and
/// Chrome 156 on Linux with DejaVu Sans re-written to carry these metrics: ascent, descent and line gap at 16px and 40px.</summary>
[TestFixture]
public sealed class ChromePlatformMetricsTests
{
    private const int UseTypoMetrics = 0x80;

    // The probe font's hhea, OS/2 typographic and OS/2 Windows values, in 2048 units per em.
    private static PdfFont Probe(int lineGap = 0, int windowsAscent = 2100, int windowsDescent = 600, int selection = 0, int version = 4, string? family = null)
    {
        var bytes = FontFixture.Create(family: family);
        int head = FontFixture.Table(bytes, "head"), hhea = FontFixture.Table(bytes, "hhea"), os2 = FontFixture.Table(bytes, "OS/2");
        FontFixture.U16(bytes, head + 18, 2048);
        FontFixture.U16(bytes, hhea + 4, 1900); FontFixture.U16(bytes, hhea + 6, -500); FontFixture.U16(bytes, hhea + 8, lineGap);
        FontFixture.U16(bytes, os2, version); FontFixture.U16(bytes, os2 + 62, selection);
        FontFixture.U16(bytes, os2 + 68, 1500); FontFixture.U16(bytes, os2 + 70, -400); FontFixture.U16(bytes, os2 + 72, 200);
        FontFixture.U16(bytes, os2 + 74, windowsAscent); FontFixture.U16(bytes, os2 + 76, windowsDescent);
        return PdfFont.FromBytes(bytes);
    }

    private static int[] Pixels(PdfFont font, ChromePlatform platform)
    {
        var small = font.VerticalMetrics(platform, 16).Rounded(); var large = font.VerticalMetrics(platform, 40).Rounded();
        return [(int)small.Ascent, (int)small.Descent, (int)small.LineGap, (int)large.Ascent, (int)large.Descent, (int)large.LineGap];
    }

    private static readonly TestCaseData[] Measured =
    [
        new TestCaseData(Probe(), new[] { 16, 5, 0, 41, 12, 0 }, new[] { 15, 4, 0, 37, 10, 0 }, new[] { 15, 4, 0, 37, 10, 0 }).SetName("WindowsReadsTheWindowsHeightAndLinuxHhea"),
        new TestCaseData(Probe(lineGap: 400), new[] { 16, 5, 1, 41, 12, 2 }, new[] { 15, 4, 3, 37, 10, 8 }, new[] { 15, 4, 3, 37, 10, 8 }).SetName("WindowsTakesItsTallerBoxOutOfTheLineGap"),
        new TestCaseData(Probe(lineGap: 100, windowsAscent: 1700, windowsDescent: 400), new[] { 13, 3, 3, 33, 8, 8 }, new[] { 15, 4, 1, 37, 10, 2 }, new[] { 15, 4, 1, 37, 10, 2 }).SetName("WindowsAddsAShorterBoxToTheLineGap"),
        new TestCaseData(Probe(lineGap: -200, windowsAscent: 1700, windowsDescent: 400), new[] { 13, 3, 2, 33, 8, 6 }, new[] { 15, 4, 0, 37, 10, 0 }, new[] { 15, 4, 0, 37, 10, 0 }).SetName("ANegativeLineGapCountsAsZero"),
        new TestCaseData(Probe(selection: UseTypoMetrics), new[] { 12, 3, 2, 29, 8, 4 }, new[] { 12, 3, 2, 29, 8, 4 }, new[] { 15, 4, 0, 37, 10, 0 }).SetName("UseTypoMetricsAppliesExceptOnMacOS"),
        new TestCaseData(Probe(selection: UseTypoMetrics, version: 3), new[] { 12, 3, 2, 29, 8, 4 }, new[] { 12, 3, 2, 29, 8, 4 }, new[] { 15, 4, 0, 37, 10, 0 }).SetName("UseTypoMetricsCountsInOlderOs2Versions"),
        new TestCaseData(Probe(family: "Helvetica"), new[] { 16, 5, 0, 41, 12, 0 }, new[] { 15, 4, 0, 37, 10, 0 }, new[] { 18, 4, 0, 44, 10, 0 }).SetName("MacOSRaisesHelvetica"),
        new TestCaseData(Probe(family: "Courier", selection: UseTypoMetrics), new[] { 12, 3, 2, 29, 8, 4 }, new[] { 12, 3, 2, 29, 8, 4 }, new[] { 18, 4, 0, 44, 10, 0 }).SetName("MacOSRaisesCourierFromHhea"),
    ];

    [TestCaseSource(nameof(Measured))]
    public void MatchesChrome(PdfFont font, int[] windows, int[] linux, int[] macOS)
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(Pixels(font, ChromePlatform.Windows), Is.EqualTo(windows), "Windows");
            Assert.That(Pixels(font, ChromePlatform.Linux), Is.EqualTo(linux), "Linux");
            Assert.That(Pixels(font, ChromePlatform.MacOS), Is.EqualTo(macOS), "macOS");
        }
    }

    // 16px text whose Windows box is 1px taller above and below the baseline than its hhea box.
    [TestCase("<p>A</p>", 0.75, TestName = "NormalLineHeightMovesTheBaselineDown")]
    [TestCase("<ul><li>A</li></ul>", 0.75, TestName = "AListItemMovesWithItsMarker")]
    public void WindowsTextSitsLower(string html, double points)
    {
        double Baseline(ChromePlatform platform)
        {
            var options = new PdfOptions { Fonts = [Probe()], ChromePlatform = platform };
            var page = TextLayout.Layout(HtmlDocumentReader.Read(html, options, CancellationToken.None), options, CancellationToken.None)[0];
            return page.Runs.Single(run => run.Text == "A").Baseline;
        }
        Assert.That(Baseline(ChromePlatform.Linux) - Baseline(ChromePlatform.Windows), Is.EqualTo(points).Within(0.0001));
    }

    [Test]
    public void TheDefaultIsLinuxOnEveryMachineAndTheBuilderSelectsAnother()
    {
        var font = Probe();
        byte[] Pdf(Action<PdfFontSetup> setup) => FactsPDF.Pdf.Write().WithFonts(setup).ToBytes("<p>A</p>");
        var unset = Pdf(f => f.Regular(font));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(Pdf(f => f.Regular(font).MatchChromeOn(ChromePlatform.Linux)), Is.EqualTo(unset));
            Assert.That(Pdf(f => f.Regular(font).MatchChromeOn(ChromePlatform.Windows)), Is.Not.EqualTo(unset));
            Assert.Throws<ArgumentOutOfRangeException>(() => Pdf(f => f.MatchChromeOn((ChromePlatform)9)));
        }
    }
}
