using System.Text;
using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// font-size takes any positive size, as Chrome does: there is no 144pt ceiling, an absolute size may be
/// below 1pt, and the computed size is clamped to Chrome's maximum of 10000px (7500pt). A line taller than
/// the page fails FPDF1302 like any other oversized line; zero and relative sizes below 1pt still fail
/// FPDF1202 (not modelled).
/// </summary>
[TestFixture]
public sealed class FontSizeRangeTests
{
    private static readonly PdfOptions Page = new() { PageWidth = 1000, PageHeight = 1000, Margin = 20, Tagged = false };
    private static readonly PdfOptions Huge = new() { PageWidth = 14_400, PageHeight = 14_400, Margin = 0, Tagged = false };

    private static string Render(string html, PdfOptions? options = null)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(html, output, options ?? Page);
        return Encoding.ASCII.GetString(output.ToArray());
    }

    private static string Code(string html, PdfOptions? options = null)
    {
        using var output = new MemoryStream();
        var error = Assert.Throws<FactsPdfException>(() => PdfConverter.Convert(html, output, options ?? Page));
        Assert.That(output.Length, Is.Zero);
        return error!.Code;
    }

    [Test]
    public void SizesAbove144ptPaintAtTheirSize()
    {
        var pdf = Render("<p style='font-size:13pc;margin:0'>A</p>");
        Assert.That(pdf, Is.EqualTo(Render("<p style='font-size:156pt;margin:0'>A</p>")));
        Assert.That(pdf, Does.Contain(" 156 Tf "));
        Assert.That(Render("<div style='font-size:100pt'><p style='font-size:3em;margin:0'>A</p></div>"),
            Is.EqualTo(Render("<p style='font-size:300pt;margin:0'>A</p>")));
    }

    [Test]
    public void AbsoluteSizesBelow1ptPaintAtTheirSize()
    {
        var pdf = Render("<p style='font-size:0.5pt'>Fine print</p>");
        Assert.That(pdf, Does.Contain(" 0.5 Tf "));
        // An em of an absolute parent stays absolute (Blink's IsAbsoluteSize), so it may go below 1pt too.
        Assert.That(Render("<div style='font-size:4pt'><p style='font-size:0.125em'>Fine print</p></div>"),
            Is.EqualTo(pdf));
    }

    // Chrome applies no minimum font size in print: 0.1em of 10pt prints at 1pt (measured), so a relative
    // size below 1pt paints at its computed size like an absolute one.
    [TestCase("5%")][TestCase("0.05em")][TestCase("0.05rem")]
    public void RelativeSizesBelow1ptPaintAtTheirComputedSize(string size)
        => Assert.That(Render($"<p style='font-size:{size}'>Fine print</p>"),
            Is.EqualTo(Render("<p style='font-size:0.6pt'>Fine print</p>")));

    // Chrome clamps the computed size to 10000px; a child em of the clamped size is clamped again.
    [Test]
    public void ComputedSizesClampTo10000px()
    {
        var clamped = Render("<p style='font-size:7500pt;margin:0'>A</p>", Huge);
        Assert.That(Render("<p style='font-size:20000px;margin:0'>A</p>", Huge), Is.EqualTo(clamped));
        Assert.That(Render("<div style='font-size:10000px'><p style='font-size:2em;margin:0'>A</p></div>", Huge),
            Is.EqualTo(clamped));
    }

    [Test]
    public void ALineTallerThanThePageFailsAsOverflowNotAsAnInvalidValue()
        => Assert.That(Code("<p style='font-size:999pt'>A</p>"), Is.EqualTo("FPDF1302"));

    [TestCase("<p style='font-size:0'>A</p>")]
    [TestCase("<p style='font-size:0pt'>A</p>")]
    [TestCase("<p style='font-size:-1pt'>A</p>")]
    public void ZeroAndNegativeSizesFailExplicitly(string html)
        => Assert.That(Code(html), Is.EqualTo("FPDF1202"));
}
