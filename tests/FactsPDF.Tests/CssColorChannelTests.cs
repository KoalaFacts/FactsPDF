using System.Text;
using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// The full CSS Color 4 channel grammar of rgb(), hsl() and hwb() as Chrome reads it: fractional
/// channels, numbers and percentages mixed in the space form, none for a missing channel or alpha,
/// out-of-range channels clamped, any finite hue, and calc()/min()/max()/clamp() inside a channel.
/// Each colour paints exactly as the hex byte triple Chrome stores for it (half up to a byte).
/// </summary>
[TestFixture]
public sealed class CssColorChannelTests
{
    private static readonly PdfOptions Options = new() { PageWidth = 300, PageHeight = 500, Margin = 20 };

    private static string Render(string html)
    {
        using var stream = new MemoryStream();
        PdfConverter.Convert(html, stream, Options);
        return Encoding.ASCII.GetString(stream.ToArray());
    }

    private static string Page(string c) => $"<style>h1{{color:{c};font-weight:normal}}</style><h1>Total</h1>" +
        $"<div style='background:{c};border:2pt dashed {c};text-decoration:underline {c}'>A</div>" +
        $"<p style='color:{c}'>B</p>";

    [TestCase("rgb(127.5 0 0)", "#800000")]
    [TestCase("rgb(10.4, 20.6, 30)", "#0a151e")]
    [TestCase("rgb(300 -5 0)", "#ff0000")]
    [TestCase("rgb(256,1,2)", "#ff0102")]
    [TestCase("rgb(-1,1,2)", "#000102")]
    [TestCase("rgb(1e3 0 0)", "#ff0000")]
    [TestCase("rgb(150% 50% -10%)", "#ff8000")]
    [TestCase("rgb(100.01%,2%,3%)", "#ff0508")]
    [TestCase("rgb(255 50% 0)", "#ff8000")]
    [TestCase("rgb(none 128 255)", "#0080ff")]
    [TestCase("rgba(NONE 0 0 / 1)", "#000000")]
    [TestCase("rgb(calc(255 / 2) 0 0)", "#800000")]
    [TestCase("rgb(calc(20% * 2) 0 0)", "#660000")]
    [TestCase("rgb(min(300, 35) clamp(0, 68, 255) max(107, 1))", "#23446b")]
    [TestCase("rgb(35 68 107 / calc(1 / 2))", "#23446b80")]
    public void RgbChannelsPaintAsTheClampedRoundedBytes(string rgb, string hex)
        => Assert.That(Render(Page(rgb)), Is.EqualTo(Render(Page(hex))));

    [TestCase("hsl(120 100 25)", "#008000")]
    [TestCase("hsl(none 100% 50%)", "#ff0000")]
    [TestCase("hsl(120 none 50%)", "#808080")]
    [TestCase("hsl(12,50%,101%)", "#ffffff")]
    [TestCase("hsl(12,-1%,50%)", "#808080")]
    [TestCase("hsl(15 150% 50%)", "#ff2000")] // Chrome clamps the channels, not a saturation above 100%
    [TestCase("hsl(3601,50%,50%)", "hsl(1,50%,50%)")]
    [TestCase("hsl(-3601,50%,50%)", "hsl(359,50%,50%)")]
    [TestCase("hsl(4001grad 60% 40%)", "#a32b29")]
    [TestCase("hsl(1e30turn 60% 40%)", "hsl(1e30turn 60% 40%)")]
    [TestCase("hsl(calc(60 * 2) 100% 25%)", "#008000")]
    [TestCase("hsl(120 calc(50% + 50%) 25%)", "#008000")]
    [TestCase("hsl(calc(30deg) 50% 50%)", "hsl(30deg 50% 50%)")]
    [TestCase("hsl(acos(0.5) 50% 50%)", "hsl(60deg 50% 50%)")]
    public void HslChannelsPaintAsTheClampedRoundedBytes(string hsl, string expected)
        => Assert.That(Render(Page(hsl)), Is.EqualTo(Render(Page(expected))));

    [TestCase("hwb(0 0% 0%)", "#ff0000")]
    [TestCase("hwb(120 0% 50%)", "#008000")]
    [TestCase("hwb(240 20% 30%)", "#3333b3")]
    [TestCase("hwb(0 60% 60%)", "#808080")]
    [TestCase("hwb(90deg 10 20 / 0.5)", "#73cc1a80")]
    [TestCase("hwb(none none none)", "#ff0000")]
    [TestCase("HWB(0.5turn 0% 0%)", "#00ffff")]
    public void HwbPaintsAsTheEquivalentRgbBytes(string hwb, string hex)
        => Assert.That(Render(Page(hwb)), Is.EqualTo(Render(Page(hex))));

    // none as alpha is a missing alpha, which paints as zero: nothing is drawn.
    [TestCase("rgb(35 68 107 / none)")]
    [TestCase("hsl(120deg 100% 25% / none)")]
    [TestCase("hwb(0 0% 0% / none)")]
    public void NoneAlphaPaintsLikeTransparent(string colour)
        => Assert.That(Render(Page(colour)), Is.EqualTo(Render(Page("transparent"))));

    // Invalid in Chrome too (the legacy comma form has no none and no mixed channel types; hwb() has
    // no comma form), or not implemented (relative colour syntax): an explicit FPDF1202.
    [TestCase("color:rgb(1%,2,3%)")]
    [TestCase("color:rgb(none,2,3)")]
    [TestCase("color:rgba(1,2,3,none)")]
    [TestCase("color:hsl(12,50,50%)")]
    [TestCase("color:hwb(0, 0%, 0%)")]
    [TestCase("color:hwb(0 0% 0% 1)")]
    [TestCase("color:hwb(50% 0% 0%)")]
    [TestCase("color:rgb(from red r g b)")]
    [TestCase("color:hsl(from red h s l)")]
    public void InvalidOrUnimplementedFormsFailExplicitly(string css)
    {
        using var stream = new MemoryStream();
        var error = Assert.Throws<FactsPdfException>(
            () => PdfConverter.Convert($"<div style='{css}'>A</div>", stream, Options));
        Assert.That(error!.Code, Is.EqualTo("FPDF1202"), css);
        Assert.That(stream.Length, Is.Zero);
    }

    [Test]
    public void PrintUsesTheLightBranchAndMixesInSrgb()
    {
        Assert.That(Render("<div style='color:light-dark(#c02040, #2040c0)'>A</div>"), Is.EqualTo(Render("<div style='color:#c02040'>A</div>")));
        Assert.That(Render("<div style='color:color-mix(in srgb, #c02040 50%, #2040c0)'>A</div>"), Is.EqualTo(Render("<div style='color:#703080'>A</div>")));
    }

    [Test]
    public void ExtendedChannelsReachSvgPaintAndUiColours()
    {
        static string Svg(string fill) => $"<svg width='4' height='4'><path d='M0 0h1v1z' fill='{fill}'/></svg>";
        Assert.That(Render(Svg("rgb(255 50% 0)")), Is.EqualTo(Render(Svg("#ff8000"))));
        Assert.That(Render(Svg("hwb(120 0% 50%)")), Is.EqualTo(Render(Svg("#008000"))));
        // caret-color is validated and dropped; every colour form the color property accepts passes.
        Assert.That(Render("<p style='caret-color:hwb(120 0% 50%)'>A</p>"), Is.EqualTo(Render("<p>A</p>")));
        Assert.That(Render("<p style='caret-color:rgb(none 1.5 50%)'>A</p>"), Is.EqualTo(Render("<p>A</p>")));
    }
}
