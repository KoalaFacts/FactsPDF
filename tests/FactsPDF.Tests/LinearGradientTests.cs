using System.Text;
using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// linear-gradient() backgrounds: the gradient line, the stops, translucent stops, borders and the places where a
/// gradient is refused. The expected geometry and colours were read from Chrome's print output.
/// </summary>
[TestFixture]
public sealed class LinearGradientTests
{
    private static readonly PdfOptions Page = new() { PageWidth = 300, PageHeight = 240, Margin = 20 };
    private const string Reset = "<!DOCTYPE html><style>html,body,p,ul{margin:0;padding:0}td,th{padding:0}</style>";
    private const string Box = "width:120pt;height:60pt;box-sizing:border-box";

    private static string Pdf(string html, PdfOptions? options = null)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(Reset + html, output, options ?? Page);
        return Encoding.Latin1.GetString(output.ToArray());
    }

    private static string Draw(string css) => Pdf($"<div style='{Box};{css}'></div>");

    private static FactsPdfException Failure(string html) =>
        Assert.Throws<FactsPdfException>(() => Pdf(html))!;

    private static int Count(string text, string part) => text.Split(part).Length - 1;

    // The line runs through the centre of the box; y points up from the lower left corner.
    [TestCase("red,blue", "60 60 60 0")]
    [TestCase("to top,red,blue", "60 0 60 60")]
    [TestCase("to right,red,blue", "0 30 120 30")]
    [TestCase("270deg,red,blue", "120 30 0 30")]
    [TestCase(".25turn,red,blue", "0 30 120 30")]
    [TestCase("45deg,red,blue", "15 -15 105 75")]
    [TestCase("to bottom right,red,blue", "36 78 84 -18")]
    [TestCase("90deg,red 25%,blue 75%", "0 30 120 30")]
    // Stops outside the box move the ends of the shading.
    [TestCase("90deg,red -10%,blue 60pt,lime 150%", "-12 30 180 30")]
    public void TheGradientLineFollowsItsDirection(string arguments, string coordinates) =>
        Assert.That(Draw($"background:linear-gradient({arguments})"), Does.Contain($"/Coords [{coordinates}]"));

    [TestCase("linear-gradient(red,lime,blue)", "linear-gradient(180deg,red 0,lime 50%,blue 100%)")]
    [TestCase("linear-gradient(red 0 50%,blue 50%)", "linear-gradient(red,red 50%,blue 50%,blue)")]
    [TestCase("linear-gradient(red,lime 40pt,blue 20pt)", "linear-gradient(red,lime 40pt,blue 40pt)")]
    [TestCase("-webkit-linear-gradient(left,red,blue)", "linear-gradient(to right,red,blue)")]
    [TestCase("-webkit-linear-gradient(30deg,red,blue)", "linear-gradient(60deg,red,blue)")]
    public void EquivalentGradientsDrawTheSame(string gradient, string same) =>
        Assert.That(Draw("background:" + gradient), Is.EqualTo(Draw("background:" + same)));

    [TestCase("background:linear-gradient(red,blue) center / 100% 100% repeat scroll #0f0", "background-color:#0f0;background-image:linear-gradient(red,blue)")]
    [TestCase("background-size:cover;background-position:50% 0;background-image:linear-gradient(red,blue)", "background:linear-gradient(red,blue)")]
    [TestCase("--a:red;background:linear-gradient(var(--a),blue)", "background:linear-gradient(red,blue)")]
    [TestCase("color:red;background:linear-gradient(currentcolor,blue)", "color:red;background:linear-gradient(red,blue)")]
    [TestCase("background-image:linear-gradient(red,blue);background:#eee", "background:#eee")]
    [TestCase("background:linear-gradient(red,blue);background-image:none", "")]
    [TestCase("background:none red", "background:red")]
    [TestCase("background:#abc no-repeat", "background:#abc")]
    // The shorthand resets a placement declared before it.
    [TestCase("background-size:5pt;background:linear-gradient(red,blue)", "background:linear-gradient(red,blue)")]
    public void TheShorthandAndItsLonghandsCascade(string css, string same) =>
        Assert.That(Draw(css), Is.EqualTo(Draw(same)));

    [Test]
    public void ATranslucentGradientIsAnOpaqueOneUnderASoftMask()
    {
        var fade = Draw("background:linear-gradient(90deg,transparent,#c00)");
        // Colours mix premultiplied: a fade from transparent black never darkens the red.
        Assert.That(fade, Does.Contain("/DeviceRGB /Coords [0 30 120 30] /Extend [true true] /Function << /FunctionType 2 /Domain [0 1] /N 1 /C0 [0.8 0 0] /C1 [0.8 0 0] >>"));
        Assert.That(fade, Does.Contain("/DeviceGray /Coords [0 30 120 30] /Extend [true true] /Function << /FunctionType 2 /Domain [0 1] /N 1 /C0 [0] /C1 [1] >>"));
        Assert.That(fade, Does.Contain("/S /Luminosity"));

        var uniform = Draw("background:linear-gradient(rgba(255,0,0,.4),rgba(0,0,255,.4))");
        Assert.That(uniform, Does.Contain("/A66 gs /Sh1 sh").And.Not.Contain("/SMask"), "one opacity needs no mask");
        Assert.That(Draw("background:linear-gradient(transparent,transparent)"), Does.Not.Contain(" sh Q"));
    }

    [Test]
    public void AGradientRepeatsUnderABorderThatShowsIt()
    {
        const string gradient = "background-image:linear-gradient(red,blue);";
        var solid = Draw(gradient + "border:6pt solid #000");
        Assert.That(solid, Does.Contain("/Coords [54 48 54 0]"), "the image is as large as the padding box");
        Assert.That(Count(solid, " sh Q"), Is.EqualTo(1));
        Assert.That(Count(Draw(gradient + "border:6pt solid rgba(0,0,0,.5)"), " sh Q"), Is.EqualTo(9));
        Assert.That(Count(Draw(gradient + "border-left:6pt dashed #000"), " sh Q"), Is.EqualTo(2));
        Assert.That(Count(Draw(gradient + "border:6pt dashed #000;background-repeat:no-repeat"), " sh Q"), Is.EqualTo(1));
        Assert.That(Count(Draw(gradient + "border:6pt dashed #000;background-clip:padding-box"), " sh Q"), Is.EqualTo(1));
    }

    [TestCase("<p style='background:linear-gradient(red,blue)'>a</p>")]
    [TestCase("<p>a <span style='background:linear-gradient(red,blue)'>b</span></p>")]
    [TestCase("<ul style='background:linear-gradient(red,blue)'><li>a</ul>")]
    [TestCase("<table><tr><td style='background:linear-gradient(red,blue)'>a</table>")]
    [TestCase("<table style='background:linear-gradient(red,blue)'><tr><td>a</table>")]
    [TestCase("<div style='border-radius:8pt;background:linear-gradient(red,blue)'>a</div>")]
    [TestCase("<div style='opacity:.5;background:linear-gradient(red,blue)'>a</div>")]
    public void EveryPaintedBoxTakesAGradient(string html) =>
        Assert.That(Count(Pdf(html), " sh Q"), Is.EqualTo(1));

    [Test]
    public void OnlyAGradientAlongTheLinesContinuesAcrossPages()
    {
        const string tall = "<div style='background:linear-gradient(";
        var lines = "'>" + string.Concat(Enumerable.Repeat("<p>line</p>", 25)) + "</div>";
        Assert.That(Count(Pdf(tall + "90deg,red,blue)" + lines), " sh Q"), Is.EqualTo(2));
        Assert.That(Failure(tall + "red,blue)" + lines).Code, Is.EqualTo("FPDF1302"));
    }

    [TestCase("background:radial-gradient(red,blue)")]
    [TestCase("background:repeating-linear-gradient(red,blue 5pt)")]
    [TestCase("background:linear-gradient(red)")]
    [TestCase("background:linear-gradient(red,20%,blue)")]
    [TestCase("background:linear-gradient(in oklch,red,blue)")]
    [TestCase("background:linear-gradient(oklch(0.6 0.2 30),blue)")]
    [TestCase("background:linear-gradient(to left right,red,blue)")]
    [TestCase("background:linear-gradient(left,red,blue)")]
    [TestCase("background:linear-gradient(red,blue),#fff")]
    [TestCase("background:linear-gradient(red,blue) fixed")]
    [TestCase("background-image:url(a.png)")]
    [TestCase("background:linear-gradient(red,blue) 0 0 / 10pt 10pt")]
    [TestCase("background-image:linear-gradient(red,blue);background-size:50%")]
    [TestCase("background-image:linear-gradient(red,blue);background-position:5pt 0")]
    [TestCase("background-image:linear-gradient(red,blue);background-repeat:repeat-x")]
    public void AGradientThatWouldBeDrawnDifferentlyIsRefused(string css) =>
        Assert.That(Failure($"<div style='{css}'>a</div>").Code, Is.EqualTo("FPDF1202"));

    [Test]
    public void CurrentColorOfInlineTextFailsWithFirstLineRules()
    {
        // Chrome paints the span with the colour of the first line.
        const string page = "<style>p::first-line{color:green}</style><p>a <span style='background:linear-gradient(COLOR,blue)'>b</span>";
        Assert.That(Failure(page.Replace("COLOR", "currentcolor")).Code, Is.EqualTo("FPDF1202"));
        Assert.DoesNotThrow(() => Pdf(page.Replace("COLOR", "red")));
    }

    [TestCase("<style>body{background:linear-gradient(red,blue)}</style><p>a")]
    [TestCase("<table><tr style='background:linear-gradient(red,blue)'><td>a</table>")]
    [TestCase("<style>p::before{content:\"x\";background:linear-gradient(red,blue)}</style><p>a")]
    [TestCase("<div style='background:linear-gradient(red,blue)'><p style='background-image:inherit'>a</p></div>")]
    public void AGradientIsRefusedWhereItIsNotPainted(string html) =>
        Assert.That(Failure(html).Code, Is.EqualTo("FPDF1201"));

    [Test]
    public void GradientsStayInsideTheOutputLimits()
    {
        var stops = string.Join(",", Enumerable.Range(0, 65).Select(i => i % 2 == 0 ? "red" : "blue"));
        Assert.That(Failure($"<div style='background:linear-gradient({stops})'>a</div>").Code, Is.EqualTo("FPDF1202"));
        // Every box of another height writes its own shading.
        var boxes = string.Concat(Enumerable.Range(1, 40).Select(i =>
            $"<div style='height:{i / 10d}pt;background:linear-gradient(rgba(255,0,0,.1),rgba(0,0,255,.9),rgba(255,0,0,.2))'></div>"));
        Assert.That(Assert.Throws<FactsPdfException>(() => Pdf(boxes, Page with { MaxOutputBytes = 60_000 }))!.Code, Is.EqualTo("FPDF1401"));
    }
}
