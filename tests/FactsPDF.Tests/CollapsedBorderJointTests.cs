using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// Where a horizontal collapsed border meets a wider vertical one, the vertical border covers the joint. It is
/// painted row by row, so the horizontal border stops at it: under it, it would show between two rows as a hairline.
/// </summary>
[TestFixture]
public sealed class CollapsedBorderJointTests
{
    private static readonly PdfOptions Page = new() { PageWidth = 300, PageHeight = 400, Margin = 20, Tagged = false };

    private static List<PaintedBox> Rules(string table)
        => TextLayout.Layout(HtmlDocumentReader.ReadTree("<style>html,body{margin:0}</style>" + table, Page, default), Page, default)
            .SelectMany(page => page.PaintBoxes).Where(box => box.Height < 2 && box.Width > 20).ToList();

    [Test]
    public void ARowBorderStopsAtAWiderTableBorder()
    {
        var rules = Rules("<table style='border-collapse:collapse;width:200pt;border:20pt solid #eee'>" +
            "<tr><td style='border-bottom:1pt solid #000'>A</td></tr><tr><td>B</td></tr></table>");
        Assert.That(rules, Has.Count.EqualTo(1));
        // The 20pt table border covers the 200pt table's first and last 20pt or so; the rule lies between.
        Assert.That(rules[0].X, Is.EqualTo(20 + 20).Within(1));
        Assert.That(rules[0].X + rules[0].Width, Is.EqualTo(20 + 200 - 20).Within(1));
    }

    [Test]
    public void ARowBorderStillCoversAJointWithANarrowerOrEqualBorder()
    {
        var rules = Rules("<table style='border-collapse:collapse;width:200pt;border:1pt solid #eee'>" +
            "<tr><td style='border-bottom:1pt solid #000'>A</td></tr><tr><td>B</td></tr></table>");
        Assert.That(rules.Any(rule => rule.Width > 200 - 1e-9), Is.True);
    }
}
