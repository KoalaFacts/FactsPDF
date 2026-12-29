using System.Text;
using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// What Chrome cuts at the page area. On A4 less 12mm twice the area is 703.0156 by 1031.8281 CSS pixels at 45px;
/// layout rounds it up to 704 by 1032, so a box as wide as the page loses its last pixel.
/// </summary>
[TestFixture]
public sealed class PageClipTests
{
    private const string Clip = "q 33.75 34.265625 527.264375 773.874375 re W n\n";
    private const string A4 = "<style>@page{size:A4;margin:12mm}body{margin:0}div{height:50px}</style>";

    private static string Text(string html)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(A4 + html, output, new PdfOptions { Tagged = false });
        return Encoding.Latin1.GetString(output.ToArray());
    }

    [TestCase("<div style='background:red'></div>")]
    [TestCase("<div style='width:300px;outline:5px solid red'></div>")]
    [TestCase("<div style='width:300px;box-shadow:0 0 0 5px red'></div>")]
    [TestCase("<div style='width:300px;box-shadow:-300px 0 red'></div>")]
    public void PaintOutsideThePageAreaIsCut(string html) => Assert.That(Text(html), Does.Contain(Clip));

    [TestCase("<div style='width:300px;background:red'></div>")]
    [TestCase("<div style='width:300px;margin:20px;outline:5px solid red;box-shadow:0 0 0 5px red,0 0 9px red'></div>")]
    [TestCase("<div style='width:300px;box-shadow:inset 0 0 0 5px red'></div>")]
    public void PaintInsideThePageAreaWritesNoClip(string html) => Assert.That(Text(html), Does.Not.Contain(Clip));

    // The area starts at the nearest whole pixel, 28px, and would end past the paper: a box filling it ends at the
    // paper's edge and keeps its last pixel, as in Chrome.
    [Test]
    public void AnAreaThatReachesThePaperEdgeIsNotCutShort()
    {
        var text = Text("<style>@page{size:300pt 400pt;margin:20pt 0.49px 18pt 20.625pt}</style><div style='background:red'></div>");
        Assert.That(text, Does.Contain("1 0 0 rg 21 "));
        Assert.That(text, Does.Not.Contain("re W n"));
    }

    // The canvas is the page's own: it is not cut, and spans whole pixels.
    [Test]
    public void TheCanvasIsPaintedToTheNearestPixelBeforeTheClip()
    {
        var text = Text("<style>body{background:#eee}</style><div style='background:red'></div>");
        var canvas = text.IndexOf("33.75 34.14 527.25 774 re f", StringComparison.Ordinal);
        Assert.That(canvas, Is.GreaterThan(0));
        Assert.That(text.IndexOf(Clip, StringComparison.Ordinal), Is.GreaterThan(canvas));
    }

    // The clip of the box itself is inside the page's, and both are closed.
    [Test]
    public void ABoxClipNestsInsideThePageClip()
    {
        var text = Text("<div style='overflow:hidden;background:red'><p style='margin:0;height:90px;background:blue'></p></div>");
        var start = text.IndexOf("stream\n", StringComparison.Ordinal) + 7;
        var tokens = text[start..text.IndexOf("endstream", start, StringComparison.Ordinal)].Split([' ', '\n']);
        Assert.That(tokens.Count(token => token == "q"), Is.EqualTo(tokens.Count(token => token == "Q")));
        Assert.That(text.IndexOf(Clip, StringComparison.Ordinal), Is.LessThan(text.LastIndexOf("W n", StringComparison.Ordinal) - Clip.Length));
    }

    // An opacity group shares the page's coordinates; the contents of a transform do not.
    [TestCase("opacity:.5", true)]
    [TestCase("transform:translateY(5px)", false)]
    public void OnlyUntransformedGroupsAreCut(string effect, bool cut)
        => Assert.That(Text($"<div style='{effect};width:300px;box-shadow:0 0 0 5px red'></div>").Contains(Clip), Is.EqualTo(cut));
}
