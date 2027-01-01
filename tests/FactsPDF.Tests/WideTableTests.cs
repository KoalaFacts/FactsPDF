using System.Text;
using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>A table whose columns need more room than its block has overflows it, and the page prints scaled down, as in Chrome 159.</summary>
[TestFixture]
public sealed class WideTableTests
{
    private static readonly PdfOptions Page = new() { Tagged = false, PageWidth = 240, PageHeight = 200, Margin = 20 };
    private const string Sheet = "<style>body{margin:0}table{border-spacing:0}td{padding:0;font-size:10pt}</style>";

    private static string Print(string html)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(Sheet + html, output, Page);
        return Encoding.Latin1.GetString(output.ToArray());
    }

    private static string Row(int letters) => "<table><tr><td>" + new string('A', letters) + "</table>";

    [Test]
    public void ThePageIsScaledToTheWidthOfTheTable()
    {
        // 40 letters of 6pt are 240pt on a page area of 200pt, which Chrome takes as 267 whole CSS pixels: 200.25/240.
        Assert.That(Print(Row(40)), Does.Contain("q 0.834375 0 0 0.834375 0 0 cm\n").And.Not.Contain(" re W n"));
        Assert.That(Print(Row(33)), Does.Not.Contain(" cm\n"));
    }

    [Test]
    public void PastOneAndAHalfPagesTheRestIsCutAtThePageArea() =>
        Assert.That(Print(Row(60)), Does.Contain("q 0.6666667 0 0 0.6666667 0 0 cm\n0 0 330.75 300 re W n\n"));

    [Test]
    public void ATableThatAClippingBoxCutsDoesNotScaleThePage() =>
        Assert.That(Print("<div style='overflow:hidden;width:100pt'>" + Row(40) + "</div>"), Does.Not.Contain(" 0 0 cm\n"));

    [Test]
    public void ACutPageWithMarginBoxesIsRefused() =>
        Assert.That(Assert.Throws<FactsPdfException>(() => Print("<style>@page{background-color:#eee}</style>" + Row(60)))!.Code, Is.EqualTo("FPDF1302"));
}
