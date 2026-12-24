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

    // The box is 133.5pt by 61.5pt: 120 x 48 content, 6pt padding and a 1pt border Chrome snaps to 0.75pt. Its
    // border-box corner is the page's 20pt margin. The edges and points below are the ones Chrome prints.
    private static (string Operator, double[] Points)[] ClipOf(string clip)
    {
        var clips = PaintedContent.Clips(Pdf("<style>html,body{margin:0}</style>" + Target(clip)), 20, 380);
        Assert.That(clips, Has.Length.EqualTo(2), "one clip around the box paint and one around its text");
        Assert.That(clips[1].Select(s => s.Points), Is.EqualTo(clips[0].Select(s => s.Points)), "both clip to the same outline");
        return clips[0];
    }

    [TestCase("inset(6pt)", 6, 6, 127.5, 55.5)]
    [TestCase("inset(1pt 2pt 3pt 4pt)", 4, 1, 131.5, 58.5)]
    [TestCase("inset(4px) content-box", 9.75, 9.75, 123.75, 51.75)]
    [TestCase("inset(10% 20%)", 26.7, 6.15, 106.8, 55.35)]
    [TestCase("xywh(6pt 6pt 80pt 30pt)", 6, 6, 86, 36)]
    [TestCase("border-box", 0, 0, 133.5, 61.5)]
    [TestCase("padding-box", 0.75, 0.75, 132.75, 60.75)]
    [TestCase("content-box", 6.75, 6.75, 126.75, 54.75)]
    public void RectangularShapesClipToTheirEdges(string clip, double left, double top, double right, double bottom)
    {
        var path = ClipOf("clip-path:" + clip);
        Assert.That(path.Select(s => s.Operator), Is.EqualTo(new[] { "re" }));
        Assert.That(path[0].Points, Is.EqualTo(new[] { left, top, right, bottom }).Within(1e-4));
    }

    // A percentage circle radius is of the box diagonal over the square root of 2, an ellipse's of each side.
    [TestCase("circle(40%)", 66.75, 30.75, 41.573549, 41.573549)]
    [TestCase("circle(20pt at left top)", 0, 0, 20, 20)]
    [TestCase("circle(20pt at right bottom)", 133.5, 61.5, 20, 20)]
    [TestCase("ellipse(40% 30%)", 66.75, 30.75, 53.4, 18.45)]
    [TestCase("ellipse(10pt 20pt at 75% 30pt)", 100.125, 30, 10, 20)]
    public void RoundShapesClipToTheirCentreAndRadii(string clip, double x, double y, double radiusX, double radiusY)
    {
        var path = ClipOf("clip-path:" + clip);
        Assert.That(string.Concat(path.Select(s => s.Operator)), Is.EqualTo("mcccch"));
        double[] start = path[0].Points;
        var ends = new List<(double X, double Y)>();
        foreach (var curve in path.Skip(1).Take(4).Select(s => s.Points))
        {
            // The middle of each quarter lies on the ellipse too, so the control points are right.
            double Middle(int axis) => (start[axis] + 3 * curve[axis] + 3 * curve[axis + 2] + curve[axis + 4]) / 8;
            Assert.That(Math.Pow((Middle(0) - x) / radiusX, 2) + Math.Pow((Middle(1) - y) / radiusY, 2), Is.EqualTo(1).Within(1e-3));
            start = curve[4..];
            ends.Add((start[0], start[1]));
        }
        Assert.That(ends.Select(p => p.X).Order(), Is.EqualTo(new[] { x - radiusX, x, x, x + radiusX }).Within(1e-4));
        Assert.That(ends.Select(p => p.Y).Order(), Is.EqualTo(new[] { y - radiusY, y, y, y + radiusY }).Within(1e-4));
    }

    [TestCase("polygon(0 0, 100% 0, 50% 100%)", 133.5, 66.75, 61.5)]
    [TestCase("path(\"M 0 0 L 80 0 L 40 40 Z\")", 60, 30, 30)]
    [TestCase("shape(from 0px 0px, line to 80px 0px, line to 40px 40px, close)", 60, 30, 30)]
    public void TrianglesClipToTheirThreePoints(string clip, double right, double tipX, double tipY)
    {
        var path = ClipOf("clip-path:" + clip);
        Assert.That(string.Concat(path.Select(s => s.Operator)), Is.EqualTo("mllh"));
        Assert.That(path.Take(3).SelectMany(s => s.Points), Is.EqualTo(new[] { 0, 0, right, 0, tipX, tipY }).Within(1e-4));
    }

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
