using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>clip-path basic shapes clip a page-flow box, and geometry boxes select its edge.</summary>
[TestFixture]
public sealed class CssClipPathTests
{
    private static readonly PdfOptions Options = new() { PageWidth = 300, PageHeight = 400, Margin = 20 };

    private static byte[] Pdf(string html)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(html, output, Options);
        return output.ToArray();
    }

    private static string Target(string clip) =>
        $"<style>.target{{width:120pt;height:48pt;padding:6pt;border:1pt solid #444;background:#e8eef8;{clip}}}</style>" +
        "<div class='target'>Function sample</div>";

    [TestCase("clip-path:none")]
    [TestCase("clip-path:initial")]
    public void NoneAndInitialMatchTheUnclippedBox(string clip)
        => Assert.That(Pdf(Target(clip)), Is.EqualTo(Pdf(Target(""))));

    [TestCase("clip-path:circle(40%)")]
    [TestCase("clip-path:ellipse(40% 30%)")]
    [TestCase("clip-path:inset(6pt)")]
    [TestCase("clip-path:inset(4px) content-box")]
    [TestCase("clip-path:polygon(0 0, 100% 0, 50% 100%)")]
    [TestCase("clip-path:xywh(6pt 6pt 80pt 30pt)")]
    [TestCase("clip-path:path(\"M 0 0 L 80 0 L 40 40 Z\")")]
    [TestCase("clip-path:shape(from 0px 0px, line to 80px 0px, line to 40px 40px, close)")]
    [TestCase("clip-path:padding-box")]
    [TestCase("clip-path:content-box")]
    public void BasicShapeClipsTheBox(string clip)
        => Assert.That(Pdf(Target(clip)), Is.Not.EqualTo(Pdf(Target(""))));

    [Test]
    public void WebkitAliasMatchesTheStandardName()
        => Assert.That(Pdf(Target("-webkit-clip-path:inset(6pt)")), Is.EqualTo(Pdf(Target("clip-path:inset(6pt)"))));

    [TestCase("url(sample.png)", "FPDF1202")]
    [TestCase("circle(closest-side)", "FPDF1201")]
    public void UnsupportedClipValuesFailExplicitly(string clip, string code)
    {
        var error = Assert.Throws<FactsPdfException>(() => Pdf(Target("clip-path:" + clip)));
        Assert.That(error!.Code, Is.EqualTo(code));
    }
}
