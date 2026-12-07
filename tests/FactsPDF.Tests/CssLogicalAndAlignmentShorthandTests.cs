using System.Text;
using NUnit.Framework;

namespace FactsPDF.Tests;

[TestFixture]
public sealed class CssLogicalAndAlignmentShorthandTests
{
    private static readonly PdfOptions Page = new() { PageWidth = 300, PageHeight = 400, Margin = 20 };

    private static byte[] Pdf(string html)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(html, output, Page);
        return output.ToArray();
    }

    private static FactsPdfException? Catch(string html)
    {
        try { _ = Pdf(html); return null; }
        catch (FactsPdfException error) { return error; }
    }

    [TestCase("inline-size:120pt;block-size:48pt", "width:120pt;height:48pt")]
    [TestCase("min-inline-size:80pt;max-inline-size:110pt;inline-size:60pt", "min-width:80pt;max-width:110pt;width:60pt")]
    [TestCase("min-block-size:36pt;max-block-size:72pt;block-size:24pt", "min-height:36pt;max-height:72pt;height:24pt")]
    [TestCase("inline-size:calc(50% + 12pt);block-size:calc(20pt * 2)", "width:calc(50% + 12pt);height:calc(20pt * 2)")]
    [TestCase("inline-size:min-content;min-block-size:auto;max-block-size:none", "width:min-content;min-height:auto;max-height:none")]
    [TestCase("inline-size:max-content", "width:max-content")]
    [TestCase("inline-size:fit-content", "width:fit-content")]
    [TestCase("inline-size:calc(-10pt)", "width:calc(-10pt)")]
    [TestCase("INLINE-SIZE:96PT;BLOCK-SIZE:32PT", "width:96pt;height:32pt")]
    public void LogicalSizingRendersLikePhysicalCounterparts(string logical, string physical)
    {
        const string varStyle = ":root{--w:108pt}";
        Assert.That(
            Pdf($"<style>{varStyle}</style><div style='{logical};padding:6pt;border:1pt solid #234;background:#eef'><p>Logical sizing sample text wraps</p></div>"),
            Is.EqualTo(Pdf($"<style>{varStyle}</style><div style='{physical};padding:6pt;border:1pt solid #234;background:#eef'><p>Logical sizing sample text wraps</p></div>")));
    }

    [Test]
    public void LogicalSizingWorksWithVarAndCascadeAndAllInitial()
    {
        Assert.That(
            Pdf("<style>:root{--w:100pt;--h:40pt}</style><div style='inline-size:var(--w);block-size:var(--h);background:#dde'><p>Var</p></div>"),
            Is.EqualTo(Pdf("<style>:root{--w:100pt;--h:40pt}</style><div style='width:100pt;height:40pt;background:#dde'><p>Var</p></div>")));

        Assert.That(
            Pdf("<div style='inline-size:80pt;width:140pt;background:#dde'><p>Cascade</p></div>"),
            Is.EqualTo(Pdf("<div style='width:140pt;background:#dde'><p>Cascade</p></div>")));

        Assert.That(
            Pdf("<div style='width:140pt !important;inline-size:80pt;background:#dde'><p>Important</p></div>"),
            Is.EqualTo(Pdf("<div style='width:140pt;background:#dde'><p>Important</p></div>")));

        Assert.That(
            Pdf("<style>.a{inline-size:120pt;block-size:60pt;all:revert}</style><div class='a' style='background:#dde'><p>Reset</p></div>"),
            Is.EqualTo(Pdf("<div style='background:#dde'><p>Reset</p></div>")));
    }

    [TestCase("inline-size:none")]
    [TestCase("block-size:none")]
    [TestCase("max-inline-size:auto")]
    [TestCase("max-block-size:auto")]
    [TestCase("min-inline-size:none")]
    [TestCase("min-block-size:none")]
    public void LogicalSizingRejectsInvalidValues(string declaration)
    {
        var error = Catch($"<div style='{declaration}'><p>Invalid</p></div>");
        Assert.That(error?.Code, Is.EqualTo("FPDF1202"));
    }

    [TestCase(
        "border-start-start-radius:10pt;border-start-end-radius:4pt;border-end-end-radius:8pt;border-end-start-radius:2pt",
        "border-top-left-radius:10pt;border-top-right-radius:4pt;border-bottom-right-radius:8pt;border-bottom-left-radius:2pt")]
    [TestCase(
        "border-radius:12pt;border-start-end-radius:0",
        "border-radius:12pt;border-top-right-radius:0")]
    [TestCase(
        "border-top-left-radius:12pt;border-start-start-radius:4pt",
        "border-top-left-radius:4pt")]
    public void LogicalCornerRadiiRenderLikePhysicalCorners(string logical, string physical)
    {
        const string body = "width:120pt;height:40pt;padding:6pt;border:2pt solid #234;background:#eef";
        Assert.That(
            Pdf($"<div style='{body};{logical}'><p>Radius</p></div>"),
            Is.EqualTo(Pdf($"<div style='{body};{physical}'><p>Radius</p></div>")));
    }

    [Test]
    public void LogicalCornerRadiusRejectsEllipticalPair()
    {
        var error = Catch("<div style='width:100pt;border:1pt solid #000;border-start-start-radius:6pt 10pt'><p>A</p></div>");
        Assert.That(error?.Code, Is.EqualTo("FPDF1202"));
    }

    [TestCase("overflow-inline:hidden;overflow-block:clip", "overflow-x:hidden;overflow-y:clip")]
    [TestCase("overflow:hidden;overflow-inline:visible", "overflow:hidden;overflow-x:visible")]
    [TestCase("overflow-block:hidden", "overflow-y:hidden")]
    public void LogicalOverflowRendersLikePhysicalAxes(string logical, string physical)
    {
        const string box = "width:90pt;height:24pt;background:#eef";
        Assert.That(
            Pdf($"<div style='{box};{logical}'><p>Overflow sample line one line two line three</p></div>"),
            Is.EqualTo(Pdf($"<div style='{box};{physical}'><p>Overflow sample line one line two line three</p></div>")));
    }

    [Test]
    public void LogicalOverflowScrollFailsIdenticallyToPhysicalScroll()
    {
        const string box = "width:90pt;height:24pt;background:#eef";
        var logical = Catch($"<div style='{box};overflow-block:scroll'><p>Overflow sample line one line two line three</p></div>");
        var physical = Catch($"<div style='{box};overflow-y:scroll'><p>Overflow sample line one line two line three</p></div>");
        Assert.That(logical?.Code, Is.EqualTo("FPDF1201"));
        Assert.That(logical?.Message, Is.EqualTo(physical?.Message));
    }

    [TestCase("overflow-inline:bogus")]
    [TestCase("overflow-block:bogus")]
    public void LogicalOverflowRejectsInvalidKeyword(string declaration)
    {
        Assert.That(Catch($"<div style='{declaration}'><p>A</p></div>")?.Code, Is.EqualTo("FPDF1202"));
    }

    [TestCase(
        "-webkit-border-top-left-radius:8pt;-webkit-border-top-right-radius:6pt;-webkit-border-bottom-right-radius:4pt;-webkit-border-bottom-left-radius:2pt",
        "border-top-left-radius:8pt;border-top-right-radius:6pt;border-bottom-right-radius:4pt;border-bottom-left-radius:2pt")]
    [TestCase("-webkit-background-clip:padding-box;padding:6pt;border:2pt solid #234", "background-clip:padding-box;padding:6pt;border:2pt solid #234")]
    [TestCase("-webkit-background-origin:padding-box", "background-origin:padding-box")]
    [TestCase("-webkit-background-size:cover", "background-size:cover")]
    [TestCase("-webkit-transform-style:flat", "transform-style:flat")]
    [TestCase("-webkit-perspective:none", "perspective:none")]
    public void WebkitPaintAndEffectAliasesRenderLikeStandardProperties(string prefixed, string standard)
    {
        Assert.That(
            Pdf($"<div style='width:120pt;background:#dde;{prefixed}'><p>Box</p></div>"),
            Is.EqualTo(Pdf($"<div style='width:120pt;background:#dde;{standard}'><p>Box</p></div>")));
    }

    [TestCase("-webkit-background-clip:text")]
    [TestCase("-webkit-transform-style:preserve-3d")]
    [TestCase("-webkit-perspective:100px")]
    public void WebkitAliasesRejectUnsupportedValuesLikeStandardProperties(string declaration)
    {
        Assert.That(Catch($"<div style='{declaration}'><p>A</p></div>")?.Code, Is.EqualTo("FPDF1202"));
    }

    [TestCase(
        "display:flex;flex-wrap:wrap;height:90pt;-webkit-align-content:center;-webkit-justify-content:space-between;-webkit-align-items:flex-end",
        "display:flex;flex-wrap:wrap;height:90pt;align-content:center;justify-content:space-between;align-items:flex-end",
        "-webkit-align-self:center;-webkit-order:-1;-webkit-flex:1 0 40pt",
        "align-self:center;order:-1;flex:1 0 40pt")]
    [TestCase(
        "display:flex;-webkit-flex-flow:column wrap;align-items:flex-start;height:90pt",
        "display:flex;flex-flow:column wrap;align-items:flex-start;height:90pt",
        "-webkit-flex-grow:1;-webkit-flex-shrink:0;-webkit-flex-basis:24pt",
        "flex-grow:1;flex-shrink:0;flex-basis:24pt")]
    [TestCase(
        "display:flex;-webkit-flex-direction:row-reverse;-webkit-flex-wrap:nowrap",
        "display:flex;flex-direction:row-reverse;flex-wrap:nowrap",
        "-webkit-flex-grow:2;flex-grow:1",
        "flex-grow:1")]
    public void WebkitFlexAliasesRenderLikeStandardProperties(
        string containerPrefixed, string containerStandard, string itemPrefixed, string itemStandard)
    {
        string Html(string c, string i) =>
            $"<div style='{c};width:180pt;background:#eef'><div style='{i};width:50pt'><p>One</p></div><div><p>Two</p></div></div>";

        Assert.That(Pdf(Html(containerPrefixed, itemPrefixed)), Is.EqualTo(Pdf(Html(containerStandard, itemStandard))));
    }

    [TestCase("place-content:center", "align-content:center;justify-content:center")]
    [TestCase("place-content:space-between", "align-content:space-between;justify-content:space-between")]
    [TestCase("place-content:flex-start space-between", "align-content:flex-start;justify-content:space-between")]
    [TestCase("place-content:safe center unsafe end", "align-content:safe center;justify-content:unsafe end")]
    [TestCase("place-content:center left", "align-content:center;justify-content:left")]
    [TestCase("place-content:var(--c)", "align-content:center;justify-content:center")]
    [TestCase("place-items:center", "align-items:center;justify-items:center")]
    [TestCase("place-items:first baseline center", "align-items:first baseline;justify-items:center")]
    [TestCase("place-items:start end", "align-items:start;justify-items:end")]
    [TestCase("justify-content:center;place-content:start", "align-content:start;justify-content:start")]
    [TestCase("place-content:start;justify-content:center", "align-content:start;justify-content:center")]
    public void PlaceContainerShorthandsRenderLikeLonghandsInGridAndFlex(string shorthand, string expanded)
    {
        string Html(string style) =>
            $"<style>:root{{--c:center}}</style>" +
            $"<div style='display:grid;grid-template-columns:70pt 70pt;grid-template-rows:40pt;height:80pt;{style};background:#eef'>" +
            "<div><p>A</p></div><div><p>B</p></div></div>";

        Assert.That(Pdf(Html(shorthand)), Is.EqualTo(Pdf(Html(expanded))));
    }

    [TestCase("place-self:center", "align-self:center;justify-self:center")]
    [TestCase("place-self:start end", "align-self:start;justify-self:end")]
    [TestCase("place-self:auto center", "align-self:auto;justify-self:center")]
    [TestCase("place-self:first baseline right", "align-self:first baseline;justify-self:right")]
    [TestCase("place-self:safe center start", "align-self:safe center;justify-self:start")]
    [TestCase("place-self:initial", "align-self:initial;justify-self:initial")]
    public void PlaceSelfRendersLikeAlignAndJustifySelf(string shorthand, string expanded)
    {
        string Html(string style) =>
            "<div style='display:grid;grid-template-columns:100pt;grid-template-rows:60pt;background:#eef'>" +
            $"<div style='{style}'><p>Item</p></div></div>";

        Assert.That(Pdf(Html(shorthand)), Is.EqualTo(Pdf(Html(expanded))));
    }

    [Test]
    public void PlaceContentInheritAppliesInFlexContainer()
    {
        const string parent = "align-content:space-between;justify-content:center";
        string Html(string child) =>
            $"<div style='{parent}'><div style='display:flex;flex-wrap:wrap;height:90pt;width:120pt;{child}'>" +
            "<div style='width:80pt'><p>1</p></div><div style='width:80pt'><p>2</p></div></div></div>";

        Assert.That(Pdf(Html("place-content:inherit")), Is.EqualTo(Pdf(Html("align-content:inherit;justify-content:inherit"))));
    }

    [TestCase("place-content:left")]
    [TestCase("place-content:baseline")]
    [TestCase("place-content:inherit center")]
    [TestCase("place-content:center center center")]
    [TestCase("place-content:10pt")]
    [TestCase("place-content:safe")]
    [TestCase("place-content:safe first baseline")]
    [TestCase("place-items:first baseline")]
    [TestCase("place-self:invalid")]
    public void PlaceShorthandsRejectInvalidValues(string declaration)
    {
        Assert.That(Catch($"<div style='display:grid;{declaration}'><p>A</p></div>")?.Code, Is.EqualTo("FPDF1202"));
    }

    [Test]
    public void SupportsMatchesNewLogicalWebkitAndPlaceProperties()
    {
        const string html =
            "<style>" +
            "@supports (inline-size:10pt) and (block-size:10pt) and (border-start-start-radius:4pt) and (overflow-inline:hidden) and (-webkit-flex:1) and (place-content:center) { p { color: #006400; } }" +
            "</style><p>Supported</p>";

        Assert.That(Pdf(html), Is.EqualTo(Pdf("<p style='color:#006400'>Supported</p>")));
    }

    [Test]
    public void NewSourceFileHasNoBom()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", ".."));
        var path = Path.Combine(repoRoot, "tests", "FactsPDF.Tests", "CssLogicalAndAlignmentShorthandTests.cs");
        if (!File.Exists(path)) return;
        var bytes = File.ReadAllBytes(path);
        var bom = Encoding.UTF8.GetPreamble();
        Assert.That(bytes.AsSpan(0, Math.Min(bytes.Length, bom.Length)).SequenceEqual(bom), Is.False);
    }
}
