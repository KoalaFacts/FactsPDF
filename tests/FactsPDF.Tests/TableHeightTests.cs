using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// The height of a table, compared with Chrome sample by sample: the least height of its border box, with
/// the height the rows do not need shared among the body rows. Each page is byte-identical to the page
/// that gives the rows those heights themselves.
/// </summary>
[TestFixture]
public sealed class TableHeightTests
{
    private static readonly PdfOptions Page = new() { PageWidth = 400, PageHeight = 500, Margin = 20 };

    private static byte[] Pdf(string html)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(html, output, Page);
        return output.ToArray();
    }

    // One line is 18px, so a row of one line is 20px with the cell padding.
    private const string Lines = "font-size:16px;line-height:18px";

    // Three rows of one line each, with 2px of spacing around each.
    private static string Rows(params string[] rowAttributes)
    {
        var rows = "";
        for (var i = 0; i < 3; i++)
            rows += $"<tr{(i < rowAttributes.Length ? rowAttributes[i] : "")}><td>row {i + 1}</td><td>b</td></tr>";
        return rows;
    }

    private static string Sized(params int[] heights)
    {
        var attributes = new string[heights.Length];
        for (var i = 0; i < heights.Length; i++) attributes[i] = $" style='height:{heights[i]}px'";
        return Rows(attributes);
    }

    [Test]
    public void RowsWithoutAHeightShareTheExtraHeight()
        => Assert.That(Pdf($"<table style='height:200px'>{Rows()}</table><p>after</p>"),
            Is.EqualTo(Pdf($"<table>{Sized(64, 64, 64)}</table><p>after</p>")));

    [Test]
    public void ARowWithAHeightKeepsItWhileOthersCanGrow()
        => Assert.That(Pdf($"<table style='height:200px'>{Sized(30)}</table>"),
            Is.EqualTo(Pdf($"<table>{Sized(30, 81, 81)}</table>")));

    [Test]
    public void ACellHeightAlsoHoldsItsRow()
        => Assert.That(Pdf("<table style='height:200px'><tr><td>a</td></tr><tr><td style='height:40px'>b</td></tr><tr><td>c</td></tr></table>"),
            Is.EqualTo(Pdf("<table><tr style='height:75px'><td>a</td></tr><tr><td style='height:40px'>b</td></tr><tr style='height:75px'><td>c</td></tr></table>")));

    [Test]
    public void RowsGrowWhenEveryRowHasAHeight()
        => Assert.That(Pdf($"<table style='height:200px'>{Sized(30, 30, 30)}</table>"),
            Is.EqualTo(Pdf($"<table>{Sized(64, 64, 64)}</table>")));

    [Test]
    public void TheExtraHeightIsSharedInProportionToTheRows()
        => Assert.That(Pdf($"<table style='height:200px;{Lines}'><tr><td>one<br>two<br>three</td></tr><tr><td>b</td></tr><tr><td>c</td></tr></table>"),
            Is.EqualTo(Pdf($"<table style='{Lines}'><tr style='height:112px'><td>one<br>two<br>three</td></tr><tr style='height:40px'><td>b</td></tr><tr style='height:40px'><td>c</td></tr></table>")));

    [Test]
    public void HeaderAndFooterRowsKeepTheirHeight()
    {
        const string Head = "<thead><tr><td>H</td></tr></thead>", Foot = "<tfoot><tr><td>F</td></tr></tfoot>";
        Assert.That(Pdf($"<table style='height:300px;{Lines}'>{Head}<tbody><tr><td>a</td></tr><tr><td>b</td></tr></tbody>{Foot}</table>"),
            Is.EqualTo(Pdf($"<table style='{Lines}'>{Head}<tbody><tr style='height:125px'><td>a</td></tr><tr style='height:125px'><td>b</td></tr></tbody>{Foot}</table>")));
    }

    // Chrome's own numbers: 20px lines, the extra height shared among the groups by their heights
    // with the spacing inside them, then among each group's rows.
    [TestCase("", "<tbody><tr><td>a</td></tr></tbody><tbody><tr style='height:40px'><td>b</td></tr></tbody>", 300, new[] { 100, 200 })]
    [TestCase("", "<tbody><tr style='height:20px'><td>a</td></tr><tr><td>b</td></tr></tbody><tbody><tr style='height:40px'><td>c</td></tr></tbody>", 160, new[] { 20, 60, 80 })]
    [TestCase("", "<tbody><tr><td>a</td></tr></tbody><tbody><tr style='height:30px'><td>b</td></tr><tr></tr></tbody>", 100, new[] { 40, 30, 30 })]
    [TestCase("border-spacing:10px;", "<tbody><tr><td>a</td></tr><tr><td>b</td></tr></tbody><tbody><tr><td>c</td></tr></tbody>", 170, new[] { 45, 45, 40 })]
    [TestCase("", "<thead><tr><td>h</td></tr></thead><tfoot><tr><td>f</td></tr></tfoot>", 100, new[] { 50, 50 })]
    public void RowGroupsShareTheExtraHeightBeforeTheirRows(string style, string groups, int height, int[] rows)
    {
        var css = $"<style>table{{border-spacing:0;font-size:16px;line-height:20px;{style}}}td{{padding:0;background:#cde}}</style>";
        var page = TableLayoutTests.Layout($"{css}<table style='height:{height}px'>{groups}</table>").Single();
        Assert.That(page.PaintBoxes.Select(box => Math.Round(box.Height / 0.75, 2)),
            Is.EqualTo(rows.Where((_, row) => row < page.PaintBoxes.Count).Select(row => (double)row)));
    }

    // The editors that write height:54px on a table of three 20px rows change nothing by it.
    [Test]
    public void AHeightTheRowsAlreadyExceedChangesNothing()
        => Assert.That(Pdf($"<table style='height:54px'>{Sized(18, 18, 18)}</table><p>after</p>"),
            Is.EqualTo(Pdf($"<table>{Sized(18, 18, 18)}</table><p>after</p>")));

    [Test]
    public void TheCaptionLiesOutsideTheHeight()
        => Assert.That(Pdf($"<table style='height:200px'><caption>Cap</caption>{Rows()}</table><p>after</p>"),
            Is.EqualTo(Pdf($"<table><caption>Cap</caption>{Sized(64, 64, 64)}</table><p>after</p>")));

    [Test]
    public void TheHeightIsTheBorderBoxUnlessContentBoxIsAsked()
    {
        const string Box = "border:5px solid #333;padding:7px";
        Assert.That(Pdf($"<table style='height:200px;{Box}'>{Rows()}</table>"),
            Is.EqualTo(Pdf($"<table style='{Box}'>{Sized(56, 56, 56)}</table>")));
        Assert.That(Pdf($"<table style='height:200px;box-sizing:content-box;{Box}'>{Rows()}</table>"),
            Is.EqualTo(Pdf($"<table style='height:224px;{Box}'>{Rows()}</table>")));
    }

    [TestCase("<table height='200'>{0}</table>", "<table style='height:200px'>{0}</table>")]
    [TestCase("<table><tr height='60'><td>a</td></tr></table>", "<table><tr style='height:60px'><td>a</td></tr></table>")]
    [TestCase("<table><tr><td height='60'>a</td><th height='70' style='font-weight:normal'>b</th></tr></table>", "<table><tr><td style='height:60px'>a</td><th style='height:70px;font-weight:normal'>b</th></tr></table>")]
    public void TheHeightAttributeIsTheCssHeight(string attribute, string css)
        => Assert.That(Pdf(attribute.Replace("{0}", Rows(), StringComparison.Ordinal)), Is.EqualTo(Pdf(css.Replace("{0}", Rows(), StringComparison.Ordinal))));

    [Test]
    public void AuthorCssWinsOverTheAttribute()
        => Assert.That(Pdf($"<table height='300' style='height:200px'>{Rows()}</table>"),
            Is.EqualTo(Pdf($"<table style='height:200px'>{Rows()}</table>")));

    // A flex container stretches a table without a height of its own, and leaves one with a height alone.
    [Test]
    public void AFlexContainerDoesNotStretchATableWithAHeight()
    {
        Assert.That(Pdf($"<div style='display:flex;height:260px'><table style='height:120px'>{Rows()}</table></div>"),
            Is.EqualTo(Pdf($"<div style='display:flex;height:260px;align-items:flex-start'><table style='height:120px'>{Rows()}</table></div>")));
        Assert.That(Pdf($"<div style='display:flex;height:200px'><table>{Sized(30)}</table></div>"),
            Is.EqualTo(Pdf($"<div style='display:flex;height:200px'><table>{Sized(30, 81, 81)}</table></div>")));
    }

    [TestCase("<table style='height:50%'><tr><td>a</td></tr></table>", "Percentage heights on tables")]
    [TestCase("<table style='min-height:200px'><tr><td>a</td></tr></table>", "Height limits apply")]
    [TestCase("<table style='max-height:200px'><tr><td>a</td></tr></table>", "Height limits apply")]
    public void HeightsChromeResolvesAnotherWayAreRefused(string html, string message)
        => Assert.That(Assert.Throws<FactsPdfException>(() => Pdf(html))!.Message, Does.Contain(message));
}
