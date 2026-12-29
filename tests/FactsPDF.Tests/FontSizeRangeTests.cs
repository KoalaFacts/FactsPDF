using System.Text;
using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// font-size takes zero and any positive size, as Chrome does: there is no 144pt ceiling, an absolute size may be
/// below 1pt, and the computed size is clamped to Chrome's maximum of 10000px (7500pt). A line taller than
/// the page fails FPDF1302 like any other oversized line. Text of size zero is laid out and paints nothing.
/// </summary>
[TestFixture]
public sealed class FontSizeRangeTests
{
    private static readonly PdfOptions Page = new() { PageWidth = 1000, PageHeight = 1000, Margin = 20, Tagged = false };
    private static readonly PdfOptions Huge = new() { PageWidth = 14_400, PageHeight = 14_400, Margin = 0, Tagged = false };

    private const string Plain = "<style>*{margin:0}</style>";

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

    [TestCase("0")]
    [TestCase("0pt")]
    [TestCase("0%")]
    [TestCase("0em")]
    [TestCase("0rem")]
    public void TextOfNoSizePaintsNothingAndTakesNoRoom(string size)
    {
        Assert.That(Render(Plain + $"<p style='font-size:{size}'>Gone</p><p>After</p>"), Is.EqualTo(Render(Plain + "<p>After</p>")));
        Assert.That(Render(Plain + $"<p>A <span style='font-size:{size}'>gone </span>B</p>"), Does.Contain(" 34.4 ").And.Not.Contain("676F6E65").IgnoreCase);
        // An absolute or root size comes back from it; a multiple of nothing does not.
        Assert.That(Render(Plain + $"<div style='font-size:{size}'><p style='font-size:1rem'>Back</p><p style='font-size:2em'>gone</p></div>"),
            Is.EqualTo(Render(Plain + "<p style='font-size:1rem'>Back</p>")));
    }

    [Test]
    public void ALineHeightKeepsTheRoomOfTextOfNoSize()
        => Assert.That(Render(Plain + "<p style='font-size:0;line-height:30pt'>Gone</p><p>After</p>"),
            Is.EqualTo(Render(Plain + "<p style='padding-top:30pt'>After</p>")));

    // The usual way to close the gaps between inline blocks, and its two columns of half the width stay on one line.
    [Test]
    public void SpacesOfNoSizeCloseTheGapsBetweenInlineBlocks()
    {
        const string Column = "<div style='display:inline-block;width:50%;font-size:12pt'>C</div>";
        Assert.That(Render(Plain + $"<div style='font-size:0'>{Column} {Column}</div>"), Is.EqualTo(Render(Plain + $"<div style='font-size:0'>{Column}{Column}</div>")));
    }

    [TestCase("<ul style='font-size:0'><li>gone</li></ul>")]
    [TestCase("<ol style='font-size:0'><li>gone</li></ol>")]
    [TestCase("<ul style='font-size:0;list-style:square'><li>gone</li></ul>")]
    [TestCase("<pre style='font-size:0'>a\tb</pre>")]
    [TestCase("<p style='font-size:0;text-shadow:1pt 1pt red;text-decoration:underline'><a href='https://example.com'>gone</a></p>")]
    public void NothingOfAnElementOfNoSizeIsPainted(string html)
    {
        var pdf = Render(Plain + html + "<p>After</p>");
        Assert.That(pdf, Does.Not.Contain("NaN").And.Not.Contain("/URI"));
        Assert.That(pdf.Split(" Tj").Length + pdf.Split(" TJ").Length, Is.EqualTo(3));
        Assert.That(pdf, Is.EqualTo(Render(Plain + "<p>After</p>")));
    }

    [TestCase("<p style='font-size:-1pt'>A</p>")]
    [TestCase("<p style='font-size:-1em'>A</p>")]
    [TestCase("<pre style='font-size:0;tab-size:20pt'>A\tB</pre>")]
    public void NegativeSizesAndTabsOfALengthInNoSizeFailExplicitly(string html)
        => Assert.That(Code(html), Is.EqualTo("FPDF1202"));
}
