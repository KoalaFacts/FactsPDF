using NUnit.Framework;

namespace FactsPDF.Tests;

// What a clipped cell, and a clipped box holding a list marker, keep and drop. The geometry is compared with
// Chrome by the css.overflow cases of tests/compat.
[TestFixture]
public sealed class CellOverflowTests
{
    private static readonly PdfOptions Page = new() { PageWidth = 300, PageHeight = 400, Margin = 20 };

    private static List<LayoutPage> Layout(string html) =>
        TextLayout.Layout(HtmlDocumentReader.ReadTree(html, Page, default), Page, default);

    private static string Table(string style, string content) =>
        $"<table style='table-layout:fixed;width:80px;{style}'><tr><td style='overflow:hidden'>{content}</td></tr></table>";

    [TestCase("hidden")]
    [TestCase("clip")]
    [TestCase("auto")]
    [TestCase("scroll")]
    public void ACellWithOverflowClipsItsContentToItsPaddingBox(string overflow)
    {
        var page = Layout("<table style='table-layout:fixed;width:80px;border-spacing:0'><tr>"
            + $"<td style='overflow:{overflow};border:2px solid;padding:3px'><div style='width:200px;background:#c00'>a</div></td></tr></table>")[0];
        var clip = page.Clips.Single();
        Assert.Multiple(() =>
        {
            Assert.That(clip.Width, Is.EqualTo(76 * .75).Within(.001), "the 80px cell less its borders");
            Assert.That((clip.RunStart, clip.RunEnd), Is.EqualTo((0, 1)));
            Assert.That(page.PaintBoxes.Single(box => box.Width > 100).Clip, Is.EqualTo(1), "the wide box is clipped");
            Assert.That(page.PaintBoxes.Single(box => box.Width < 100).Clip, Is.Zero, "the cell's own border is not");
        });
    }

    [Test]
    public void ACellWithVisibleOverflowClipsNothing() =>
        Assert.That(Layout("<table style='table-layout:fixed;width:80px'><tr><td><div style='width:200px'>a</div></td></tr></table>")[0].Clips, Is.Empty);

    [Test]
    public void EveryFragmentOfASplitCellAndEveryRepeatedHeaderClips()
    {
        var split = Layout(Table("", string.Join(' ', Enumerable.Repeat("unbreakableunbreakable", 60))));
        Assert.That(split, Has.Count.GreaterThan(1));
        Assert.That(split, Has.All.Matches<LayoutPage>(page => page.Clips.Single().RunEnd == page.Runs.Count));
        var repeated = Layout("<table style='width:80px'><thead><tr><td style='overflow:hidden'>h</td></tr></thead><tbody>"
            + string.Concat(Enumerable.Repeat("<tr><td style='height:60px'>b</td></tr>", 12)) + "</tbody></table>");
        Assert.That(repeated, Has.Count.GreaterThan(1));
        Assert.That(repeated, Has.All.Matches<LayoutPage>(page => page.Clips.Single() is { RunStart: 0, RunEnd: 1 }));
    }

    [Test]
    public void EmptyCellsMakeNoRegionAndRepeatedRegionsAreCharged()
    {
        Assert.That(Layout("<table><tr><td style='overflow:hidden'></td><td>a</td></tr></table>")[0].Clips, Is.Empty);
        var html = "<table style='width:80px'><thead><tr><td style='overflow:hidden'>h</td></tr></thead><tbody>"
            + string.Concat(Enumerable.Repeat("<tr><td style='height:60px'>b</td></tr>", 12)) + "</tbody></table>";
        var pages = Layout(html);
        var commands = pages.Sum(page => page.Runs.Count);
        Assert.Throws<FactsPdfException>(() => TextLayout.Layout(HtmlDocumentReader.ReadTree(html, Page, default),
            Page with { MaxDisplayCommands = commands }, default), "each repeated header also pays for its clip region");
        TextLayout.Layout(HtmlDocumentReader.ReadTree(html, Page, default),
            Page with { MaxDisplayCommands = commands + pages.Count - 1 }, default);
    }

    [Test]
    public void ABoxInsideACellKeepsItsClipWithinTheCells()
    {
        var page = Layout(Table("", "<div style='width:40px;overflow:hidden'><div style='width:200px;background:#c00'>a</div></div>"))[0];
        var inner = page.Clips.Single(clip => Math.Abs(clip.Width - 30) < .001);
        Assert.That(inner.Parent, Is.EqualTo(page.Clips.FindIndex(clip => clip.Parent == 0) + 1));
        Assert.That(page.Clips[page.PaintBoxes.Single(box => box.Width > 100).Clip - 1], Is.SameAs(inner));
    }

    [TestCase("ul")]
    [TestCase("ol")]
    public void AMarkerIsOutsideTheClippedBoxItHangsOn(string list)
    {
        var page = Layout($"<{list}><li><div style='width:60px;overflow:hidden'>a</div></li></{list}>")[0];
        var clip = page.Clips.Single();
        Assert.That((clip.RunEnd - clip.RunStart, clip.DiscEnd - clip.DiscStart), Is.EqualTo((1, 0)));
    }

    [Test]
    public void ColumnContentThatOverflowsAFixedHeightBoxFailsInsteadOfCrashing()
    {
        var error = Assert.Throws<FactsPdfException>(() => Layout("<div style='columns:2'>"
            + "<div style='height:20px;overflow:hidden'><div style='height:60px'>a</div></div></div>"));
        Assert.That(error!.Code, Is.EqualTo("FPDF1302"));
    }

    [Test]
    public void AClipMarginOnACellFails()
    {
        var error = Assert.Throws<FactsPdfException>(() =>
            Layout("<table><tr><td style='overflow:clip;overflow-clip-margin:5px'>a</td></tr></table>"));
        Assert.That(error!.Code, Is.EqualTo("FPDF1201"));
    }
}
