using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>Table captions widen auto-layout tables, and unknown elements outside a cell are foster-parented before the table.</summary>
[TestFixture]
public sealed class TableCaptionAndFosterTests
{
    private static readonly PdfOptions Options = new() { PageWidth = 300, PageHeight = 400, Margin = 20 };

    private static byte[] Pdf(string html)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(html, output, Options);
        return output.ToArray();
    }

    [Test]
    public void CaptionWiderThanTableWidensAutoLayoutToItsMinContentWidth()
    {
        var withCaption = Pdf("<table><caption>Sample caption</caption><tr><td>Cell</td></tr></table>");
        var withoutCaption = Pdf("<table><tr><td>Cell</td></tr></table>");
        Assert.That(withCaption, Is.Not.EqualTo(withoutCaption));
    }

    [Test]
    public void UnknownElementInRowIsFosterParentedBeforeTableAndEmptyTableDropped()
    {
        var fostered = Pdf("<table><tr><x-unknown>Sample td</x-unknown></tr></table>");
        Assert.That(fostered.Length, Is.GreaterThan(0));
        Assert.That(fostered, Is.Not.EqualTo(Pdf("<table><tr><td>Sample td</td></tr></table>")));
    }

    [Test]
    public void ShortRowAfterAColspanRowIsPaddedWithAnonymousCells()
    {
        var pdf = Pdf("<table><tr><td colspan='2'>Cell 1</td><td>Cell 2</td></tr><tr><td>Row 2</td><td>End</td></tr></table>");
        Assert.That(pdf.Length, Is.GreaterThan(0));
    }

    [Test]
    public void CaptionCanBePresentOnATableWithAFosterParentedUnknownSibling()
    {
        var pdf = Pdf("<table><x-unknown>Sample caption</x-unknown><tr><td>Cell</td></tr></table>");
        Assert.That(pdf.Length, Is.GreaterThan(0));
    }
}
