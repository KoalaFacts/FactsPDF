using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// The image an img draws, chosen as Chrome chooses it (HTML "select an image source"): in a picture, the
/// first source before the img that has a srcset candidate; otherwise the img's own srcset, which wins over
/// src; otherwise src. Only choices that need no device pixel ratio or viewport are made: one candidate,
/// without a descriptor or with 1x. Everything else fails FPDF1103. An image map (usemap) changes nothing
/// on paper: Chrome paints the image as it is and writes no link annotation for its areas.
/// </summary>
[TestFixture]
public sealed class PictureSourceTests
{
    private static readonly PdfOptions Page = new() { Tagged = false, PageWidth = 260, PageHeight = 300, Margin = 12,
        Images = new Dictionary<string, PdfImage>
        {
            ["logo"] = PdfImage.FromBytes(PngFixture.Image([0, 80, 100], type: 0)),
            ["photo"] = PdfImage.FromBytes(PngFixture.Image([0, 200, 30], type: 0)),
        } };

    private static byte[] Pdf(string html) => TableLayoutTests.Pdf(html, Page);

    private static FactsPdfException Fails(string html)
    {
        using var output = new MemoryStream();
        var error = Assert.Throws<FactsPdfException>(() => PdfConverter.Convert(html, output, Page))!;
        Assert.That(output.Length, Is.Zero);
        return error;
    }

    private static readonly byte[] Photo = Pdf("<p>A <img src='photo'> B</p>");

    [TestCase("<source srcset='photo' type='image/png'>")]
    [TestCase("<source srcset='photo' type=' IMAGE/JPEG '>")]
    [TestCase("<source srcset='photo' type='image/gif'>")]
    [TestCase("<source srcset='photo 1x' sizes='50vw'>")]
    [TestCase("<source srcset='  photo  '>")]
    [TestCase("<source src='logo'><source srcset=''><source srcset='photo'><source srcset='logo'>")]
    public void APictureDrawsTheFirstSourceWithACandidate(string sources)
        => Assert.That(Pdf("<p>A <picture>" + sources + "<img src='logo'></picture> B</p>"), Is.EqualTo(Photo), sources);

    [TestCase("<img src='logo' srcset='photo'>")]
    [TestCase("<img src='logo' srcset='photo 1x' sizes='100vw'>")]
    [TestCase("<img srcset='photo'>")]
    public void AnImgSrcsetCandidateWinsOverSrc(string img)
        => Assert.That(Pdf("<p>A " + img + " B</p>"), Is.EqualTo(Photo), img);

    // Over-correction: a white-space srcset has no candidate, so src decides; sources outside a picture do nothing.
    [TestCase("<p>A <img src='logo' srcset=' '> B</p>", "<p>A <img src='logo'> B</p>")]
    [TestCase("<p>A <span><source srcset='photo'></span><img src='logo'> B</p>", "<p>A <span></span><img src='logo'> B</p>")]
    public void WithoutACandidateTheImgSrcIsDrawn(string html, string expected)
        => Assert.That(Pdf(html), Is.EqualTo(Pdf(expected)), html);

    [TestCase("<p><img src='logo' srcset='photo 2x'></p>")]
    [TestCase("<p><img src='logo' srcset='photo 100w' sizes='50vw'></p>")]
    [TestCase("<p><img src='logo' srcset='photo 1x, logo 2x'></p>")]
    [TestCase("<p><img src='logo' srcset='photo,'></p>")]
    [TestCase("<p><img srcset='https://example.com/a.png'></p>")]
    [TestCase("<p><picture><source srcset='photo' type='image/avif'><img src='logo'></picture></p>")]
    [TestCase("<p><picture><source srcset='photo' type='image/png;q=1'><img src='logo'></picture></p>")]
    [TestCase("<p><picture><source srcset='photo' width='20' height='10'><img src='logo'></picture></p>")]
    [TestCase("<p><picture><source srcset='photo 1x, logo 2x'><img src='logo'></picture></p>")]
    [TestCase("<p><picture><source media='print' srcset='photo'><img src='logo'></picture></p>")]
    public void ChoicesThatNeedAPixelRatioOrAnotherFormatFail(string html)
        => Assert.That(Fails(html).Code, Is.EqualTo("FPDF1103"), html);

    [Test]
    public void AnImageMapChangesNothingOnPaper()
        => Assert.That(Pdf("<p>A <img src='logo' usemap='#m'> <map name='m'><area shape='rect' coords='0,0,1,1' href='x' alt='a'></map> B</p>"),
            Is.EqualTo(Pdf("<p>A <img src='logo'> <map name='m'><area shape='rect' coords='0,0,1,1' href='x' alt='a'></map> B</p>")));
}
