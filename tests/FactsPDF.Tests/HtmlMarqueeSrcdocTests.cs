using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>Marquee prints Chrome's blank line box, and an iframe's plain-text srcdoc prints inside its border.</summary>
[TestFixture]
public sealed class HtmlMarqueeSrcdocTests
{
    private static readonly PdfOptions Options = new() { PageWidth = 300, PageHeight = 400, Margin = 20 };

    private static byte[] Pdf(string html)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(html, output, Options);
        return output.ToArray();
    }

    [Test]
    public void MarqueePrintsABlankLineBoxBetweenNeighbours()
    {
        var withMarquee = Pdf("<p>Before</p><marquee>Sample marquee</marquee><p>After</p>");
        var withoutMarquee = Pdf("<p>Before</p><p>After</p>");
        Assert.That(withMarquee, Is.Not.EqualTo(withoutMarquee));
    }

    [Test]
    public void PlainTextSrcdocPrintsInsideTheIframe()
    {
        Assert.That(Pdf("<iframe srcdoc='compat'></iframe>"), Is.Not.EqualTo(Pdf("<iframe></iframe>")));
    }

    [TestCase("<iframe srcdoc='<p>compat</p>'></iframe>")]
    [TestCase("<iframe srcdoc='<b>compat</b>'></iframe>")]
    public void MarkupSrcdocFailsExplicitly(string html)
    {
        var error = Assert.Throws<FactsPdfException>(() => Pdf(html));
        Assert.That(error!.Code, Is.EqualTo("FPDF1103"));
    }
}
