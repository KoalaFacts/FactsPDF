using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// Media Queries 4 evaluated as Chrome evaluates them when it prints (R5ej): the
/// medium is print and the viewport is the page area. The page here is 310pt x 195pt with 18pt margins,
/// so the page area is 274pt x 159pt (365.33px x 212px, landscape, aspect ratio 1.72).
/// </summary>
[TestFixture]
public sealed class MediaQueryTests
{
    private static readonly PdfOptions Page = new() { PageWidth = 310, PageHeight = 195, Margin = 18 };
    private const string Body = "<p>Quarterly revenue</p>";

    private static byte[] Pdf(string html, PdfOptions? options = null)
    {
        using var output = new MemoryStream();
        // With a doctype: without one, non-strict mode lays the page out by Chrome's quirks rules.
        PdfConverter.Convert("<!doctype html>" + html, output, options ?? Page);
        return output.ToArray();
    }

    private static readonly byte[] Applied = Pdf("<style>p{color:red}</style>" + Body);
    private static readonly byte[] Ignored = Pdf(Body);

    private static void Applies(string media, bool applied)
        => Assert.That(Pdf("<style>@media " + media + "{p{color:red}}</style>" + Body), Is.EqualTo(applied ? Applied : Ignored), media);

    [TestCase("print", true)]
    [TestCase("all", true)]
    [TestCase("PRINT", true)]
    [TestCase("screen", false)]
    [TestCase("speech", false)]
    [TestCase("tv, print", true)]
    [TestCase("tv, projection", false)]
    [TestCase("not screen", true)]
    [TestCase("not print", false)]
    [TestCase("only print", true)]
    [TestCase("only screen", false)]
    [TestCase("not all and (monochrome)", true)]
    [TestCase("screen and (color)", false)]
    [TestCase("print and (color)", true)]
    public void MediaTypesAndModifiersMatchAsWhenPrinting(string media, bool applied) => Applies(media, applied);

    // Boundaries pinned on both sides: the page area is 274pt (365.33px) wide and 159pt (212px) high.
    [TestCase("(min-width:365px)", true)]
    [TestCase("(min-width:366px)", false)]
    [TestCase("(max-width:274pt)", true)]
    [TestCase("(max-width:273.9pt)", false)]
    [TestCase("(width:274pt)", true)]
    [TestCase("(min-width:20em)", true)]
    [TestCase("(min-width:23em)", false)]
    [TestCase("(max-height:212px)", true)]
    [TestCase("(max-height:211px)", false)]
    [TestCase("(width >= 274pt)", true)]
    [TestCase("(width > 274pt)", false)]
    [TestCase("(274pt < width)", false)]
    [TestCase("(274pt <= width)", true)]
    [TestCase("(200px < width <= 274pt)", true)]
    [TestCase("(400px > width > 366px)", false)]
    [TestCase("(height < 159pt)", false)]
    [TestCase("(width)", true)]
    [TestCase("(min-width:0)", true)]
    [TestCase("(max-width:0)", false)]
    public void WidthAndHeightReadThePageArea(string media, bool applied) => Applies(media, applied);

    [TestCase("(orientation:landscape)", true)]
    [TestCase("(orientation:portrait)", false)]
    [TestCase("(min-aspect-ratio:3/2)", true)]
    [TestCase("(min-aspect-ratio:16/9)", false)]
    [TestCase("(max-aspect-ratio:2)", true)]
    [TestCase("(aspect-ratio > 1)", true)]
    [TestCase("(aspect-ratio:274/159)", true)]
    public void OrientationAndAspectRatioReadThePageArea(string media, bool applied) => Applies(media, applied);

    [TestCase("(color)", true)]
    [TestCase("not (color)", false)]
    [TestCase("(monochrome)", false)]
    [TestCase("(monochrome:0)", true)]
    [TestCase("(max-monochrome:0)", true)]
    [TestCase("(min-monochrome:1)", false)]
    [TestCase("(grid)", false)]
    [TestCase("(grid:0)", true)]
    [TestCase("(color-index)", false)]
    [TestCase("(color-index:0)", true)]
    [TestCase("(color) and (monochrome)", false)]
    [TestCase("(monochrome) or (color)", true)]
    [TestCase("((monochrome) or (color)) and (orientation:landscape)", true)]
    [TestCase("not ((monochrome) or (grid))", true)]
    public void FixedPrintFeaturesAndConditions(string media, bool applied) => Applies(media, applied);

    [Test]
    public void ANonMatchingBlockIsIgnoredWholeEvenWhenItsContentIsUnsupported()
    {
        // Chrome never applies the block, so its declarations are not checked; a matching block still is.
        Assert.That(Pdf("<style>@media screen{p{display:inline-flex}@page{margin:1cm}}</style>" + Body), Is.EqualTo(Ignored));
        Assert.That(Assert.Throws<FactsPdfException>(() => Pdf("<style>@media print{p{display:inline-flex}}</style>" + Body))!.Code,
            Is.EqualTo("FPDF1202"));
    }

    [Test]
    public void MediaQueriesNestInStyleRulesAndInOneAnother()
    {
        Assert.That(Pdf("<style>p{@media (orientation:landscape){color:red}}</style>" + Body), Is.EqualTo(Applied));
        Assert.That(Pdf("<style>@media print{@media (max-width:100px){p{color:red}}}</style>" + Body), Is.EqualTo(Ignored));
    }

    [TestCase("screen", false)]
    [TestCase("print and (orientation:landscape)", true)]
    [TestCase("(max-width:100px)", false)]
    [TestCase(" all ", true)]
    public void StyleMediaAttributeUsesTheSameEvaluator(string media, bool applied)
        => Assert.That(Pdf("<style media='" + media + "'>p{color:red}</style>" + Body), Is.EqualTo(applied ? Applied : Ignored));

    [TestCase("(hover:hover)")]
    [TestCase("(pointer:fine)")]
    [TestCase("(any-hover)")]
    [TestCase("(resolution:1dppx)")]
    [TestCase("(prefers-reduced-data:reduce)")]
    [TestCase("(color-gamut:srgb)")]
    [TestCase("(scripting:maybe)")]
    [TestCase("(prefers-color-scheme:light dark)")]
    [TestCase("(min-scripting:enabled)")]
    [TestCase("(update > none)")]
    [TestCase("(device-width:100px)")]
    [TestCase("(color:8)")]
    [TestCase("(min-color:1)")]
    [TestCase("(width:10vw)")]
    [TestCase("(width:calc(1px + 1px))")]
    [TestCase("(min-width:-1px)")]
    [TestCase("(min-width)")]
    [TestCase("(widht:100px)")]
    [TestCase("(orientation:sideways)")]
    [TestCase("(grid:2)")]
    [TestCase("(aspect-ratio:0/1)")]
    [TestCase("(orientation > 1)")]
    [TestCase("(100px < width = 300px)")]
    [TestCase("foo(bar)")]
    [TestCase("()")]
    [TestCase("print and (hover)")]
    [TestCase("not (hover)")]
    [TestCase("(hover) or (monochrome)")]
    [TestCase("(hover) and (color)")]
    [TestCase("screen, (hover)")]
    [TestCase("not print and (hover)", Description = "not (print and unknown) stays unknown")]
    public void UnmodelledFeaturesFailInBothModes(string media)
    {
        var html = "<style>@media " + media + "{p{color:red}}</style>" + Body;
        Assert.That(Assert.Throws<FactsPdfException>(() => Pdf(html))!.Code, Is.EqualTo("FPDF1204"), media);
        Assert.That(Assert.Throws<FactsPdfException>(() => Pdf(html, Page with { Strict = false }))!.Code, Is.EqualTo("FPDF1204"), media);
    }

    // Media Queries 4 conditions are three-valued: an unmodelled feature is unknown, and a query that is
    // decided without it prints as Chrome prints it (a CSS framework's screen-only blocks, above all).
    [TestCase("print, (hover)", true)]
    [TestCase("(hover), print", true)]
    [TestCase("(hover) or (color)", true)]
    [TestCase("not screen and (hover)", true)]
    [TestCase("screen and (hover)", false)]
    [TestCase("screen and (-webkit-min-device-pixel-ratio:0)", false)]
    [TestCase("(hover) and (monochrome)", false)]
    [TestCase("(max-device-width:480px) and (orientation:portrait)", false, Description = "the page area here is landscape")]
    [TestCase("tv and (transform-3d), screen", false, Description = "a feature no browser knows is unknown too")]
    public void AQueryDecidedWithoutAnUnmodelledFeatureIsEvaluated(string media, bool applied)
    {
        Applies(media, applied);
        Assert.That(Pdf("<style>@media " + media + "{p{color:red}}</style>" + Body, Page with { Strict = false }),
            Is.EqualTo(applied ? Applied : Ignored), media);
    }

    // Non-strict mode: a block whose condition stays unknown is refused only for a rule in it that selects
    // an element; rules that select nothing print the same whether the condition holds or not.
    [Test]
    public void AnUndecidedBlockFailsOnlyForARuleThatSelectsAnElementWhenNonStrict()
    {
        var unused = "<style>@media (hover){.unused{color:red}@media print{.other{float:left}}}</style>" + Body;
        Assert.That(Assert.Throws<FactsPdfException>(() => Pdf(unused))!.Code, Is.EqualTo("FPDF1204"));
        Assert.That(Pdf(unused, Page with { Strict = false }), Is.EqualTo(Ignored));
        foreach (var block in new[] { "p{color:red}", "@media print{p{color:red}}", "@keyframes k{from{color:red}}", "@page{margin:1cm}" })
        {
            var error = Assert.Throws<FactsPdfException>(() => Pdf("<style>@media (hover){" + block + "}</style>" + Body, Page with { Strict = false }))!;
            Assert.That(error.Code, Is.EqualTo("FPDF1204"), block);
            Assert.That(error.Message, Does.Contain("hover"), block);
        }
    }

    [TestCase("screen or print", false)]
    [TestCase("only (color)", false)]
    [TestCase("print and", false)]
    [TestCase("(color) and (grid) or (monochrome)", false)]
    [TestCase("and print", false)]
    [TestCase("screen or print, print", true)]
    public void MalformedQueriesFailStrictAndAreNotAllWhenNonStrict(string media, bool applied)
    {
        var html = "<style>@media " + media + "{p{color:red}}</style>" + Body;
        Assert.That(Assert.Throws<FactsPdfException>(() => Pdf(html))!.Code, Is.EqualTo("FPDF1204"), media);
        PdfWarnings? warnings = null;
        var pdf = Pdf(html, Page with { Strict = false, WarningHandler = w => warnings = w });
        var expected = applied ? Pdf("<style>p{color:red}</style>" + Body, Page with { Strict = false })
            : Pdf(Body, Page with { Strict = false });
        Assert.That(pdf, Is.EqualTo(expected), media);
        Assert.That(warnings!.Items.Select(x => x.Code), Is.EqualTo(new[] { "FPDF1204" }), media);
    }

    [Test]
    public void AQueryKeepsReadingThePageAsItWasBeforeWideContentShrinksIt()
    {
        // The page area is narrower than 700px; the 620pt block makes layout wider than that, and the page prints scaled down.
        var page = Page with { PageWidth = 560, Margin = 20 };
        var wide = "<div style='width:620pt;height:10pt;background:#eee'></div>" + Body;
        Assert.That(Pdf("<style>@media (min-width:700px){p{color:red}}</style>" + wide, page), Is.EqualTo(Pdf(wide, page)));
        Assert.That(Pdf("<style>@media (max-width:700px){p{color:red}}</style>" + wide, page),
            Is.EqualTo(Pdf("<style>p{color:red}</style>" + wide, page)));
    }

    // The discrete features Chrome reports as constants when it prints with no user preference: scripting is
    // enabled, a printed page does not update, the colour scheme is light, nothing is reduced, no forced colours.
    [TestCase("(scripting:enabled)", true)]
    [TestCase("(scripting:none)", false)]
    [TestCase("(scripting:initial-only)", false)]
    [TestCase("(scripting)", true)]
    [TestCase("(update:none)", true)]
    [TestCase("(update:fast)", false)]
    [TestCase("(update)", false)]
    [TestCase("(prefers-color-scheme:light)", true)]
    [TestCase("(prefers-color-scheme:DARK)", false)]
    [TestCase("(prefers-color-scheme)", true)]
    [TestCase("(prefers-reduced-motion:no-preference)", true)]
    [TestCase("(prefers-reduced-motion:reduce)", false)]
    [TestCase("(prefers-reduced-motion)", false)]
    [TestCase("(prefers-contrast:no-preference)", true)]
    [TestCase("(prefers-contrast:more)", false)]
    [TestCase("(prefers-contrast)", false)]
    [TestCase("(prefers-reduced-transparency:reduce)", false)]
    [TestCase("(prefers-reduced-transparency:no-preference)", true)]
    [TestCase("(forced-colors:none)", true)]
    [TestCase("(forced-colors:active)", false)]
    [TestCase("(forced-colors)", false)]
    [TestCase("not (prefers-color-scheme:dark)", true)]
    [TestCase("print and (scripting:enabled) and (update:none)", true)]
    public void ConstantPrintFeaturesMatchChromeWithoutUserPreferences(string media, bool applied) => Applies(media, applied);

    // Chrome's print viewport is the page area the @page size and margins leave, the area vw and vh use: the
    // stylesheets are read again against it. Here @page makes the page area 200pt x 300pt (portrait).
    [TestCase("(orientation:portrait)", true)]
    [TestCase("(width:200pt)", true)]
    [TestCase("(min-width:201pt)", false)]
    [TestCase("(max-height:300pt) and (min-height:300pt)", true)]
    [TestCase("(aspect-ratio:2/3)", true)]
    public void PageAreaFeaturesReadTheAreaAnAtPageSizeAndMarginLeave(string media, bool applied)
    {
        const string page = "@page{size:240pt 340pt;margin:20pt}";
        Assert.That(Pdf("<style>" + page + "@media " + media + "{p{color:red}}</style>" + Body),
            Is.EqualTo(Pdf("<style>" + page + (applied ? "p{color:red}" : "") + "</style>" + Body)), media);
    }

    // The order of the rules does not matter: a query before the @page rule reads the same area.
    [Test]
    public void AnAtPageRuleAfterTheQueryStillDecidesThePageArea()
        => Assert.That(Pdf("<style>@media (orientation:landscape){p{color:red}}@page{margin:10pt 100pt}</style>" + Body),
            Is.EqualTo(Pdf("<style>@page{margin:10pt 100pt}</style>" + Body)));

    // A page size that depends on the queries reading it is a cycle Chrome's answer to is not modelled.
    [Test]
    public void AnAtPageSizeThatDependsOnAPageAreaQueryFails()
        => Assert.That(Assert.Throws<FactsPdfException>(() => Pdf(
                "<style>@media (orientation:landscape){@page{size:200pt 400pt}}</style>" + Body))!.Code,
            Is.EqualTo("FPDF1204"));

    // em margins resolve against the root font size, which the queries cannot know yet: a mismatch fails.
    [Test]
    public void AnAtPageMarginInEmOnALargerRootFontFails()
        => Assert.That(Assert.Throws<FactsPdfException>(() => Pdf(
                "<style>html{font-size:20pt}@page{margin:2em}@media (min-width:1px){p{color:red}}</style>" + Body))!.Code,
            Is.EqualTo("FPDF1204"));

    // Over-correction: a media type or a fixed feature never reads the page area.
    [Test]
    public void AFixedFeatureBesideAnAtPageRuleNeedsNoPageArea()
        => Assert.That(Pdf("<style>@page{size:310pt 195pt;margin:18pt}@media print and (color){p{color:red}}</style>" + Body),
            Is.EqualTo(Pdf("<style>@page{size:310pt 195pt;margin:18pt}p{color:red}</style>" + Body)));
}
