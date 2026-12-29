using System.Text;
using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>Colour-only background shorthand: familiar authoring without broad CSS background support.</summary>
[TestFixture]
public sealed class BackgroundShorthandTests
{
    private static readonly PdfOptions Options = new() { PageWidth = 300, PageHeight = 500, Margin = 20 };

    private static byte[] Convert(string html)
    {
        using var pdf = new MemoryStream();
        PdfConverter.Convert(html, pdf, Options);
        return pdf.ToArray();
    }

    [TestCase("#cee8fb")]
    [TestCase("red")]
    [TestCase("transparent")]
    [TestCase("initial")]
    public void SingleColourShorthandMatchesExistingBackgroundColorBytes(string value)
    {
        const string before = "<style>.panel{";
        const string after = "}</style><div class=panel><p>Service summary</p></div>";
        var shorthand = Convert(before + "background:" + value + after);
        var explicitColor = Convert(before + "background-color:" + value + after);
        Assert.That(shorthand, Is.EqualTo(explicitColor));
    }

    [Test]
    public void InlineAndStylesheetShorthandUseExistingCascadeAndImportant()
    {
        const string source = "<style>.panel{background:red!important}div.panel{background-color:blue}</style>" +
            "<div class=panel style='background:green'>Customer report</div>";
        const string expected = "<div style='background-color:red'>Customer report</div>";
        Assert.That(Convert(source), Is.EqualTo(Convert(expected)));
    }

    [TestCase("none")]
    [TestCase("NONE")]
    [TestCase("None")]
    public void BackgroundNoneIsTheTransparentInitialColour(string value)
    {
        // A reset over an earlier fill: inline over stylesheet, and later rule over earlier rule.
        static string Tail(string v) => "<div class=panel style='background:" + v + "'><p>Service summary</p></div>" +
            "<div class=card><p>Totals</p></div>";
        var source = "<style>.panel{background:#cee8fb}.card{background:red}.card{background:" + value + "}</style>" +
            Tail(value);
        var control = "<style>.panel{background:#cee8fb}.card{background:red}.card{background:transparent}</style>" +
            Tail("transparent");
        Assert.That(Convert(source), Is.EqualTo(Convert(control)));
        Assert.That(Convert("<div style='background:" + value + "'>A</div>"),
            Is.EqualTo(Convert("<div>A</div>")));
    }

    // An escaped space is part of the word, so none of these is a colour (WPT css/CSS2/syntax/escapes-014).
    [TestCase("color:\\0020yellow")]
    [TestCase("background:\\0020red")]
    [TestCase("background-color:\\0020red")]
    public void AColourWithAnEscapedSpaceIsDropped(string css)
    {
        static byte[] Lenient(string html)
        {
            using var pdf = new MemoryStream();
            PdfConverter.Convert(html, pdf, Options with { Strict = false });
            return pdf.ToArray();
        }
        Assert.That(Lenient("<p style='color:green;background:blue;" + css + "'>A</p>"),
            Is.EqualTo(Lenient("<p style='color:green;background:blue'>A</p>")));
    }

    [TestCase("background-color:none")]
    [TestCase("background:'none'")]
    [TestCase("background:none none")]
    public void MisplacedNoneStillFails(string css)
    {
        using var pdf = new MemoryStream();
        var error = Assert.Throws<FactsPdfException>(() =>
            PdfConverter.Convert("<div style=\"" + css + "\">Safe report</div>", pdf, Options));
        Assert.That(error!.Code, Is.EqualTo("FPDF1202"), css);
        Assert.That(pdf.Length, Is.Zero);
    }

    // Chrome drops these declarations; strict mode says so instead of painting them.
    [TestCase("left left")]
    [TestCase("0 0 0")]
    [TestCase("0 red 0")]
    [TestCase("left red top")]
    [TestCase("red 5px left")]
    [TestCase("red center center center")]
    [TestCase("red bottom 5px 5px")]
    [TestCase("red no-repeat repeat-x")]
    [TestCase("0 0 / cover cover")]
    [TestCase("red / cover")]
    [TestCase("-moz-linear-gradient(red, blue)")]
    public void AnInvalidShorthandFailsAndIsDroppedInNonStrictMode(string value)
    {
        var html = $"<div style='background:green;background:{value}'>Safe report</div>";
        Assert.That(Assert.Throws<FactsPdfException>(() => Convert(html))!.Code, Is.EqualTo("FPDF1202"));
        using var pdf = new MemoryStream();
        PdfConverter.Convert(html, pdf, Options with { Strict = false });
        Assert.That(pdf.ToArray(), Is.EqualTo(Convert("<div style='background:green'>Safe report</div>")));
    }

    [TestCase("red top left")]
    [TestCase("no-repeat red 0 0")]
    [TestCase("none 0 0 / cover repeat no-repeat scroll red")]
    [TestCase("red left top 5px")]
    [TestCase("center/10px 20% red")]
    public void PlacementWithoutAnImagePaintsTheColour(string value) =>
        Assert.That(Convert($"<div style='background:{value}'>A</div>"), Is.EqualTo(Convert("<div style='background:red'>A</div>")));

    [TestCase("radial-gradient(red,blue)")]
    [TestCase("rgba(1,2,3,none)")]
    [TestCase("red blue")]
    public void UnsupportedBackgroundsFailBeforeOutput(string value)
    {
        using var pdf = new MemoryStream();
        pdf.Write("retain"u8);
        var error = Assert.Throws<FactsPdfException>(() =>
            PdfConverter.Convert("<div style='background:" + value + "'>Safe report</div>", pdf, Options));
        Assert.That(error!.Code, Is.EqualTo("FPDF1202"));
        Assert.That(Encoding.ASCII.GetString(pdf.ToArray()), Is.EqualTo("retain"));
    }

    [Test]
    public void InvalidUnmatchedStylesheetBackgroundStillFailsStrictly()
    {
        using var pdf = new MemoryStream();
        var error = Assert.Throws<FactsPdfException>(() =>
            PdfConverter.Convert("<style>.unused{background:radial-gradient(red,blue)}</style><p>Safe report</p>", pdf, Options));
        Assert.That(error!.Code, Is.EqualTo("FPDF1202"));
        Assert.That(pdf.Length, Is.Zero);
    }
}
