using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// The legacy border attribute of a table, compared with Chrome sample by sample: an outset border of
/// that many pixels on the table and a 1px inset border on each of its cells, as hints below author
/// CSS. Each page is byte-identical to the page that states the same borders in CSS.
/// </summary>
[TestFixture]
public sealed class TableBorderAttributeTests
{
    private static readonly PdfOptions Page = new() { PageWidth = 300, PageHeight = 400, Margin = 20 };
    private const string Rows = "<tr><td>A</td><td>B</td></tr><tr><td>C</td><td>D</td></tr>";

    private static byte[] Pdf(string html)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(html, output, Page);
        return output.ToArray();
    }

    private static string Styled(string table, string cell) =>
        $"<style>table{{{table}}}td{{{cell}}}</style><table>{Rows}</table>";

    [TestCase("1", "1px")]
    [TestCase("3", "3px")]
    [TestCase("", "1px")]
    [TestCase("yes", "1px")]
    [TestCase("-2", "1px")]
    [TestCase("2px", "2px")]
    public void TheAttributeIsAnOutsetTableBorderAndInsetCellBorders(string value, string width)
        => Assert.That(Pdf($"<table border='{value}'>{Rows}</table>"),
            Is.EqualTo(Pdf(Styled($"border:{width} outset #000", "border:1px inset #000"))));

    [Test]
    public void ZeroAsksForNoBorder()
        => Assert.That(Pdf($"<table border='0'>{Rows}</table>"), Is.EqualTo(Pdf($"<table>{Rows}</table>")));

    [Test]
    public void AuthorCssWinsOverTheHint()
        => Assert.That(Pdf($"<style>table{{border:2px solid #c00}}td{{border-style:dashed}}</style><table border='5'>{Rows}</table>"),
            Is.EqualTo(Pdf(Styled("border:2px solid #c00", "border:1px dashed #c00"))));

    // The cell's colour is inherited: from the row, the row group or the table, else its own text colour.
    [TestCase("<table border='1' style='border-color:#c00'><tr><td>A</td></tr></table>", "#c00")]
    [TestCase("<table border='1' style='border-color:#c00'><tr style='border-color:#00f'><td>A</td></tr></table>", "#00f")]
    [TestCase("<table border='1' style='border-color:#c00'><tbody style='border-color:#080'><tr><td>A</td></tr></tbody></table>", "#080")]
    [TestCase("<table border='1' style='border-color:#c00'><tr><td style='color:#080;border-color:#00f'>A</td></tr></table>", "#00f")]
    public void ACellInheritsItsBorderColour(string html, string colour)
    {
        var expected = html.Replace(" border='1'", "").Replace("<td", $"<td data-x style='border:1px inset {colour}'", StringComparison.Ordinal);
        if (html.Contains("<td style=", StringComparison.Ordinal))
            expected = html.Replace(" border='1'", "").Replace("<td style='", $"<td style='border:1px inset {colour};", StringComparison.Ordinal);
        expected = expected.Replace("<table style='border-color:#c00'", "<table style='border:1px outset #c00'", StringComparison.Ordinal);
        Assert.That(Pdf(html), Is.EqualTo(Pdf(expected)));
    }

    [Test]
    public void TwoToneSidesOfTablesAndCellsAreShadedFromTheTextColour()
        => Assert.That(Pdf("<table style='color:#036;border:3px outset'><tr><td style='border:2px inset'>A</td></tr></table>"),
            Is.EqualTo(Pdf("<table style='color:#036;border:3px outset #036'><tr><td style='border:2px inset #036'>A</td></tr></table>")));

    [Test]
    public void ANestedTableWithoutTheAttributeHasNoBorders()
        => Assert.That(Pdf($"<table border='1'><tr><td><table>{Rows}</table></td></tr></table>"),
            Is.EqualTo(Pdf($"<table style='border:1px outset #000'><tr><td style='border:1px inset #000'><table>{Rows}</table></td></tr></table>")));

    [Test]
    public void InACollapsedTableOnePixelIsASolidLine()
        => Assert.That(Pdf($"<table border='1' style='border-collapse:collapse'>{Rows}</table>"),
            Is.EqualTo(Pdf($"<style>td{{border:1px solid #000}}</style><table style='border-collapse:collapse;border:1px solid #000'>{Rows}</table>")));

    // Inset ranks as ridge and outset as groove, below dotted; equal ranks go to the earlier cell.
    [TestCase("inset #c00", "outset #00c", "solid #c00")]
    [TestCase("outset #00c", "inset #c00", "solid #c00")]
    [TestCase("groove #080", "outset #00c", "solid #080")]
    [TestCase("ridge #c0c", "dotted #080", "dotted #080")]
    public void CollapsedOnePixelSidesRankAsChromeRanksThem(string first, string second, string shared)
    {
        string Solid(string border) => border.StartsWith("dotted", StringComparison.Ordinal) ? border : "solid " + border[(border.IndexOf(' ') + 1)..];
        var actual = $"<table style='border-collapse:collapse'><tr><td style='border:1px {first}'>A</td><td style='border:1px {second}'>B</td></tr></table>";
        var expected = "<table style='border-collapse:collapse'><tr>" +
            $"<td style='border:1px {Solid(first)};border-right:1px {shared}'>A</td>" +
            $"<td style='border:1px {Solid(second)};border-left:1px {shared}'>B</td></tr></table>";
        Assert.That(Pdf(actual), Is.EqualTo(Pdf(expected)));
    }

    [Test]
    public void AWiderTwoToneSideInACollapsedTableIsRefused()
    {
        var error = Assert.Throws<FactsPdfException>(() => Pdf($"<table border='2' style='border-collapse:collapse'>{Rows}</table>"))!;
        Assert.That(error.Code, Is.EqualTo("FPDF1201"));
    }
}
