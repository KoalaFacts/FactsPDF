using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// calc(), min(), max() and clamp() fold to the value Chrome computes, at the same stage as the plain
/// value: em against the element's font size (font-size itself against the parent's), rem against the
/// root, viewport units against the page area, and a percentage plus a length against the containing
/// block. Each case is byte-identical to the page written with the folded value. Invalid expressions
/// fail like invalid CSS; valid ones that cannot be computed before layout fail explicitly.
/// </summary>
[TestFixture]
[PlatformSensitive]
public sealed class CssMathTests
{
    private static readonly PdfOptions Page = new() { PageWidth = 300, PageHeight = 400, Margin = 20 };

    private static byte[] Pdf(string html, PdfOptions? options = null)
    {
        using var output = new MemoryStream();
        // The user-agent sheet gives body an 8px margin; these cases measure from the page area.
        PdfConverter.Convert("<style>body{margin:0}</style>" + html, output, options ?? Page);
        return output.ToArray();
    }

    private static string Box(string style) => $"<div style='background:#cde;{style}'>A</div>";

    [TestCase("width:calc(10pt + 2 * 3pt)", "width:16pt")]
    [TestCase("width:calc(2 * (10pt + 5pt))", "width:30pt")]
    [TestCase("width:calc(100pt / 4)", "width:25pt")]
    [TestCase("width:calc(1in - 12pt)", "width:60pt")]
    [TestCase("width:calc(10px + 10pt)", "width:17.5pt")]
    [TestCase("width:calc(1cm + 5mm)", "width:42.5196850394pt")]
    [TestCase("width:calc(30pt + -4pt)", "width:26pt")]
    [TestCase("width:calc(((10pt)))", "width:10pt")]
    [TestCase("width:CALC(10pt * 2)", "width:20pt")]
    [TestCase("width:calc( 10pt  +  5pt )", "width:15pt")]
    [TestCase("width:min(10pt, 20pt, 30pt)", "width:10pt")]
    [TestCase("width:max(10pt, 20pt)", "width:20pt")]
    [TestCase("width:max(10pt, 2 * 8pt, calc(1pt + 2pt))", "width:16pt")]
    [TestCase("width:clamp(5pt, 50pt, 20pt)", "width:20pt")]
    [TestCase("width:clamp(30pt, 1pt, 40pt)", "width:30pt")]
    [TestCase("width:clamp(5pt, 25pt, 40pt)", "width:25pt")]
    [TestCase("width:clamp(none, 25pt, 20pt)", "width:20pt")]
    [TestCase("width:clamp(30pt, 25pt, none)", "width:30pt")]
    [TestCase("width:min(50%, 70%)", "width:50%")]
    [TestCase("width:calc(2 * 25%)", "width:50%")]
    [TestCase("width:calc(10pt * pi)", "width:31.4159265pt")]
    [TestCase("padding:calc(1pt + 1pt) calc(3pt * 2)", "padding:2pt 6pt")]
    [TestCase("border:calc(1pt + 1pt) solid red", "border:2pt solid red")]
    [TestCase("margin:calc(2pt * 2) calc(5pt - 2pt)", "margin:4pt 3pt")]
    [TestCase("width:calc(sqrt(16) * 20px)", "width:60pt")]
    [TestCase("width:abs(-80px)", "width:60pt")]
    [TestCase("opacity:sign(-5)", "opacity:0")]
    [TestCase("opacity:sign(0)", "opacity:0")]
    [TestCase("opacity:sign(5)", "opacity:1")]
    [TestCase("width:round(to-zero, 95px, 20px)", "width:60pt")]
    [TestCase("width:round(up, 11px, 4px)", "width:9pt")]
    [TestCase("width:round(down, 19px, 8px)", "width:12pt")]
    [TestCase("width:round(nearest, 10.5pt, 1pt)", "width:11pt")]
    [TestCase("width:calc(round(-2.5) * -10pt)", "width:20pt")]
    [TestCase("width:calc(round(1, 1e-310) * 10pt)", "width:10pt")]
    [TestCase("font-size:20pt;width:mod(50pt, calc(1em - 12pt))", "font-size:20pt;width:2pt")]
    [TestCase("font-size:20pt;width:rem(50pt, calc(1em - 12pt))", "font-size:20pt;width:2pt")]
    [TestCase("font-size:20pt;width:round(down, 50pt, calc(1em - 12pt))", "font-size:20pt;width:48pt")]
    [TestCase("width:calc(round(pi, 1) * 10pt)", "width:30pt")]
    [TestCase("width:calc(round(e, 1) * 10pt)", "width:30pt")]
    [TestCase("opacity:round(1.5)", "opacity:1")]
    [TestCase("width:mod(130px, 80px)", "width:37.5pt")]
    [TestCase("width:rem(130px, 80px)", "width:37.5pt")]
    [TestCase("width:calc(mod(1e20, 3) * 10pt)", "width:10pt")]
    [TestCase("width:calc(mod(10, -4) * -10pt)", "width:20pt")]
    [TestCase("width:calc(rem(-10, 4) * -10pt)", "width:20pt")]
    [TestCase("width:calc(mod(-10, 4) * 10pt)", "width:20pt")]
    [TestCase("width:calc(rem(10, -4) * 10pt)", "width:20pt")]
    [TestCase("width:hypot(30px, 40px)", "width:37.5pt")]
    [TestCase("opacity:cos(60deg)", "opacity:0.5")]
    [TestCase("opacity:sin(30deg)", "opacity:0.5")]
    [TestCase("opacity:tan(45deg)", "opacity:1")]
    [TestCase("opacity:pow(0.5, 2)", "opacity:0.25")]
    [TestCase("width:calc(sqrt(9) * 10pt)", "width:30pt")]
    [TestCase("opacity:exp(0)", "opacity:1")]
    [TestCase("opacity:log(8, 2)", "opacity:3")]
    [TestCase("opacity:log(1)", "opacity:0")]
    [TestCase("width:80pt;height:30pt;margin:40pt;transform:rotate(acos(0.5))", "width:80pt;height:30pt;margin:40pt;transform:rotate(60deg)")]
    [TestCase("width:80pt;height:30pt;margin:40pt;TRANSFORM:rotate(acos(0.5))", "width:80pt;height:30pt;margin:40pt;transform:rotate(60deg)")]
    [TestCase("width:80pt;height:30pt;margin:40pt;transform:rotate(asin(0.5))", "width:80pt;height:30pt;margin:40pt;transform:rotate(30deg)")]
    [TestCase("width:80pt;height:30pt;margin:40pt;transform:rotate(atan(1))", "width:80pt;height:30pt;margin:40pt;transform:rotate(45deg)")]
    [TestCase("width:80pt;height:30pt;margin:40pt;transform:rotate(atan2(1, 1))", "width:80pt;height:30pt;margin:40pt;transform:rotate(45deg)")]
    [TestCase("width:80pt;height:30pt;margin:40pt;transform:rotate(calc(30deg + 15deg))", "width:80pt;height:30pt;margin:40pt;transform:rotate(45deg)")]
    [TestCase("width:80pt;height:30pt;margin:40pt;transform:scale(cos(60deg))", "width:80pt;height:30pt;margin:40pt;transform:scale(0.5)")]
    [TestCase("width:80pt;height:30pt;margin:40pt;transform:translateX(calc(50% - 10pt))", "width:80pt;height:30pt;margin:40pt;transform:translateX(30pt)")]
    [TestCase("width:80pt;height:30pt;margin:40pt;transform:translate(calc(-50% + 50pt), calc(50% - 5pt))", "width:80pt;height:30pt;margin:40pt;transform:translate(10pt, 10pt)")]
    [TestCase("font-size:20pt;width:80pt;height:30pt;margin:40pt;transform:perspective(calc(1em - 15pt))", "font-size:20pt;width:80pt;height:30pt;margin:40pt;transform:perspective(5pt)")]
    [TestCase("width:80pt;height:30pt;margin:40pt;transform:rotate(calc(atan2(sqrt(-1 * 0), -1) / 2))", "width:80pt;height:30pt;margin:40pt;transform:rotate(-90deg)")]
    [TestCase("width:80pt;height:30pt;margin:40pt;transform:rotate(calc(atan2(sign(-1 * 0), -1) / 2))", "width:80pt;height:30pt;margin:40pt;transform:rotate(-90deg)")]
    [TestCase("width:80pt;height:30pt;margin:40pt;transform:rotate(calc(atan2(mod(-4, 2), -1) / 2))", "width:80pt;height:30pt;margin:40pt;transform:rotate(90deg)")]
    [TestCase("width:80pt;height:30pt;margin:40pt;transform:rotate(calc(atan2(mod(4, -2), -1) / 2))", "width:80pt;height:30pt;margin:40pt;transform:rotate(-90deg)")]
    [TestCase("width:80pt;height:30pt;margin:40pt;transform:rotate(calc(atan2(round(nearest, -0.25, 1), -1) / 2))", "width:80pt;height:30pt;margin:40pt;transform:rotate(-90deg)")]
    [TestCase("font-style:oblique calc(30deg - 30deg)", "font-style:normal")]
    public void FoldsToTheValueChromeComputes(string written, string folded)
        => Assert.That(Pdf(Box(written)), Is.EqualTo(Pdf(Box(folded))));

    [TestCase("width:calc(100% - 40pt)", "width:220pt")]
    [TestCase("width:calc(50% + 10pt)", "width:140pt")]
    [TestCase("width:calc(10% + 2 * 5pt)", "width:36pt")]
    [TestCase("width:calc(100% - 2em)", "width:240pt")]
    [TestCase("padding-left:calc(10% + 4pt)", "padding-left:30pt")]
    [TestCase("margin-left:calc(5% - 2pt)", "margin-left:11pt")]
    [TestCase("max-width:calc(50% + 10pt)", "max-width:140pt")]
    [TestCase("min-width:calc(100% - 200pt)", "min-width:60pt")]
    public void APercentageAndALengthResolveAgainstTheContainingBlock(string written, string folded)
        => Assert.That(Pdf($"<div style='font-size:10pt'>{Box(written)}</div>"), Is.EqualTo(Pdf($"<div style='font-size:10pt'>{Box(folded)}</div>")));

    [Test]
    public void ThePercentageBaseIsTheNearestContainingBlockNotThePage()
        => Assert.That(Pdf("<div style='width:200pt'><div style='background:#cde;width:calc(50% + 10pt)'>A</div></div>"),
            Is.EqualTo(Pdf("<div style='width:200pt'><div style='background:#cde;width:110pt'>A</div></div>")));

    // Each value as Chrome computes it in a 200pt container.
    [TestCase("width:min(150pt, 100%)", "width:150pt")]
    [TestCase("width:min(100%, 920pt)", "width:200pt")]
    [TestCase("width:min(920pt, calc(100% - 32pt))", "width:168pt")]
    [TestCase("width:max(60pt, 25%)", "width:60pt")]
    [TestCase("width:max(60pt, 75%)", "width:150pt")]
    [TestCase("width:clamp(50pt, 50%, 80pt)", "width:80pt")]
    [TestCase("width:clamp(50pt, 10%, 80pt)", "width:50pt")]
    [TestCase("width:clamp(50pt, 30%, 80pt)", "width:60pt")]
    [TestCase("width:clamp(90pt, 30%, 80pt)", "width:90pt")]
    [TestCase("width:clamp(10%, 50pt, 90%)", "width:50pt")]
    [TestCase("width:max(50pt, min(30%, 80pt))", "width:60pt")]
    [TestCase("width:min(80pt, max(10%, 50pt))", "width:50pt")]
    [TestCase("width:min(80pt, max(10%, 90pt))", "width:80pt")]
    [TestCase("width:min(50%, 80pt, 70pt)", "width:70pt")]
    [TestCase("max-width:min(80pt, 100%)", "max-width:80pt")]
    [TestCase("width:20pt;min-width:max(40pt, 10%)", "width:20pt;min-width:40pt")]
    [TestCase("display:flex;gap:clamp(5pt, 10%, 15pt)", "display:flex;gap:5pt 15pt")]
    public void AComparisonOfAPercentageWithALengthIsDecidedAtLayout(string written, string resolved)
    {
        static string Html(string style) => $"<div style='width:200pt'><div style='background:#cde;{style}'><p>A</p><p>B</p></div></div>";
        Assert.That(Pdf(Html(written)), Is.EqualTo(Pdf(Html(resolved))));
    }

    // Chrome counts a percentage in a minimum as zero while it measures content, which leaves the length.
    [Test]
    public void AComparedMinimumStillWidensAnItemSizedFromItsContent()
    {
        static string Html(string width) => $"<div style='display:flex'><div><div style='min-width:{width};background:#cde'>A</div></div><div>B</div></div>";
        Assert.That(Pdf(Html("max(90pt, 50%)")), Is.EqualTo(Pdf(Html("90pt"))));
    }

    [TestCase("calc(50% + 15pt)")]
    [TestCase("min(45pt, 50%)")]
    [TestCase("max(150pt, 50%)")]
    public void AColumnWhoseWidthMixesAPercentageAndALengthIsAuto(string width)
    {
        static string Html(string style) => $"<table style='width:180pt'><tr><td{style}>A</td><td>Bee bee bee</td></tr></table>";
        Assert.That(Pdf(Html($" style='width:{width}'")), Is.EqualTo(Pdf(Html(""))));
    }

    // An escaped unit can spell the characters the bounds are written with.
    [TestCase(@"width:10\3c\3c\3cpt")]
    [TestCase(@"width:5\%+3pt\<4\%+3pt\>5\%+3pt")]
    public void AnEscapedUnitIsNotAComparison(string declaration)
        => Assert.That(Assert.Throws<FactsPdfException>(() => Pdf(Box(declaration)))!.Code, Is.EqualTo("FPDF1202"));

    [Test]
    public void EmIsTheElementsFontSizeAndRemTheRoots()
    {
        Assert.That(Pdf("<div style='font-size:10pt'>" + Box("width:calc(2em + 1pt)") + "</div>"),
            Is.EqualTo(Pdf("<div style='font-size:10pt'>" + Box("width:21pt") + "</div>")));
        // The element's own font-size counts, not the parent's.
        Assert.That(Pdf("<div style='font-size:10pt'>" + Box("font-size:20pt;width:calc(2em + 1pt)") + "</div>"),
            Is.EqualTo(Pdf("<div style='font-size:10pt'>" + Box("font-size:20pt;width:41pt") + "</div>")));
        Assert.That(Pdf("<style>html{font-size:20pt}</style>" + Box("font-size:10pt;width:calc(2rem + 1pt)")),
            Is.EqualTo(Pdf("<style>html{font-size:20pt}</style>" + Box("font-size:10pt;width:41pt"))));
    }

    [Test]
    public void FontSizeAndLineHeightResolvePercentagesAndEmAgainstTheirOwnBases()
    {
        // font-size: em and % refer to the parent's size; line-height: to the element's own.
        Assert.That(Pdf("<div style='font-size:10pt'><p style='font-size:calc(10pt + 50%)'>A</p></div>"),
            Is.EqualTo(Pdf("<div style='font-size:10pt'><p style='font-size:15pt'>A</p></div>")));
        Assert.That(Pdf("<div style='font-size:10pt'><p style='font-size:calc(1em + 4pt)'>A</p></div>"),
            Is.EqualTo(Pdf("<div style='font-size:10pt'><p style='font-size:14pt'>A</p></div>")));
        Assert.That(Pdf("<div style='font-size:10pt'><p style='font-size:max(12pt, 1em)'>A</p></div>"),
            Is.EqualTo(Pdf("<div style='font-size:10pt'><p style='font-size:12pt'>A</p></div>")));
        Assert.That(Pdf("<p style='font-size:20pt;line-height:calc(10pt + 50%)'>A<br>A</p>"),
            Is.EqualTo(Pdf("<p style='font-size:20pt;line-height:20pt'>A<br>A</p>")));
        Assert.That(Pdf("<p style='font-size:10pt;line-height:calc(1.5)'>A<br>A</p>"),
            Is.EqualTo(Pdf("<p style='font-size:10pt;line-height:1.5'>A<br>A</p>")));
    }

    [Test]
    public void AMathFontSizeMayRelyOnAVarSubstitution()
        => Assert.That(Pdf("<style>:root{--w:20pt}</style>" + Box("width:calc(var(--w) * 3)")), Is.EqualTo(Pdf(Box("width:60pt"))));

    [Test]
    public void ANegativeResultIsClampedWhereThePropertyRangeIsNonNegative()
    {
        Assert.That(Pdf("<div style='background:#cde;width:calc(10pt - 30pt)'></div>"), Is.EqualTo(Pdf("<div style='background:#cde;width:0pt'></div>")));
        Assert.That(Pdf(Box("padding:calc(10pt - 30pt)")), Is.EqualTo(Pdf(Box("padding:0pt"))));
        Assert.That(Pdf(Box("border:calc(1pt - 3pt) solid red")), Is.EqualTo(Pdf(Box("border:0pt solid red"))));
    }

    [Test]
    public void AuthorCssStillCascadesAroundMathDeclarations()
    {
        Assert.That(Pdf("<style>div{width:calc(50% - 5pt)!important}</style>" + Box("width:100pt")),
            Is.EqualTo(Pdf("<style>div{width:125pt!important}</style>" + Box("width:100pt"))));
        Assert.That(Pdf("<style>div{width:calc(10pt * 5)}</style>" + Box("width:100pt")), Is.EqualTo(Pdf(Box("width:100pt"))));
        Assert.That(Pdf("<style>div{width:calc(10pt * 5)}div{width:60pt}</style>" + "<div style='background:#cde'>A</div>"),
            Is.EqualTo(Pdf("<div style='background:#cde;width:60pt'>A</div>")));
    }

    // Viewport units are percentages of the page area: the page size less the margins.
    // The page area is 260pt by 360pt: 346 whole pixels by 480, as in Chrome.
    [TestCase("width:50vw;height:25vh", "width:129.75pt;height:90pt")]
    [TestCase("width:50vmin;height:25vmax", "width:129.75pt;height:90pt")]
    [TestCase("width:100vw", "width:259.5pt")]
    [TestCase("width:calc(100vw - 20pt)", "width:239.5pt")]
    [TestCase("width:50svw;height:50dvh", "width:129.75pt;height:180pt")]
    [TestCase("width:clamp(50pt, 10vw, 200pt)", "width:50pt")]
    [TestCase("width:min(100vw, 150pt)", "width:150pt")]
    public void ViewportUnitsAreRelativeToThePageArea(string written, string folded)
        => Assert.That(Pdf(Box(written)), Is.EqualTo(Pdf(Box(folded))));

    [Test]
    public void ThePageAreaFollowsTheAtPageSizeAndMargins()
    {
        const string page = "@page{size:400pt 300pt;margin:10pt 30pt}";
        // 340pt x 280pt of page area.
        Assert.That(Pdf($"<style>{page}</style>" + Box("width:50vw;height:25vh"), new()),
            Is.EqualTo(Pdf($"<style>{page}</style>" + Box("width:170pt;height:70pt"), new())));
        Assert.That(Pdf($"<style>{page}</style>" + Box("width:50vmin;height:25vmax"), new()),
            Is.EqualTo(Pdf($"<style>{page}</style>" + Box("width:140pt;height:85pt"), new())));
    }

    [Test]
    public void ViewportLengthsWorkInFontSizeAndTextIndent()
    {
        Assert.That(Pdf("<p style='font-size:5vw'>A</p>"), Is.EqualTo(Pdf("<p style='font-size:12.975pt'>A</p>")));
        Assert.That(Pdf("<p style='font-size:clamp(8pt, 4vw, 20pt)'>A</p>"), Is.EqualTo(Pdf("<p style='font-size:10.38pt'>A</p>")));
        // The font shorthand resolves viewport lengths for its size and line height like the longhands.
        Assert.That(Pdf("<p style='font:5vw/2vw serif'>A</p>"), Is.EqualTo(Pdf("<p style='font:12.975pt/5.19pt serif'>A</p>")));
        Assert.That(Pdf("<p style='font:5vmin serif'>A</p>"), Is.EqualTo(Pdf("<p style='font:12.975pt serif'>A</p>")));
    }

    [TestCase("width:calc(10pt+5pt)")]
    [TestCase("width:calc(10pt +5pt)")]
    [TestCase("width:calc(10pt + 2)")]
    [TestCase("width:calc(2 * 3pt * 4pt)")]
    [TestCase("width:calc(10pt / 2pt)")]
    [TestCase("width:calc()")]
    [TestCase("width:calc(10pt,5pt)")]
    [TestCase("width:min()")]
    [TestCase("width:clamp(1pt, 2pt)")]
    [TestCase("width:calc(2 * 3)")]
    [TestCase("width:calc(10pt + auto)")]
    [TestCase("width:acos(0.5)")]
    [TestCase("opacity:asin(0.5)")]
    [TestCase("width:round(10px)")]
    [TestCase("width:abs(10px, 20px)")]
    [TestCase("width:pow(10px, 2)")]
    public void InvalidExpressionsFail(string declaration)
    {
        var html = "<!doctype html><html><head><style>div{background:#cde}</style></head><body><div style='" + declaration + "'>A</div></body></html>";
        Assert.That(Assert.Throws<FactsPdfException>(() => Pdf(html))!.Code, Is.EqualTo("FPDF1202"));
        // Non-strict mode drops a declaration that is invalid CSS, as a browser does.
        var dropped = FactsPDF.Pdf.Write().WithPage(p => p.Size(300, 400).Margin(20)).WithStrict(false).ToBytes(html);
        Assert.That(dropped, Is.EqualTo(FactsPDF.Pdf.Write().WithPage(p => p.Size(300, 400).Margin(20)).ToBytes(html.Replace(declaration, ""))));
    }

    [TestCase("width:calc(10pt / 0)")]
    [TestCase("width:calc(10pt / (1 - 1))")]
    [TestCase("height:min(10%, 30pt)")]
    [TestCase("padding:max(10%, 30pt)")]
    [TestCase("width:min(30pt, 10%, 20%)")]
    [TestCase("width:calc(min(10%, 30pt) + 1pt)")]
    [TestCase("width:calc(10ex)")]
    [TestCase("width:calc(10ch + 1pt)")]
    [TestCase("width:calc(sqrt(-1) * 10px)")]
    [TestCase("opacity:sign(1e308 * 1e308 - 1e308 * 1e308)")]
    [TestCase("width:calc(1e308 * 1e308 * 1pt)")]
    [TestCase("width:max(calc((1e308 * 1e308 - 1e308 * 1e308) * 1pt), 10pt)")]
    [TestCase("opacity:hypot(0, 1e308 * 1e308 - 1e308 * 1e308)")]
    [TestCase("opacity:pow(1e308 * 1e308, 0)")]
    [TestCase("transform:rotate(atan(1e308 * 1e308))")]
    [TestCase("opacity:log(0)")]
    [TestCase("opacity:tan(90deg)")]
    [TestCase("transform:rotate(asin(2))")]
    [TestCase("width:round(10px, 0px)")]
    [TestCase("width:mod(10px, 0px)")]
    [TestCase("width:rem(10px, 0px)")]
    [TestCase("width:abs(calc(50% - 10px))")]
    [TestCase("font-size-adjust:calc(1 + 2)")]
    [TestCase("zoom:max(2, 3)")]
    public void ValidExpressionsThatCannotBeComputedFailExplicitlyInBothModes(string declaration)
    {
        var html = "<!doctype html><html><head><style>div{background:#cde}</style></head><body><div style='" + declaration + "'>A</div></body></html>";
        Assert.That(Assert.Throws<FactsPdfException>(() => Pdf(html))!.Code, Is.EqualTo("FPDF1202"));
        Assert.That(Assert.Throws<FactsPdfException>(() => FactsPDF.Pdf.Write().WithStrict(false).ToBytes(html))!.Code, Is.EqualTo("FPDF1202"));
    }

    [Test]
    public void MathInsideTheFontShorthandFailsExplicitly()
        => Assert.That(Assert.Throws<FactsPdfException>(() => Pdf("<p style='font:calc(10pt + 2pt) serif'>A</p>"))!.Code, Is.EqualTo("FPDF1202"));

    [Test]
    public void AngleMathResolvesInsideFontStyleOblique()
    {
        var font = PdfFont.FromBytes(FontFixture.Create());
        var options = new PdfOptions { PageWidth = 300, PageHeight = 400, Margin = 20, Fonts = [font], ItalicFonts = [font] };
        Assert.That(Pdf(Box("font-style:oblique calc(30deg + 15deg)"), options),
            Is.EqualTo(Pdf(Box("font-style:oblique 45deg"), options)));
        Assert.That(Assert.Throws<FactsPdfException>(() => Pdf(Box("font-style:oblique calc(10deg - 20deg)"), options))!.Code,
            Is.EqualTo("FPDF1202"));
    }

    [Test]
    public void MathFunctionsWorkOnCounterGridAndTabSize()
    {
        Assert.That(Pdf("<style>.c::before{content:counter(item)}</style><div class='c' style='counter-reset:item calc(1 + 2)'>A</div>"),
            Is.EqualTo(Pdf("<style>.c::before{content:counter(item)}</style><div class='c' style='counter-reset:item 3'>A</div>")));
        Assert.That(Pdf("<div style='display:grid;grid-template-columns:40pt 40pt'><div style='grid-column:calc(1 + 1)'>A</div><div>B</div></div>"),
            Is.EqualTo(Pdf("<div style='display:grid;grid-template-columns:40pt 40pt'><div style='grid-column:2'>A</div><div>B</div></div>")));
        Assert.That(Pdf("<div style='white-space:pre;tab-size:calc(1 + 2)'>a\tb</div>"),
            Is.EqualTo(Pdf("<div style='white-space:pre;tab-size:3'>a\tb</div>")));
        Assert.That(Pdf("<div style='white-space:pre;tab-size:calc(-1)'>a\tb</div>"),
            Is.EqualTo(Pdf("<div style='white-space:pre;tab-size:0'>a\tb</div>")));
    }
}
