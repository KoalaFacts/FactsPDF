using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// What a prefixer writes around flexbox, a display:table image and a size attribute on an element without one:
/// compared with Chrome on 19 sample pages.
/// </summary>
[TestFixture]
public sealed class PrefixedDisplayTests
{
    private const string Body = "<div class='x'><div>one</div><div>two</div></div><p>after</p>";

    private static byte[] Pdf(string html)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(html, output, new PdfOptions { PageWidth = 400, PageHeight = 300, Margin = 20 });
        return output.ToArray();
    }

    private static byte[] Styled(string declarations) => Pdf("<style>.x{" + declarations + "}</style>" + Body);

    [TestCase("display:-webkit-box;display:flex")]
    [TestCase("display:-webkit-box!important;display:flex!important")]
    [TestCase("display:-webkit-box;display:flex!important")]
    [TestCase("display:-webkit-flex")]
    [TestCase("display:flex;-webkit-box-pack:center;-webkit-box-orient:vertical;-webkit-box-direction:normal;-webkit-box-align:end;-webkit-box-flex:1;-webkit-box-ordinal-group:2")]
    public void ThePrefixedSpellingsAroundFlexChangeNothing(string declarations)
        => Assert.That(Styled(declarations), Is.EqualTo(Styled("display:flex")));

    [Test]
    public void WebkitInlineFlexIsInlineFlex()
        => Assert.That(Styled("display:-webkit-inline-box;display:-webkit-inline-flex"), Is.EqualTo(Styled("display:inline-flex")));

    // Nothing replaces the 2009 box model here: a later declaration that is less important does not.
    [TestCase("display:-webkit-box")]
    [TestCase("display:-webkit-box!important;display:flex")]
    [TestCase("display:flex;display:-webkit-box")]
    public void TheOldBoxModelItselfIsRefused(string declarations)
        => Assert.That(Assert.Throws<FactsPdfException>(() => Styled(declarations))!.Code, Is.EqualTo("FPDF1202"));

    [Test]
    public void ASizeAttributeOnAnElementWithoutOneChangesNothingButStillSelects()
    {
        Assert.That(Pdf("<div size='A4'>a</div><p size='3'>b <span size='7'>c</span></p>"), Is.EqualTo(Pdf("<div>a</div><p>b <span>c</span></p>")));
        Assert.That(Pdf("<style>div[size='A4']{width:100px;background:#eee}</style><div size='A4'>a</div>"),
            Is.EqualTo(Pdf("<style>div{width:100px;background:#eee}</style><div>a</div>")));
    }

    [Test]
    public void DisplayTableOnAnImageMakesItABlock()
    {
        const string image = "<svg class='i' width='40' height='40' viewBox='0 0 40 40'><rect width='40' height='40' fill='#28c'/></svg>";
        Assert.That(Pdf("<style>.i{display:table;margin:0 auto}</style><div>before " + image + " after</div>"),
            Is.EqualTo(Pdf("<style>.i{display:block;margin:0 auto}</style><div>before " + image + " after</div>")));
    }
}
