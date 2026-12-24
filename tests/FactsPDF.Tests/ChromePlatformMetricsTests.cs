using System.Text;
using FactsPDF.CommandLine;
using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>Text heights per platform. The expected pixels were read from Chrome 159 on Windows and macOS and
/// Chrome 156 on Linux with DejaVu Sans re-written to carry these metrics: ascent, descent and line gap at 16px and 40px.</summary>
[TestFixture]
public sealed class ChromePlatformMetricsTests
{
    private const int UseTypoMetrics = 0x80;

    // The probe font's hhea, OS/2 typographic and OS/2 Windows values, in 2048 units per em.
    private static PdfFont Probe(int lineGap = 0, int windowsAscent = 2100, int windowsDescent = 600, int selection = 0, int version = 4, string? family = null,
        int ascent = 1900, int descent = 500)
    {
        var bytes = FontFixture.Create(family: family);
        int head = FontFixture.Table(bytes, "head"), hhea = FontFixture.Table(bytes, "hhea"), os2 = FontFixture.Table(bytes, "OS/2");
        FontFixture.U16(bytes, head + 18, 2048);
        FontFixture.U16(bytes, hhea + 4, ascent); FontFixture.U16(bytes, hhea + 6, -descent); FontFixture.U16(bytes, hhea + 8, lineGap);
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
        new TestCaseData(Probe(windowsAscent: 0, windowsDescent: 0), new[] { 15, 4, 0, 37, 10, 0 }, new[] { 15, 4, 0, 37, 10, 0 }, new[] { 15, 4, 0, 37, 10, 0 }).SetName("WindowsFallsBackToHheaWhenBothItsValuesAreZero"),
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

    [Test]
    public void OneZeroWindowsValueStillCounts() =>
        Assert.That(Pixels(Probe(windowsAscent: 0), ChromePlatform.Windows), Is.EqualTo(new[] { 0, 5, 14, 0, 12, 35 }));

    [Test]
    public void MacOSKeepsTheTypographicHeightWhenHheaIsEmpty() =>
        Assert.That(Pixels(Probe(selection: UseTypoMetrics, ascent: 0, descent: 0), ChromePlatform.MacOS), Is.EqualTo(new[] { 12, 3, 2, 29, 8, 4 }));

    [Test]
    public void SyntheticFacesKeepEveryPlatformsHeight([Values] ChromePlatform platform)
    {
        var font = Probe(lineGap: 400);
        Assert.That(Pixels(font.Synthetic(bold: true, italic: true), platform), Is.EqualTo(Pixels(font, platform)));
    }

    // Matched to Windows, the probe must paint what a font whose hhea holds the same height paints on Linux.
    // Any one place that reads another platform's height breaks the equality.
    [TestCase("<p>A</p>", TestName = "PlatformHeightPlacesText")]
    [TestCase("<ul><li>A</li></ul>", TestName = "PlatformHeightPlacesAListMarker")]
    [TestCase("<p style='line-height:60px'>A</p>", TestName = "PlatformHeightPlacesTextInAFixedLine")]
    [TestCase("<style>p::first-line{background:#cde}</style><p>A</p>", TestName = "PlatformHeightSizesAFirstLineBackground")]
    [TestCase("<p><span style='background:#cde;border:2px solid #000;padding:3px'>A</span></p>", TestName = "PlatformHeightSizesAnInlineBox")]
    [TestCase("<p style='text-decoration:underline line-through overline'>A</p>", TestName = "PlatformHeightPlacesDecorations")]
    [TestCase("<div style='height:2lh;background:#cde'></div><p>A</p>", TestName = "PlatformHeightSizesTheLhUnit")]
    [TestCase("<p><input value='A' style='font:40px M'></p>", TestName = "PlatformHeightSizesAFormControl")]
    [TestCase("<p style='font-weight:bold'>A</p><p style='font-style:italic'>A</p>", TestName = "PlatformHeightReachesSyntheticFaces")]
    [TestCase("<p>A<span style='vertical-align:50%'>A</span></p>", TestName = "PlatformHeightPlacesARaisedSpan")]
    [TestCase("<style>p::first-line{background:#cde}</style><p style='opacity:.5;text-decoration:underline line-through overline'>A</p>", TestName = "PlatformHeightAppliesUnderOpacity")]
    [TestCase("<p style='color:transparent;text-decoration:line-through overline #000'>A</p>", TestName = "PlatformHeightPlacesDecorationsOfTransparentText")]
    [TestCase("<p style='opacity:.5;color:transparent;text-decoration:line-through overline #000'>A</p>", TestName = "PlatformHeightPlacesDecorationsOfTransparentTextUnderOpacity")]
    [TestCase("<p style='text-emphasis:dot'>A</p>", TestName = "PlatformHeightPlacesEmphasisMarks")]
    public void PaintsThePlatformHeight(string html)
    {
        var probe = Probe();
        var expected = Painted(html, Probe(ascent: 2100, descent: 600), ChromePlatform.Linux);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(Painted(html, probe, ChromePlatform.Windows), Is.EqualTo(expected));
            Assert.That(Painted(html, probe, ChromePlatform.Linux), Is.Not.EqualTo(expected), "The page does not depend on the height.");
        }
    }

    private static string Painted(string html, PdfFont font, ChromePlatform platform) => PageContent(FactsPDF.Pdf.Write()
        .WithFonts(f => f.Regular(font).Family("M", font).MatchChromeOn(platform))
        .ToBytes($"<style>body{{font:40px M}}</style>{html}"));

    private static string PageContent(byte[] pdf)
    {
        var objects = new PdfObjects(pdf);
        return objects.PageContent(0) + objects.FormContent;
    }

    [TestCase("linux", ChromePlatform.Linux)]
    [TestCase("Windows", ChromePlatform.Windows)]
    [TestCase("macos", ChromePlatform.MacOS)]
    public void TheCommandLineSelectsThePlatform(string name, ChromePlatform platform)
    {
        // The three platforms give this font three different heights.
        var font = Probe(family: "Helvetica");
        var path = Path.Combine(Path.GetTempPath(), $"factspdf-{Guid.NewGuid():N}.ttf");
        try
        {
            File.WriteAllBytes(path, font.Data.ToArray());
            var (exit, pdf, error) = Cli("--font", path, "--chrome-platform", name);
            Assert.That(exit, Is.Zero, error);
            Assert.That(PageContent(pdf), Is.EqualTo(PageContent(FactsPDF.Pdf.Write()
                .WithFonts(f => f.Regular(font).MatchChromeOn(platform)).ToBytes("<p>A</p>"))));
        }
        finally { File.Delete(path); }
    }

    [TestCase("--chrome-platform")]
    [TestCase("--chrome-platform", "android")]
    [TestCase("--chrome-platform", "linux", "--chrome-platform", "macos")]
    public void TheCommandLineRejectsAMissingUnknownOrRepeatedPlatform(params string[] arguments)
    {
        var (exit, pdf, error) = Cli(arguments);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(exit, Is.EqualTo(2));
            Assert.That(pdf, Is.Empty);
            // The usage text that follows names every option, so only the first line says what was wrong.
            Assert.That(error.Split('\n')[0], Does.Contain("--chrome-platform requires").Or.Contain("repeated option"));
        }
    }

    private static (int Exit, byte[] Pdf, string Error) Cli(params string[] arguments)
    {
        using var input = new MemoryStream(Encoding.UTF8.GetBytes("<p>A</p>"));
        using var output = new MemoryStream();
        using var error = new StringWriter();
        return (CliApplication.Run(["-", "-", .. arguments], input, output, error), output.ToArray(), error.ToString());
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
