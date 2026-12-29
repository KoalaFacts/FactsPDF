using System.Text;
using NUnit.Framework;

namespace FactsPDF.Tests;

// An SVG file supplied as an img resource or a data URL draws as page vectors. Sizes and cascade results
// were read from Chrome 158's printed output of the same files.
[PlatformSensitive]
public sealed class SvgImageTests
{
    private const string Root = "<svg xmlns='http://www.w3.org/2000/svg'";
    private const string Shape = "<rect width='60' height='30' fill='#f00'/></svg>";

    private static PdfImage Image(string svg) => PdfImage.FromBytes(Encoding.UTF8.GetBytes(svg));

    private static PdfOptions With(string svg) => new() { Images = new Dictionary<string, PdfImage> { ["logo"] = Image(svg) } };

    private static string Pdf(string svg, string html = "<img src=logo>")
        => Encoding.Latin1.GetString(TableLayoutTests.Pdf("<style>body{margin:0}</style>" + html, With(svg)));

    private static (double Width, double Height) Size(string attributes, string html = "<img src=logo>")
    {
        var placed = TableLayoutTests.Layout("<style>body{margin:0}</style><div style='width:300pt'>" + html + "</div>",
            With($"{Root} {attributes}>{Shape}")).Single().Images.Single();
        return (Math.Round(placed.Width, 3), Math.Round(placed.Height, 3));
    }

    private static string? Fails(Action action) => Assert.Throws<FactsPdfException>(action)!.Code;

    [TestCase("width='60' height='30' viewBox='0 0 60 30'", 45, 22.5)]
    [TestCase("width='60' height='30'", 45, 22.5)]
    [TestCase("width='2in' height='1in' viewBox='0 0 60 30'", 144, 72)]
    [TestCase("width='90' viewBox='0 0 60 30'", 67.5, 33.75)]
    [TestCase("height='60' viewBox='0 0 60 30'", 90, 45)]
    [TestCase("viewBox='0 0 60 30'", 300, 150)] // only a ratio: the width of the containing block
    [TestCase("width='100%' height='100%' viewBox='0 0 60 30'", 300, 150)]
    [TestCase("", 225, 112.5)] // no size at all: 300 by 150 px
    [TestCase("width='60'", 45, 112.5)]
    public void NaturalSizeComesFromTheFile(string attributes, double width, double height)
        => Assert.That(Size(attributes), Is.EqualTo((width, height)));

    [Test]
    public void CssSizesTheImageInItsRatio()
    {
        Assert.That(Size("width='60' height='30'", "<img src=logo style='width:100pt'>"), Is.EqualTo((100d, 50d)));
        Assert.That(Size("viewBox='0 0 60 30'", "<img src=logo style='height:40pt'>"), Is.EqualTo((80d, 40d)));
    }

    [Test]
    public void AnImageWithoutAViewBoxStretchesAndOneWithAViewBoxKeepsItsRatio()
    {
        const string Html = "<img src=logo style='width:90pt;height:90pt'>";
        Assert.That(Pdf($"{Root} width='60' height='30'>{Shape}", Html), Does.Contain("1.5 0 0 -3 "));
        Assert.That(Pdf($"{Root} width='60' height='30' viewBox='0 0 60 30'>{Shape}", Html), Does.Contain("1.5 0 0 -1.5 "));
    }

    [Test]
    public void ObjectFitCoverScalesTheDrawingInsideTheClippedBox()
        => Assert.That(Pdf($"{Root} width='60' height='30' viewBox='0 0 60 30'>{Shape}",
            "<img src=logo style='width:60pt;height:60pt;object-fit:cover'>"), Does.Contain(" 60 60 re W n 2 0 0 -2 "));

    [Test]
    public void DrawsVectorsAndNoImageObject()
    {
        var pdf = Pdf($"\uFEFF<?xml version='1.0'?>\n<!-- made by a tool --><!DOCTYPE svg PUBLIC '-//W3C//DTD SVG 1.1//EN' 'http://www.w3.org/x.dtd'>{Root} width='60' height='30'>{Shape}");
        Assert.That(pdf, Does.Contain("1 0 0 rg").And.Not.Contain("/Subtype /Image"));
    }

    // The winner of each cascade paints #00f.
    [TestCase("<style>.a{fill:#00f}</style><rect class='a' fill='#f00'")]
    [TestCase("<style>.a{fill:#00f} rect{fill:#f00}</style><rect class='a'")]
    [TestCase("<style>#i{fill:#00f} .a.b{fill:#f00}</style><rect id='i' class='a b'")]
    [TestCase("<style>.a{fill:#f00} .a{fill:#00f}</style><rect class='a'")]
    [TestCase("<style>.a{fill:#00f!important}</style><rect class='a' style='fill:#f00'")]
    [TestCase("<style><![CDATA[ .z, * {fill:#00f} ]]></style><rect")]
    [TestCase("<style>.a{fill:#f00}</style><rect class='a' style='fill:#00f;font-size:12px;marker:none'")]
    [TestCase("<g style='fill:#00f'><rect/></g><rect fill='#00f' style='enable-background:new'")]
    public void TheFilesOwnCssDecidesThePaint(string content)
        => Assert.That(Pdf($"{Root} width='60' height='30'>{content} width='60' height='30'/></svg>"),
            Does.Contain("0 0 1 rg").And.Not.Contain("1 0 0 rg"));

    [Test]
    public void PageCssDoesNotReachTheImage()
    {
        var svg = $"{Root} width='60' height='30'><rect class='a' width='60' height='30' fill='currentColor'/></svg>";
        Assert.That(Pdf(svg, "<style>img{color:#f00}.a{opacity:.5}</style><img src=logo>"), Does.Not.Contain("1 0 0 rg").And.Not.Contain("/ca "));
    }

    [Test]
    public void EditorDataIsLeftOut()
        => Assert.That(Pdf($"{Root} xmlns:e='urn:editor' width='60' height='30' e:version='1'><metadata><e:x/></metadata><e:view a='1'/><title>t</title>{Shape}"),
            Does.Contain("1 0 0 rg"));

    [TestCase("<style>g rect{fill:red}</style>", "FPDF1602")]
    [TestCase("<style>rect:first-child{fill:red}</style>", "FPDF1602")]
    [TestCase("<style>@media print{rect{fill:red}}</style>", "FPDF1602")]
    [TestCase("<rect style='filter:blur(2px)'/>", "FPDF1602")]
    [TestCase("<rect style='--a:red;fill:var(--a)'/>", "FPDF1602")]
    [TestCase("<text>x</text>", "FPDF1102")]
    [TestCase("<image href='a.png'/>", "FPDF1102")]
    [TestCase("<g>", "FPDF1601")]
    [TestCase("&undeclared;", "FPDF1601")]
    public void WhatCannotBeDrawnFails(string content, string code)
        => Assert.That(Fails(() => Pdf($"{Root} width='60' height='30'>{content}</svg>")), Is.EqualTo(code));

    [Test]
    public void AnErrorNamesTheResourceAndTheImg()
    {
        var error = Assert.Throws<FactsPdfException>(() => Pdf($"{Root} width='6' height='3'><text>x</text></svg>", "<p>a</p><img src=logo>"))!;
        Assert.That(error.Message, Does.Contain("'logo'"));
        Assert.That(error.SourceOffset, Is.EqualTo("<style>body{margin:0}</style><p>a</p>".Length));
    }

    [TestCase("<svg width='6' height='3'/>")] // no namespace: a browser draws nothing
    [TestCase("<html xmlns='http://www.w3.org/1999/xhtml'/>")]
    public void OtherXmlIsNotAnImage(string xml) => Assert.That(Fails(() => Image(xml)), Is.EqualTo("FPDF1601"));

    [Test]
    public void EntitiesAreNeverExpanded()
        => Assert.That(Fails(() => Image($"<!DOCTYPE svg [<!ENTITY a 'red'>]>{Root} width='6' height='3'><rect fill='&a;'/></svg>")), Is.EqualTo("FPDF1601"));

    [Test]
    public void MatchingManyClassesIsBounded()
    {
        // 2,000 rules that every one of 1,000 elements must be tried against.
        var css = string.Concat(Enumerable.Repeat(".a.b{fill:red}", 2_000));
        var shapes = string.Concat(Enumerable.Repeat("<rect class='a'/>", 1_000));
        Assert.That(Fails(() => Image($"{Root} width='6' height='3'><style>{css}</style>{shapes}</svg>")), Is.EqualTo("FPDF1603"));
    }

    [Test]
    public void ALongValueOnManyElementsIsBounded()
    {
        // One 100,000-character value that 1,000 elements would each parse.
        var css = $".a{{clip-path:url(#{new string('x', 100_000)})}}";
        var shapes = string.Concat(Enumerable.Repeat("<rect class='a'/>", 1_000));
        Assert.That(Fails(() => Image($"{Root} width='6' height='3'><style>{css}</style>{shapes}</svg>")), Is.EqualTo("FPDF1603"));
    }

    [Test]
    public void ARatioOnlyImageNeedsASizeInACell()
    {
        var svg = $"{Root} viewBox='0 0 60 30'>{Shape}";
        Assert.That(Fails(() => Pdf(svg, "<table><tr><td><img src=logo></table>")), Is.EqualTo("FPDF1103"));
        Assert.That(Pdf(svg, "<table><tr><td><img src=logo width=60></table>"), Does.Contain("1 0 0 rg"));
    }

    [TestCase("data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' width='6' height='3'%3E%3Crect width='6' height='3' fill='%23f00'/%3E%3C/svg%3E")]
    [TestCase("data:image/svg+xml;utf8,<svg xmlns='http://www.w3.org/2000/svg' width='6' height='3'><rect width='6' height='3' fill='red'/></svg>")]
    [TestCase("data:image/svg+xml;base64,PHN2ZyB4bWxucz0naHR0cDovL3d3dy53My5vcmcvMjAwMC9zdmcnIHdpZHRoPSc2JyBoZWlnaHQ9JzMnPjxyZWN0IHdpZHRoPSc2JyBoZWlnaHQ9JzMnIGZpbGw9J3JlZCcvPjwvc3ZnPg==")]
    public void DataUrlsDraw(string url)
        => Assert.That(Encoding.Latin1.GetString(TableLayoutTests.Pdf($"<img src=\"{url}\">")), Does.Contain("1 0 0 rg"));

    [TestCase("data:image/svg+xml;charset=utf-16,<svg/>")]
    [TestCase("data:image/svg+xml,")]
    public void OtherSvgDataUrlsFail(string url)
        => Assert.That(Fails(() => TableLayoutTests.Pdf($"<img src=\"{url}\">")), Is.EqualTo("FPDF1103"));

    private const string Chain = "<feFlood flood-opacity='0' result='B'/><feColorMatrix in='SourceAlpha' type='matrix' values='0 0 0 0 0 0 0 0 0 0 0 0 0 0 0 0 0 0 127 0'/>"
        + "<feOffset dx='5' dy='2'/><feGaussianBlur stdDeviation='4'/><feColorMatrix type='matrix' values='0 0 0 0 .5 0 0 0 0 .4 0 0 0 0 .9 0 0 0 .33 0'/>"
        + "<feBlend mode='normal' in2='B' result='E'/><feBlend mode='normal' in='SourceGraphic' in2='E' result='shape'/>";
    private const string Region = "id='f' x='10' y='0' width='90' height='95' filterUnits='userSpaceOnUse' color-interpolation-filters='sRGB'";

    private static string Filtered(string primitives, string shape = "<g filter='url(#f)'><circle cx='50' cy='45' r='30' fill='#290E94'/></g>", string region = Region)
        => $"{Root} width='120' height='100' viewBox='0 0 120 100'>{shape}<defs><filter {region}>{primitives}</filter></defs></svg>";

    [Test]
    public void AnExportedDropShadowIsABlurredImageUnderTheShapeCutByTheFilterRegion()
    {
        var pdf = Pdf(Filtered(Chain));
        var image = pdf.IndexOf("/Bs1 Do", StringComparison.Ordinal);
        Assert.That(pdf, Does.Contain("10 0 90 95 re W n "));
        Assert.That(image, Is.GreaterThan(0).And.LessThan(pdf.IndexOf(" 0.1608 0.0549 0.5804 rg", StringComparison.Ordinal)));
        // The circle is 45pt wide, and blurred by twice 4px.
        var placed = TableLayoutTests.Layout("<style>body{margin:0}</style><img src=logo>", With(Filtered(Chain))).Single().Images.Single();
        var key = SvgPainter.ShadowKeys(placed.Vector!, placed).Single();
        Assert.That((key.Width, key.Height, key.Blur), Is.EqualTo((45d, 45d, 6d)));
        // The same drawing inline.
        Assert.That(Encoding.Latin1.GetString(TableLayoutTests.Pdf(Filtered(Chain))), Does.Contain("/Bs1 Do"));
    }

    // A rectangle with a hole, two overlapping halves and a turned square cover what they paint, and nothing else.
    [TestCase("<path fill-rule='evenodd' d='M20 20h40v40h-40zM30 30h20v20h-20z'/>", 0.75)]
    [TestCase("<path d='M20 20h40v40h-40zM30 30h20v20h-20z'/>", 1)]
    [TestCase("<path d='M20 20h40v40h-40zM30 30v20h20v-20z'/>", 0.75)]
    [TestCase("<rect x='20' y='20' width='30' height='40'/><rect x='30' y='20' width='30' height='40'/>", 1)]
    [TestCase("<rect x='30' y='30' width='20' height='20' transform='rotate(45 40 40)'/>", 0.5)]
    [TestCase("<path d='M5 5M20 20h40v40z'/>", 0.5)]
    public void TheShadowHasTheOutlineOfEveryFill(string shapes, double share)
    {
        var placed = TableLayoutTests.Layout("<style>body{margin:0}</style><img src=logo>", With(Filtered(Chain, $"<g filter='url(#f)'>{shapes}</g>"))).Single().Images.Single();
        var outline = SvgPainter.ShadowKeys(placed.Vector!, placed).Single().Outline!;
        var covered = outline.Coverage(120, 120, 100 / outline.Width, 10, CancellationToken.None);
        Assert.That(covered.Sum(v => (double)v) / 10_000, Is.EqualTo(share).Within(0.002));
    }

    [Test]
    public void ShadowsOfManyFullSizeFillsAreLimited()
    {
        var fills = string.Concat(Enumerable.Repeat("<rect x='20' y='10' width='70' height='75'/>", 40));
        Assert.That(Fails(() => Pdf(Filtered(Chain, $"<g filter='url(#f)'>{fills}</g>"))), Is.EqualTo("FPDF1401"));
    }

    [Test]
    public void DropShadowPrimitiveTakesItsDefaultsAndABoundingBoxRegion()
    {
        const string Rect = "<rect x='20' y='10' width='60' height='40' rx='8' fill='#fff' filter='url(#f)'/>";
        // 2 user units right and down with a deviation of 2, black, in a region a tenth larger on every side.
        Assert.That(Pdf(Filtered("<feDropShadow/>", Rect, "id='f'")), Does.Contain("14 6 72 48 re W n ").And.Contain("/Bs1 Do"));
        Assert.That(Fails(() => Pdf(Filtered("<feDropShadow flood-color='#336699'/>", Rect, "id='f'"))), Is.EqualTo("FPDF1103"), "linearRGB");
    }

    [TestCase("<feGaussianBlur stdDeviation='4'/>", null)]
    [TestCase("<feDropShadow stdDeviation='0'/>", null)]
    [TestCase(Chain, "<circle cx='50' cy='45' r='30' fill-opacity='.5' filter='url(#f)'/>")]
    [TestCase(Chain, "<circle cx='50' cy='45' r='30' stroke='red' filter='url(#f)'/>")]
    [TestCase(Chain, "<circle cx='50' cy='45' r='30' opacity='.5' filter='url(#f)'/>")]
    [TestCase(Chain, "<g transform='rotate(5)' filter='url(#f)'><circle cx='50' cy='45' r='30'/></g>")]
    [TestCase(Chain, "<circle cx='5' cy='45' r='30' filter='url(#f)'/>")] // starts left of the region
    [TestCase(Chain, "<circle cx='50' cy='45' r='30' filter='url(#missing)'/>")]
    public void OtherFiltersAndShapesFail(string primitives, string? shape)
        => Assert.That(Fails(() => Pdf(shape is null ? Filtered(primitives) : Filtered(primitives, shape))), Is.EqualTo("FPDF1103"));

    [Test]
    public void AFilterNothingUsesChangesNothing()
        => Assert.That(Pdf(Filtered("<feTurbulence/>", "<circle cx='50' cy='45' r='30'/>")), Does.Not.Contain("/Bs1"));
}
