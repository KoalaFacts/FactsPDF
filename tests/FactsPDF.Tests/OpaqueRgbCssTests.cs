using System.Text;
using FactsPDF.CommandLine;
using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>Opaque CSS colour functions must paint through the existing RGB PDF path.</summary>
[TestFixture]
public sealed class OpaqueRgbCssTests
{
    private static readonly PdfOptions Page = new() { PageWidth = 300, PageHeight = 500, Margin = 20 };

    private static byte[] Pdf(string html, PdfOptions? options = null)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(html, output, options ?? Page);
        return output.ToArray();
    }

    private static void Reject(string css)
    {
        using var output = new MemoryStream();
        output.Write("retained"u8);
        output.Position = 2;
        var error = Assert.Throws<FactsPdfException>(() =>
            PdfConverter.Convert("<div style='" + css + "'>Protected report</div>", output, Page));
        Assert.That(error!.Code, Is.EqualTo("FPDF1202"));
        Assert.That(output.ToArray(), Is.EqualTo("retained"u8.ToArray()));
        Assert.That(output.Position, Is.EqualTo(2));
    }

    [TestCase("rgb(35, 68, 107)")]
    [TestCase("RGB(35 68 107)")]
    [TestCase("rgba(35,68,107,1)")]
    [TestCase("rgba(35, 68, 107, 1.0)")]
    public void OpaqueTextRgbHasExactlyTheSamePdfBytesAsExistingHex(string rgb)
    {
        var actual = Pdf("<p style='color:" + rgb + "'>Invoice total</p>");
        var expected = Pdf("<p style='color:#23446b'>Invoice total</p>");
        Assert.That(actual, Is.EqualTo(expected));
        Assert.That(Encoding.Latin1.GetString(actual), Does.Contain("0.137 0.267 0.42 rg"));
    }

    [TestCase("1")]
    [TestCase("+1.000")]
    [TestCase("01")]
    [TestCase("10e-1")]
    [TestCase(".01e2")]
    [TestCase("10000000000000000000000000000000000000000e-40")]
    [TestCase("1e+0000000000000000000000000000000000")]
    public void ExactOneAlphaSpellingsMatchHex(string alpha)
    {
        Assert.That(Pdf("<p style='color:rgba(35,68,107," + alpha + ")'>Alpha</p>"),
            Is.EqualTo(Pdf("<p style='color:#23446b'>Alpha</p>")));
    }

    // CSS clamps alpha to [0, 1] and Chrome paints it as one byte: anything that rounds to 255
    // is the opaque colour, byte for byte.
    [TestCase("0.99999999999999999")]
    [TestCase("1.00000000000000001")]
    [TestCase("0.99999999999999999999999999999999999999999")]
    [TestCase("1.00000000000000000000000000000000000000001")]
    [TestCase("99999999999999999e-17")]
    [TestCase("100000000000000001e-17")]
    [TestCase("1e9999999999999999999999")]
    [TestCase("0.999")]
    [TestCase("2")]
    public void AlphaThatRoundsToOpaqueMatchesHex(string alpha)
    {
        Assert.That(Pdf("<p style='color:rgba(35,68,107," + alpha + ")'>Alpha</p>"),
            Is.EqualTo(Pdf("<p style='color:#23446b'>Alpha</p>")));
    }

    // Alpha clamped to zero paints no glyphs, exactly like color:transparent.
    [TestCase("1e-9999999999999999999999")]
    [TestCase("-1")]
    [TestCase("0")]
    [TestCase("0.001")]
    public void AlphaThatRoundsToZeroPaintsLikeTransparent(string alpha)
    {
        Assert.That(Pdf("<p style='color:rgba(35,68,107," + alpha + ")'>Alpha</p>"),
            Is.EqualTo(Pdf("<p style='color:transparent'>Alpha</p>")));
    }

    [Test]
    public void OpaqueRgbPaintsBackgroundBorderAndAllFourIndividualSides()
    {
        var rgb = "<div style='background:rgb(240 246 250);border:2pt solid rgb(35,68,107);" +
            "border-top-color:rgba(0, 128, 0, 1);border-right-color:rgb(255,0,0);" +
            "border-bottom-color:rgb(0 0 255);border-left-color:rgb(35,68,107)'>" +
            "<p style='color:rgb(35,68,107)'>Report</p></div>";
        var hex = "<div style='background:#f0f6fa;border:2pt solid #23446b;" +
            "border-top-color:#008000;border-right-color:#ff0000;" +
            "border-bottom-color:#0000ff;border-left-color:#23446b'>" +
            "<p style='color:#23446b'>Report</p></div>";
        Assert.That(Pdf(rgb), Is.EqualTo(Pdf(hex)));
        Assert.That(Encoding.Latin1.GetString(Pdf(rgb)), Does.Contain(" re f Q"));
    }

    [Test]
    public void ShorthandWithMultipleRgbColorsPreservesTheExistingCascade()
    {
        const string rgb = "<style>.report{border:2pt solid rgb(35, 68, 107);" +
            "border-color:rgb(255 0 0) rgb(0 128 0) rgb(0 0 255) rgba(35,68,107,1)!important}</style>" +
            "<section class=report style='border-left-color:red'>Client</section>";
        const string hex = "<style>.report{border:2pt solid #23446b;" +
            "border-color:#ff0000 #008000 #0000ff #23446b!important}</style>" +
            "<section class=report style='border-left-color:red'>Client</section>";
        Assert.That(Pdf(rgb), Is.EqualTo(Pdf(hex)));
    }

    [Test]
    public void RgbAcrossPaginatedReportUsesExistingBoxPainting()
    {
        const string rgb = "<section style='background:rgb(240,246,250);border:1pt solid rgb(35 68 107)'>" +
            "<p>First page</p><p style='break-before:page'>Second page</p></section>";
        const string hex = "<section style='background:#f0f6fa;border:1pt solid #23446b'>" +
            "<p>First page</p><p style='break-before:page'>Second page</p></section>";
        Assert.That(Pdf(rgb), Is.EqualTo(Pdf(hex)));
    }

    [TestCase("background:rgb(1%,2,3%)")]
    [TestCase("background:rgb(1,2%,3%)")]
    [TestCase("background:rgb(1% 2%, 3%)")]
    [TestCase("background:rgb(1,2)")]
    [TestCase("background:rgb(1 2, 3)")]
    [TestCase("background:rgba(1,2,3,none)")]
    [TestCase("background:rgba(1,2,3,0.5pt)")]
    [TestCase("background:rgb(1 2 3 / )")]
    [TestCase("background:rgb(none,2,3)")]
    [TestCase("background:rgb(1 2 3, 4)")]
    [TestCase("background:rgb(1px 2 3)")]
    [TestCase("background:rgb(calc(1pt) 2 3)")]
    [TestCase("background:rgb(calc(1% + 1) 2 3)")]
    [TestCase("background:rgb(from red r g b)")]
    [TestCase("background:color-mix(in srgb, red, blue)")]
    [TestCase("background:linear-gradient(red,blue)")]
    public void UnsupportedFunctionsAndMalformedAlphaFailBeforeReplacingOutput(string css) => Reject(css);

    [Test]
    public void UnsupportedFunctionFailsEvenInUnmatchedRule()
    {
        using var output = new MemoryStream();
        output.Write("keep"u8);
        var error = Assert.Throws<FactsPdfException>(() =>
            PdfConverter.Convert("<style>.unmatched{color:rgb(12%,0,50%)}</style><p>Safe</p>", output));
        Assert.That(error!.Code, Is.EqualTo("FPDF1202"));
        Assert.That(output.ToArray(), Is.EqualTo("keep"u8.ToArray()));
    }

    [Test]
    public void ManagedCliAndApiEmitIdenticalRgbPaint()
    {
        const string html = "<div style='background:rgb(240 246 250);border:2pt solid rgb(35,68,107)'>" +
            "<p style='color:rgba(0,128,0,1)'>Report status</p></div>";
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(html));
        using var output = new MemoryStream();
        using var diagnostics = new StringWriter();
        Assert.That(CliApplication.Run(["-", "-"], input, output, diagnostics), Is.Zero, diagnostics.ToString());
        Assert.That(output.ToArray(), Is.EqualTo(Pdf(html, new())));
    }

    [TestCase("rgb(0%, 50%, 100%)", "#0080ff")]
    [TestCase("rgb(10% 25% 50%)", "#1a4080")]
    [TestCase("RGB(90% 95% 100%)", "#e6f2ff")]
    [TestCase("rgb(20.0%,40.0%,60.0%)", "#336699")]
    [TestCase("rgb(0.1% 0.5% 1%)", "#000103")]
    [TestCase("rgba(0%,50%,0%,1)", "#008000")]
    public void PercentRgbPaintUsesExplicitEightBitHexBytes(string css, string hex)
    {
        var actual = "<div style='background:" + css + ";border:2pt solid " + css +
            "'><p style='color:" + css + ";text-decoration:underline " + css +
            "'>Monthly maintenance</p></div>";
        var control = actual.Replace(css, hex, StringComparison.Ordinal);
        Assert.That(Pdf(actual), Is.EqualTo(Pdf(control)));
    }

    [Test]
    public void PercentageRgbCascadesAcrossFortyEightReportRecords()
    {
        var source = ReadReport("report-rgb-percent-colours.html");
        var control = ReadReport("report-rgb-percent-colours-oracle.html");
        Assert.That(Pdf(source), Is.EqualTo(Pdf(control)));
        Assert.That(TextLayout.Layout(HtmlDocumentReader.ReadTree(source, Page, default), Page, default).Count,
            Is.GreaterThan(1));
    }

    [Test]
    public void PercentRgbManagedCliMatchesApiAndProtectsOriginalOnInvalidAlpha()
    {
        var report = ReadReport("report-rgb-percent-colours.html");
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(report));
        using var output = new MemoryStream();
        using var diagnostics = new StringWriter();
        Assert.That(CliApplication.Run(["-", "-"], input, output, diagnostics), Is.Zero, diagnostics.ToString());
        Assert.That(output.ToArray(), Is.EqualTo(Pdf(report, new())));
        Reject("background:rgba(0%,50%,100%,none)");
        Reject("background:rgb(10% 20% 30% / 1deg)");
        Reject("background:rgb(calc(10%) 20% 30%)");
        Reject("background:rgb(1e99999% 20% 30%)");
    }

    private static string ReadReport(string name)
    {
        var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "FactsPDF.slnx")))
            directory = directory.Parent;
        Assert.That(directory, Is.Not.Null);
        // The report's h1 only carries the shared colour cascade, so it is pinned to the regular weight.
        return File.ReadAllText(Path.Combine(directory!.FullName, "examples", name))
            .Replace("</head>", "<style>h1{font-weight:normal}</style></head>", StringComparison.Ordinal);
    }
}
