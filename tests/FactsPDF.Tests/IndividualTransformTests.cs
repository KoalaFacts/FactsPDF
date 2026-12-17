using System.Text;
using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// The individual CSS Transforms Level 2 properties translate and scale feed the same paint-effect
/// pipeline as the transform list, in translate -> scale -> transform order.
/// </summary>
[TestFixture]
public sealed class IndividualTransformTests
{
    private static readonly PdfOptions Page = new() { PageWidth = 300, PageHeight = 400, Margin = 20 };

    private static string Pdf(string declarations)
    {
        var html = "<!doctype html><html><head><style>@page{size:300pt 400pt;margin:20pt}body{margin:0;font-size:12pt}</style></head>" +
            "<body><div class='wrap' style='width:200pt;padding:6pt;background:#f4f4f6'>" +
            $"<div class='target' style='width:80pt;padding:4pt;border:1pt solid #444;background:#e8eef8;{declarations}'>Target<br>Second line</div>" +
            "<div style='height:10pt;background:#ddd'>After</div></div></body></html>";
        using var output = new MemoryStream();
        PdfConverter.Convert(html, output, Page);
        return Encoding.Latin1.GetString(output.ToArray());
    }

    private static FactsPdfException Fails(string declarations) =>
        Assert.Throws<FactsPdfException>(() => Pdf(declarations))!;

    [TestCase("translate:10px 20px", "transform:translate(10px,20px)")]
    [TestCase("translate:10px", "transform:translate(10px)")]
    [TestCase("translate:10px 20px 3pt", "transform:translate3d(10px,20px,3pt)")]
    [TestCase("translate:50% -25%", "transform:translate(50%,-25%)")]
    [TestCase("scale:1.5", "transform:scale(1.5)")]
    [TestCase("scale:1.5 2", "transform:scale(1.5,2)")]
    [TestCase("scale:150% 50%", "transform:scale(150%,50%)")]
    [TestCase("scale:1.5 2 3", "transform:scale3d(1.5,2,3)")]
    public void SingleIndividualPropertyEqualsItsTransformFunction(string individual, string longhand)
    {
        Assert.That(Pdf(individual), Is.EqualTo(Pdf(longhand)));
    }

    [Test]
    public void TranslateThenScaleComposesBeforeTheTransformList()
    {
        Assert.That(Pdf("translate:10px 20px;scale:1.5;transform:translateX(4px)"),
            Is.EqualTo(Pdf("transform:translate(10px,20px) scale(1.5) translateX(4px)")));
    }

    [Test]
    public void UnitlessScaleMathAcceptsANumberResult()
    {
        Assert.That(Pdf("scale:calc(1 + 0.5)"), Is.EqualTo(Pdf("scale:1.5")));
        Assert.That(Pdf("scale:clamp(1, 1.5, 2)"), Is.EqualTo(Pdf("scale:1.5")));
    }

    [Test]
    public void TranslateMathResolvesLengths()
    {
        Assert.That(Pdf("translate:calc(8px + 4px) 10px"), Is.EqualTo(Pdf("translate:12px 10px")));
    }

    [Test]
    public void IdentityIndividualTransformsPaintAsAbsent()
    {
        var plain = Pdf("");
        Assert.That(Pdf("translate:0px 0%;scale:1"), Is.EqualTo(plain));
    }

    [Test]
    public void CssWideKeywordsResetTheIndividualProperties()
    {
        Assert.That(Pdf("translate:12px;scale:2;translate:initial;scale:initial"), Is.EqualTo(Pdf("")));
        Assert.That(Pdf("translate:12px;scale:2;translate:unset;scale:unset"), Is.EqualTo(Pdf("")));
    }

    [TestCase("scale:12px")]
    [TestCase("scale:1px 2px")]
    [TestCase("translate:red")]
    [TestCase("translate:10px 20px 30px 40px")]
    public void InvalidIndividualTransformValuesFail(string declaration)
    {
        Assert.That(Fails(declaration).Code, Is.EqualTo("FPDF1202"));
    }
}
