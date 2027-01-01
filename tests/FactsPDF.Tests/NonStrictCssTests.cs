using System.Text;
using FactsPDF.CommandLine;
using FactsPDF.CssSyntax;
using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// Strict and non-strict CSS (docs/css-stylesheets.md, "Strict and non-strict CSS"). Strict mode, the
/// default, is unchanged. Non-strict mode drops CSS that is invalid per the CSS specifications exactly
/// as a browser does (class A): the page renders byte-identical to the same page with the invalid
/// declaration, rule or at-rule removed (or, for a declaration invalid at computed-value time, with
/// its value replaced by unset), and each drop is reported as a warning carrying the code, message
/// and offset strict mode throws. Valid CSS the renderer does not implement (class B) and resource
/// limits (class C) fail in both modes with the same error.
/// </summary>
[TestFixture]
public sealed class NonStrictCssTests
{
    private static readonly PdfWriter Writer = Pdf.Write().WithPage(p => p.Size(300, 400).Margin(20));

    // The user-agent stylesheet makes headings bold, which needs a bold font chain; these tests are not about bold.
    private const string Pin = "h1,h2,h3,h4,h5,h6,th{font-weight:normal}";

    private static string Document(string css, string body = "<h1>Invoice</h1><div class='panel'><p class='lead'>Paid in full</p></div><p>Thanks</p>") =>
        $"<!doctype html><html><head><style>{Pin}{css}</style></head><body>{body}</body></html>";

    private static (byte[] Pdf, PdfWarnings Warnings) NonStrict(string html, PdfWriter? writer = null)
    {
        PdfWarnings? warnings = null;
        var pdf = (writer ?? Writer).WithStrict(false).WithWarnings(report => warnings = report).ToBytes(html);
        Assert.That(warnings, Is.Not.Null, "The handler is called once for every successful conversion.");
        return (pdf, warnings!);
    }

    private static FactsPdfException Strict(string html) => Assert.Throws<FactsPdfException>(() => Writer.ToBytes(html))!;

    private static void AssertWarningIsTheStrictError(PdfWarning warning, FactsPdfException strict)
    {
        Assert.That(warning.Code, Is.EqualTo(strict.Code));
        Assert.That(warning.ToString(), Is.EqualTo(strict.Message));
        Assert.That(warning.SourceOffset, Is.EqualTo(strict.SourceOffset));
    }

    // Class A: invalid per the specifications, so Chrome drops it while parsing (each verdict was
    // checked against Chrome 158's CSSOM). The third column is the page with the dropped CSS removed.
    [TestCase("p{colr:red;color:navy}", "p{color:navy}", Description = "unknown property")]
    [TestCase("p{-moz-transform:rotate(5deg);color:navy}", "p{color:navy}", Description = "prefix Chrome does not know")]
    [TestCase("p{--:red;color:navy}", "p{color:navy}", Description = "-- alone is not a custom property")]
    [TestCase("p{color:bogus;font-size:14pt}", "p{font-size:14pt}", Description = "unknown colour keyword")]
    [TestCase("p{color:red blue;font-size:14pt}", "p{font-size:14pt}", Description = "two colours")]
    [TestCase("p{font-size:-4pt;color:navy}", "p{color:navy}", Description = "negative font size")]
    [TestCase(".panel{padding:-4pt;color:navy}", ".panel{color:navy}", Description = "negative padding")]
    [TestCase("p{margin:1pt 2pt 3pt 4pt 5pt;color:navy}", "p{color:navy}", Description = "five margin values")]
    [TestCase("p{margin-top:5foo;color:navy}", "p{color:navy}", Description = "unknown unit")]
    [TestCase(".panel{border:1pt solid red dashed}", ".panel{}", Description = "two border styles")]
    [TestCase("p{font-weight:1001}", "p{}", Description = "weight above 1000")]
    [TestCase("p{text-align:middle;color:navy}", "p{color:navy}", Description = "unknown keyword")]
    [TestCase("p{color:inherit red}", "p{}", Description = "CSS-wide keyword with another value")]
    [TestCase("p{color:;font-size:14pt}", "p{font-size:14pt}", Description = "empty value")]
    [TestCase("p{color:var(brand);font-size:14pt}", "p{font-size:14pt}", Description = "malformed var()")]
    [TestCase("p{float:lefty}", "p{}", Description = "unknown float keyword")]
    [TestCase("p..x{color:red}p{color:navy}", "p{color:navy}", Description = "selector: dot without a class")]
    [TestCase("p > {color:red}p{color:navy}", "p{color:navy}", Description = "selector: trailing combinator")]
    [TestCase("h1,,p{color:red}p{color:navy}", "p{color:navy}", Description = "selector: empty selector in the list")]
    [TestCase("p:frobnicate{color:red}p{color:navy}", "p{color:navy}", Description = "selector: unknown pseudo-class")]
    [TestCase("#1a{color:red}p{color:navy}", "p{color:navy}", Description = "selector: ID that is not an identifier")]
    [TestCase("[a b]{color:red}p{color:navy}", "p{color:navy}", Description = "selector: malformed attribute")]
    [TestCase("@frobnicate{p{color:red}}p{color:navy}", "p{color:navy}", Description = "unknown at-rule with a block")]
    [TestCase("@frobnicate;p{color:navy}", "p{color:navy}", Description = "unknown statement at-rule")]
    [TestCase("@-ms-viewport{width:device-width}p{color:navy}", "p{color:navy}", Description = "a viewport at-rule Chrome never had")]
    [TestCase("@viewport{width:device-width}p{color:navy}", "p{color:navy}", Description = "the withdrawn @viewport")]
    [TestCase("@media print;p{color:navy}", "p{color:navy}", Description = "@media without a block")]
    [TestCase("@media print{@frobnicate;p{color:navy}}", "@media print{p{color:navy}}", Description = "unknown at-rule inside @media")]
    [TestCase("p{color:navy;@frobnicate;font-size:14pt}", "p{color:navy;font-size:14pt}", Description = "unknown at-rule inside a style rule")]
    [TestCase("@keyframes none{from{color:red}}p{color:navy}", "p{color:navy}", Description = "keyframes named none")]
    [TestCase("@media print{color:red;p{color:red}h1{color:navy}}", "@media print{h1{color:navy}}", Description = "a loose declaration in @media starts a rule that the following block completes: the p rule goes with it")]
    [TestCase("@media print{p{color:navy}color:red;h1{color:red}}", "@media print{p{color:navy}}", Description = "a loose declaration after a rule drops the next rule")]
    [TestCase("@media print{p{color:navy}color:red}", "@media print{p{color:navy}}", Description = "a loose declaration at the end of @media")]
    [TestCase("@layer a{color:red;p{color:red}h1{color:navy}}", "@layer a{h1{color:navy}}", Description = "the same inside @layer")]
    [TestCase("@media print{;p{color:red}h1{color:navy}}", "@media print{h1{color:navy}}", Description = "a leading semicolon belongs to the next rule's prelude")]
    [TestCase("@media print{@media print{color:red;p{color:red}h1{color:navy}}}", "@media print{@media print{h1{color:navy}}}", Description = "nested @media blocks")]
    public void InvalidCssIsDroppedLikeABrowserAndReportedWithTheStrictError(string css, string withoutIt)
    {
        var html = Document(css);
        var strict = Strict(html);
        var (pdf, warnings) = NonStrict(html);
        Assert.That(pdf, Is.EqualTo(Writer.ToBytes(Document(withoutIt))), css);
        Assert.That(warnings.Items, Has.Count.EqualTo(1), string.Join("\n", warnings.Items));
        Assert.That(warnings.TotalCount, Is.EqualTo(1));
        AssertWarningIsTheStrictError(warnings.Items[0], strict);
    }

    [TestCase("<p style='colour:blue;font-size:14pt'>x</p>", "<p style='font-size:14pt'>x</p>")]
    [TestCase("<p style='color:bogus'>x</p>", "<p style=''>x</p>")]
    [TestCase("<p style='padding-left:-1pt;color:navy'>x</p>", "<p style='color:navy'>x</p>")]
    public void InvalidStyleAttributeDeclarationsAreDropped(string body, string withoutIt)
    {
        var html = Document("", body);
        var strict = Strict(html);
        var (pdf, warnings) = NonStrict(html);
        Assert.That(pdf, Is.EqualTo(Writer.ToBytes(Document("", withoutIt))));
        Assert.That(warnings.Items, Has.Count.EqualTo(1));
        AssertWarningIsTheStrictError(warnings.Items[0], strict);
    }

    // CSS Syntax error recovery: the parser drops exactly what a browser drops and nothing else.
    [TestCase("p{color:navy} }", "p{color:navy}", 1, Description = "stray closing brace starts a rule that never gets a block (both errors share one location)")]
    [TestCase("p{color:'abc\n;font-size:14pt}h1{color:navy}", "p{font-size:14pt}h1{color:navy}", 1, Description = "bad string drops its declaration")]
    [TestCase("p{color:navy", "p{color:navy}", 1, Description = "unclosed block at the end is closed")]
    [TestCase("p{color:navy}/* unterminated", "p{color:navy}", 1, Description = "unterminated comment runs to the end")]
    public void SyntaxErrorsRecoverLikeABrowser(string css, string withoutIt, int count)
    {
        var html = Document(css);
        var strict = Strict(html);
        Assert.That(strict.Code, Is.EqualTo("FPDF1203"));
        var (pdf, warnings) = NonStrict(html);
        Assert.That(pdf, Is.EqualTo(Writer.ToBytes(Document(withoutIt))));
        Assert.That(warnings.Items.Select(w => w.Code), Is.All.EqualTo("FPDF1203"));
        Assert.That(warnings.TotalCount, Is.EqualTo(count));
        AssertWarningIsTheStrictError(warnings.Items[0], strict);
    }

    // Invalid at computed-value time: the declaration still wins the cascade and computes as unset.
    [TestCase("body{color:navy}.lead{color:var(--missing)}", "body{color:navy}.lead{color:unset}")]
    [TestCase(":root{--c:bogus}.lead{color:var(--c)}", ".lead{color:unset}")]
    [TestCase("p{margin-bottom:20pt}.lead{margin-bottom:var(--gap)}", "p{margin-bottom:20pt}.lead{margin-bottom:unset}")]
    [TestCase(":root{--w:-2pt}.panel{padding:var(--w) 4pt}", ".panel{padding:unset}")]
    [TestCase(":root{--a:var(--b);--b:var(--a)}.lead{color:var(--a)}", ".lead{color:unset}")]
    public void InvalidSubstitutionsBehaveAsUnset(string css, string unset)
    {
        var html = Document(css);
        var strict = Strict(html);
        var (pdf, warnings) = NonStrict(html);
        Assert.That(pdf, Is.EqualTo(Writer.ToBytes(Document(unset))), css);
        Assert.That(warnings.Items, Has.Count.EqualTo(1));
        AssertWarningIsTheStrictError(warnings.Items[0], strict);
    }

    // Declarations a specification defines and Chrome does not read (CSS.supports is false in the
    // reference Chrome): Chrome drops them, so non-strict mode does, and strict mode still refuses.
    [TestCase("p::before{content:leader(dotted)}", "FPDF1202")]
    [TestCase("p::after{content:'a' leader('.') 'b'}", "FPDF1202")]
    [TestCase("p::before{content:string(title)}", "FPDF1202")]
    [TestCase("p::before{content:element(header)}", "FPDF1202")]
    [TestCase("h1{string-set:title content()}", "FPDF1201")]
    [TestCase("h1{bookmark-level:1}", "FPDF1201")]
    [TestCase("p{footnote-display:inline}", "FPDF1201")]
    [TestCase("p{float:footnote}", "FPDF1202")]
    [TestCase("p{float:bottom}", "FPDF1202")]
    [TestCase("p{position:running(header)}", "FPDF1202")]
    [TestCase("p{text-spacing:none}", "FPDF1201")]
    public void DeclarationsChromeDoesNotReadAreDroppedInNonStrictModeOnly(string css, string code)
    {
        var strict = Strict(Document(css));
        Assert.That(strict.Code, Is.EqualTo(code));
        var (pdf, warnings) = NonStrict(Document(css));
        Assert.That(pdf, Is.EqualTo(Writer.ToBytes(Document(""))));
        Assert.That(warnings.TotalCount, Is.EqualTo(1));
        Assert.That(warnings.Items[0].Code, Is.EqualTo(code));
        Assert.That(warnings.Items[0].Message, Does.Contain("Chrome does not read this declaration"));
    }

    // Values Chrome reads stay refused in both modes, on the same properties.
    [TestCase("p::before{content:url(x.png)}")]
    [TestCase("p{position:absolute}")]
    [TestCase("p{float:left}", "<p>A</p>text")]
    public void WhatChromeReadsIsNotDropped(string css, string? body = null)
    {
        var html = body is null ? Document(css) : Document(css, body);
        var strict = Strict(html);
        Assert.That(Assert.Throws<FactsPdfException>(() => NonStrict(html))!.Message, Is.EqualTo(strict.Message));
    }

    // Class B: valid CSS the renderer does not implement fails in both modes with the same error,
    // because dropping it would render something different from a browser.
    [TestCase("p{position:fixed}")]
    [TestCase("ul{display:flex}", "<ul><li>x</li></ul>")]
    [TestCase("p{font-style:oblique -10deg}")]
    [TestCase("p{transform:perspective(9px) rotateY(9deg)}")]
    [TestCase("p{column-span:2}")]
    [TestCase("p{background:url(x.png)}")]
    [TestCase("div{display:var(--missing, initial)}", "<div>x</div>")]
    [TestCase("@font-face{font-family:x;src:url(x.woff2);unicode-range:U+0-7F}")]
    [TestCase("@page:first{margin:0}")]
    [TestCase("@media (hover:hover){p{color:red}}")]
    [TestCase("p{display:var(--missing)}")]
    [TestCase(":root{--d:flex}ul{display:var(--d)}", "<ul><li>x</li></ul>")]
    [TestCase("", "<style media='(prefers-reduced-data:reduce)'>p{color:red}</style><p>x</p>", Description = "style media with an unmodelled feature")]
    public void ValidButUnsupportedCssFailsInBothModes(string css, string? body = null)
    {
        var html = body is null ? Document(css) : Document(css, body);
        var strict = Strict(html);
        var nonStrict = Assert.Throws<FactsPdfException>(() => Writer.WithStrict(false).ToBytes(html))!;
        Assert.That(nonStrict.Code, Is.EqualTo(strict.Code), css);
        if (!css.Contains("var(", StringComparison.Ordinal))
        {
            Assert.That(nonStrict.Message, Is.EqualTo(strict.Message));
            Assert.That(nonStrict.SourceOffset, Is.EqualTo(strict.SourceOffset));
        }
    }

    // HTML processes a style element only when its type is absent, empty or text/css (ASCII
    // case-insensitive; Chrome 158 ignores text/css with parameters or white space too). Any other
    // type is not a stylesheet and not an error: both modes ignore the whole element, with no warning.
    [TestCase("text/less")]
    [TestCase("text/css; charset=utf-8")]
    [TestCase(" text/css")]
    [TestCase("text/x-template")]
    public void ANonCssStyleElementIsIgnoredInBothModes(string type)
    {
        var html = $"<!doctype html><html><head><style type='{type}' media='screen' data-x>p{{colr:red;color:navy}}</style><style>{Pin}h1{{color:navy}}</style></head><body><h1>T</h1><p>x</p></body></html>";
        var expected = Writer.ToBytes($"<!doctype html><html><head><style>{Pin}h1{{color:navy}}</style></head><body><h1>T</h1><p>x</p></body></html>");
        Assert.That(Writer.WithStrict(true).ToBytes(html), Is.EqualTo(expected));
        var (pdf, warnings) = NonStrict(html);
        Assert.That(pdf, Is.EqualTo(expected));
        Assert.That(warnings.Items, Is.Empty);
    }

    // Over-correction guard: an element that is still a stylesheet keeps failing for what it holds.
    [Test]
    public void AStyleElementWithAnUnsupportedMediaOrAttributeStillFails()
    {
        Assert.That(Strict("<!doctype html><html><head><style media='(hover:hover)'>p{color:navy}</style></head><body><p>x</p></body></html>").Code, Is.EqualTo("FPDF1204"));
        Assert.That(Strict("<!doctype html><html><head><style type='text/less' dir='rtl'>p{color:navy}</style></head><body><p>x</p></body></html>").Code, Is.EqualTo("FPDF1103"));
    }

    [TestCase("TEXT/CSS")]
    [TestCase("")]
    public void ACssStyleElementTypeIsAStylesheetInBothModes(string type)
    {
        var html = $"<!doctype html><html><head><style type='{type}'>p{{color:navy}}</style></head><body><p>x</p></body></html>";
        var expected = Writer.ToBytes("<!doctype html><html><head><style>p{color:navy}</style></head><body><p>x</p></body></html>");
        Assert.That(Writer.ToBytes(html), Is.EqualTo(expected));
        Assert.That(NonStrict(html).Pdf, Is.EqualTo(expected));
    }

    [Test]
    public void ResourceLimitsFailInBothModes()
    {
        var html = Document(string.Concat(Enumerable.Repeat("p{colr:red;color:navy}", 4)));
        var limited = Writer.WithLimits(l => l.MaxCssDeclarations(3));
        var strict = Assert.Throws<FactsPdfException>(() => limited.WithStrict(true).ToBytes(html.Replace("colr:red;", "", StringComparison.Ordinal)))!;
        Assert.That(strict.Code, Is.EqualTo("FPDF1205"));
        var nonStrict = Assert.Throws<FactsPdfException>(() => limited.WithStrict(false).ToBytes(html))!;
        Assert.That(nonStrict.Code, Is.EqualTo("FPDF1205"));
    }

    [Test]
    public void StrictIsTheDefaultAndUnchanged()
    {
        var invalid = Document("p{colr:red}");
        Assert.That(Assert.Throws<FactsPdfException>(() => Pdf.Write().ToBytes(invalid))!.Code, Is.EqualTo("FPDF1201"));
        Assert.That(Assert.Throws<FactsPdfException>(() => Pdf.Write().WithStrict(true).ToBytes(invalid))!.Code, Is.EqualTo("FPDF1201"));
        var valid = Document("p{color:navy}");
        Assert.That(Writer.WithStrict(true).ToBytes(valid), Is.EqualTo(Writer.ToBytes(valid)));
        Assert.That(Writer.WithStrict(false).ToBytes(valid), Is.EqualTo(Writer.ToBytes(valid)));
        PdfWarnings? warnings = null;
        _ = Writer.WithWarnings(report => warnings = report).ToBytes(valid);
        Assert.That(warnings!.Items, Is.Empty);
        Assert.That(warnings.TotalCount, Is.Zero);
    }

    [Test]
    public void WarningsAreInSourceOrderAndDoNotChangeTheBytes()
    {
        var css = ":root{--x:1}.lead{color:var(--missing)}p{colr:red}h1{color:bogus}@frobnicate;";
        var html = Document(css, "<h1>T</h1><p class='lead' style='colour:red'>a</p><p class='lead'>b</p>");
        var (pdf, warnings) = NonStrict(html);
        Assert.That(warnings.Items.Select(w => w.SourceOffset), Is.Ordered);
        Assert.That(warnings.Items.Select(w => w.Code), Is.EqualTo(new[] { "FPDF1202", "FPDF1201", "FPDF1202", "FPDF1204", "FPDF1201" }));
        Assert.That(warnings.TotalCount, Is.EqualTo(5), "The var() declaration that fails for two elements is reported once.");
        Assert.That(Writer.WithStrict(false).ToBytes(html), Is.EqualTo(pdf), "A handler does not change the output.");
        using var stream = new MemoryStream();
        PdfWarnings? streamed = null;
        Writer.WithStrict(false).WithWarnings(report => streamed = report).ToStream(html, stream);
        Assert.That(stream.ToArray(), Is.EqualTo(pdf));
        Assert.That(streamed!.Items, Is.EqualTo(warnings.Items));
        var path = Path.Combine(Path.GetTempPath(), $"factspdf-nonstrict-{Guid.NewGuid():N}.pdf");
        try
        {
            PdfWarnings? filed = null;
            Writer.WithStrict(false).WithWarnings(report => filed = report).ToFile(html, path);
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(pdf));
            Assert.That(filed!.Items, Is.EqualTo(warnings.Items));
        }
        finally { File.Delete(path); }
    }

    [Test]
    public void ARepeatedStyleAttributeIsReportedForEveryElement()
    {
        var html = Document("", "<p style='colour:red'>a</p><p style='colour:red'>b</p><p style='colour:red'>c</p>");
        var (pdf, warnings) = NonStrict(html);
        Assert.That(warnings.Items, Has.Count.EqualTo(3));
        Assert.That(warnings.Items.Select(w => w.SourceOffset).Distinct().Count(), Is.EqualTo(3));
        Assert.That(pdf, Is.EqualTo(Writer.ToBytes(Document("", "<p>a</p><p>b</p><p>c</p>"))));
    }

    [Test]
    public void WarningsBeyondTheLimitAreCountedNotStored()
    {
        var css = string.Concat(Enumerable.Range(0, 6).Select(i => $"p{{colr{i}:red}}"));
        var (pdf, warnings) = NonStrict(Document(css), Writer.WithLimits(l => l.MaxCssWarnings(2)));
        Assert.That(warnings.Items, Has.Count.EqualTo(2));
        Assert.That(warnings.TotalCount, Is.EqualTo(6));
        Assert.That(pdf, Is.EqualTo(Writer.ToBytes(Document(""))));
        Assert.Throws<ArgumentOutOfRangeException>(() => Pdf.Write().WithLimits(l => l.MaxCssWarnings(0)));
    }

    [Test]
    public void AHandlerExceptionFailsTheConversionAndWritesNothing()
    {
        using var stream = new MemoryStream();
        var writer = Writer.WithStrict(false).WithWarnings(_ => throw new InvalidOperationException("stop"));
        Assert.Throws<InvalidOperationException>(() => writer.ToStream(Document("p{colr:red}"), stream));
        Assert.That(stream.Length, Is.Zero);
    }

    // The verdicts behind class A. Each "invalid" row is rejected by Chrome 158 (CSS.supports); each
    // "not proven" row is valid CSS, or quirks-mode CSS, or a value the grammar does not examine.
    [TestCase("color", "bogus", true)]
    [TestCase("color", "abc", false, Description = "quirks-mode hashless colour")]
    [TestCase("color", "rgb(1 2 3 / 50%)", false)]
    [TestCase("color", "frob(1)", true, Description = "unknown function")]
    [TestCase("width", "100", false, Description = "quirks-mode unitless length")]
    [TestCase("width", "-1px", true)]
    [TestCase("margin", "auto auto auto auto auto", true)]
    [TestCase("border", "1px solid red,", false, Description = "Chrome accepts the trailing comma")]
    [TestCase("font-family", "inherit red", false, Description = "Chrome reads it as one family name")]
    [TestCase("display", "flex", false)]
    [TestCase("display", "flexy", true)]
    [TestCase("box-shadow", "frobnicate", false, Description = "no grammar: never proven invalid")]
    [TestCase("colr", "red", true)]
    [TestCase("-webkit-box-shadow", "none", false)]
    [TestCase("--brand", "{ a }", false)]
    public void DeclarationVerdicts(string name, string value, bool invalid)
    {
        var limits = new CssSyntaxLimits();
        var result = CssSyntaxParser.ParseDeclarations(CssSourceText.Create(name + ":" + value, 0, limits), limits);
        var node = result.Declarations.Single();
        Assert.That(CssSpecValidity.InvalidDeclaration(node.Name, CssSyntaxAdapter.CanonicalName(node.Name.ToLowerInvariant()), node.Values),
            Is.EqualTo(invalid), $"{name}: {value}");
    }

    [TestCase("p..a", "invalid")]
    [TestCase("p > > a", "invalid")]
    [TestCase("p:foo", "invalid")]
    [TestCase("p::foo", "invalid")]
    [TestCase("p::before span", "invalid")]
    [TestCase("[a=b x]", "invalid")]
    [TestCase("[a=\"b\" s]", "invalid", Description = "Chrome 158 knows only the i flag")]
    [TestCase("p:first", "invalid", Description = "page pseudo-class outside @page")]
    [TestCase("ns|p", "invalid", Description = "undeclared namespace prefix")]
    [TestCase("p:not()", "invalid")]
    [TestCase("p:has(:has(a))", "invalid")]
    [TestCase("p:lang(en, fr)", "invalid", Description = "Chrome 158 takes one identifier")]
    [TestCase("p:hover", "valid")]
    [TestCase("p:is(:foo)", "valid", Description = "a forgiving list drops what it cannot parse")]
    [TestCase("p:is()", "valid")]
    [TestCase("p:nth-child(2 of .a, b)", "valid")]
    [TestCase("*|p", "valid")]
    [TestCase("p::-webkit-scrollbar", "valid", Description = "paints nothing in print, so its rules never match")]
    [TestCase("p::selection", "valid", Description = "paints nothing in print, so its rules never match")]
    public void SelectorVerdicts(string selector, string verdict)
    {
        var limits = new CssSyntaxLimits();
        var result = CssSyntaxParser.ParseStylesheet(CssSourceText.Create(selector + "{}", 0, limits), limits);
        var rule = (CssQualifiedRuleNode)result.Rules.Single();
        var budget = new CssBudget(new PdfOptions(), CancellationToken.None);
        var outcome = "valid";
        try { CssSelectorParser.Compile(rule.Prelude, budget, 0, nested: false, namespaces: null); }
        catch (FactsPdfException error) { Assert.That(error.Code, Is.EqualTo("FPDF1203")); outcome = CssSelectorParser.IsInvalid(error) ? "invalid" : "unsupported"; }
        Assert.That(outcome, Is.EqualTo(verdict), selector);
    }

    private static (int Exit, string[] Lines, byte[] Output) Cli(string html, params string[] extra)
    {
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(html));
        using var output = new MemoryStream();
        using var error = new StringWriter();
        var exit = CliApplication.Run(["-", "-", .. extra], input, output, error, CancellationToken.None);
        return (exit, error.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries), output.ToArray());
    }

    [TestCase("--strict=false")]
    [TestCase("--strict", "false")]
    [TestCase("--strict", "FALSE")]
    public void CliNonStrictPrintsEachWarningAndExitsZero(params string[] option)
    {
        var html = "<!doctype html><html><head><style>\np{colr:red}\nh1{color:bogus}\n</style></head><body><h1 style='font-weight:normal'>T</h1><p>x</p></body></html>";
        var (exit, lines, output) = Cli(html, option);
        Assert.That(exit, Is.Zero);
        Assert.That(lines, Is.EqualTo(new[]
        {
            "warning FPDF1201: CSS property 'colr' is not supported. Location: line 2, column 3.",
            "warning FPDF1202: Use #rgb, #rgba, #rrggbb, #rrggbbaa or a standard CSS named color. Location: line 3, column 10.",
            $"Wrote 1 page(s), {output.Length} bytes.",
        }));
        Assert.That(output, Is.EqualTo(Pdf.Write().ToBytes(html.Replace("p{colr:red}", "", StringComparison.Ordinal).Replace("h1{color:bogus}", "", StringComparison.Ordinal))));
    }

    // A browser's parser drops @charset wherever it stands in a style element, so both modes accept it.
    [TestCase("@charset \"UTF-8\";p{color:navy}")]
    [TestCase("p{color:navy}@charset \"UTF-8\";")]
    public void CharsetRuleChangesNothingInEitherMode(string css)
    {
        var expected = Writer.ToBytes(Document("p{color:navy}"));
        Assert.That(Writer.ToBytes(Document(css)), Is.EqualTo(expected));
        var (pdf, warnings) = NonStrict(Document(css));
        Assert.That(pdf, Is.EqualTo(expected));
        Assert.That(warnings.Items, Is.Empty);
    }

    // Class B in a style rule that selects no element: the rule cannot change the page, so non-strict mode
    // accepts it without a warning (a CSS framework is mostly such rules); strict mode validates every rule.
    [TestCase(".unused{filter:blur(1px)}", Description = "a class no element has")]
    [TestCase(".row{margin-left:-15px;margin-right:-15px}.col{filter:blur(1px);width:50%}", Description = "the rows and columns of a grid framework")]
    [TestCase(".unused{color:red;filter:blur(1px);font-size:30pt}", Description = "supported declarations next to it stay unapplied")]
    [TestCase("h1.unused,section>p{text-shadow:0 0 9pt #000}", Description = "no selector of the list matches")]
    [TestCase("@media print{.unused{filter:blur(1px)}}", Description = "inside a media rule that applies")]
    [TestCase(".lead:hover{filter:blur(2px)}", Description = "a state no printed element is in")]
    [TestCase(".lead::selection{filter:blur(1px)}", Description = "a pseudo-element that is never printed")]
    public void UnsupportedCssInARuleThatSelectsNoElementIsAcceptedInNonStrictModeOnly(string css)
    {
        var strict = Strict(Document(css));
        Assert.That(strict.Code, Is.AnyOf("FPDF1201", "FPDF1202"));
        var (pdf, warnings) = NonStrict(Document(css));
        Assert.That(warnings.Items, Is.Empty);
        Assert.That(pdf, Is.EqualTo(Writer.ToBytes(Document(""))));
    }

    // The same CSS fails as soon as its rule selects an element, with the error strict mode throws. A later
    // declaration that would win the cascade does not rescue it: the rule is refused, not the computed value.
    [TestCase("p{filter:blur(1px)}", Description = "a type selector")]
    [TestCase(".unused,.lead{filter:blur(1px)}", Description = "one selector of the list matches")]
    [TestCase(".panel p{margin-left:-15px}", Description = "a descendant selector")]
    [TestCase(".lead{color:navy;position:absolute}", Description = "after a supported declaration")]
    [TestCase(".lead{filter:blur(1px)}.lead{filter:none}", Description = "overridden later in the cascade")]
    [TestCase("p::before{content:\"x\";filter:blur(1px)}", Description = "a generated pseudo-element")]
    [TestCase("body{filter:blur(1px)}", Description = "the body")]
    public void UnsupportedCssInARuleThatSelectsAnElementFailsInBothModes(string css)
    {
        var strict = Strict(Document(css));
        var nonStrict = Assert.Throws<FactsPdfException>(() => NonStrict(Document(css)))!;
        Assert.That(nonStrict.Code, Is.EqualTo(strict.Code));
        Assert.That(nonStrict.Message, Is.EqualTo(strict.Message));
        Assert.That(nonStrict.SourceOffset, Is.EqualTo(strict.SourceOffset));
    }

    // The one exception: an element that display:none removes, and everything inside it, draws nothing, so such
    // a rule may select it (a toolbar of the on-screen page that the print styles hide). The page is the page
    // without that rule.
    [TestCase(".panel{position:sticky}.panel{display:none}", Description = "the hidden element itself")]
    [TestCase("@media print{.panel{display:none!important}}.panel{position:sticky;display:flex}", Description = "hidden for print only")]
    [TestCase(".lead{filter:blur(1px)}.panel{display:none}", Description = "a block inside the hidden element")]
    [TestCase(".lead::before{content:\"x\";filter:blur(1px)}.panel{display:none}", Description = "a pseudo-element inside it")]
    [TestCase(".panel::before{content:\"x\";filter:blur(1px)}.panel{display:none}", Description = "a pseudo-element of the hidden element")]
    public void UnsupportedCssOnAnElementThatDisplayNoneRemovesIsAcceptedInNonStrictModeOnly(string css)
    {
        Assert.That(Strict(Document(css)).Code, Is.AnyOf("FPDF1201", "FPDF1202"));
        var (pdf, _) = NonStrict(Document(css));
        Assert.That(pdf, Is.EqualTo(Writer.ToBytes(Document(".panel{display:none}"))));
    }

    [TestCase("<p>a <span class='gone'>b <b class='bad'>c</b></span> d</p>", "<p>a <span class='gone'></span> d</p>", Description = "inline text")]
    [TestCase("<table><tr class='gone'><td class='bad'>a</td></tr><tr><td>b</td></tr></table>", "<table><tr class='gone'><td>a</td></tr><tr><td>b</td></tr></table>",
        Description = "a cell of a hidden row")]
    [TestCase("<div class='gone'><span style='flex:1 1 auto;width:9pt'>a</span></div><p>b</p>", "<div class='gone'></div><p>b</p>",
        Description = "a declaration its element cannot take")]
    public void UnsupportedCssInsideAHiddenInlineOrTablePartIsAcceptedInNonStrictMode(string body, string same)
    {
        var (pdf, _) = NonStrict(Document(".gone{display:none}.bad{position:sticky}", body));
        Assert.That(pdf, Is.EqualTo(Writer.ToBytes(Document(".gone{display:none}", same))));
    }

    // The screen-only toolbar of an editable template: labels shown as inline-flex items and form
    // controls with their native look replaced, all inside an element the print style removes.
    [TestCase(".bar label{display:inline-flex}", "<label>Currency</label>", Description = "a label shown as inline-flex")]
    [TestCase(".bar{display:flex}.bar label{display:inline-flex}", "<label>Currency</label>", Description = "the same as a flex item")]
    [TestCase("select{appearance:none}", "<select><option>EUR</option></select>", Description = "a control without its native look")]
    public void ElementsInsideAHiddenElementAreNotBuiltInNonStrictMode(string css, string inside)
    {
        const string hide = "@media print{.bar{display:none!important}}";
        var (pdf, _) = NonStrict(Document(hide + css, $"<div class='bar'>{inside}</div><p>Thanks</p>"));
        Assert.That(pdf, Is.EqualTo(Writer.ToBytes(Document(hide, "<div class='bar'></div><p>Thanks</p>"))));
    }

    [Test]
    public void AuthorStylingOfAControlInsideAHiddenElementChangesNothing()
    {
        const string hide = "@media print{.bar{display:none!important}}";
        const string body = "<div class='bar'><input type='number' value='0'></div><p>Thanks</p>";
        var (pdf, _) = NonStrict(Document(hide + "input{padding:4px}", body));
        Assert.That(pdf, Is.EqualTo(NonStrict(Document(hide, body)).Pdf));
    }

    [Test]
    public void TheAcceptAttributeOfAFileInputChangesNothing()
    {
        const string body = "<p>Logo</p><input type='file' {0}hidden>";
        Assert.That(Writer.ToBytes(Document("", body.Replace("{0}", "accept='image/*' "))), Is.EqualTo(Writer.ToBytes(Document("", body.Replace("{0}", "")))));
    }

    // Hiding one element does not excuse the rule on another, and a rule that shows the element again fails.
    [TestCase(".panel{display:none}p{filter:blur(1px)}", Description = "a paragraph outside the hidden element")]
    [TestCase(".panel{position:sticky;display:none}.panel{display:block}", Description = "display:none loses the cascade")]
    public void UnsupportedCssOnAnElementThatIsStillDrawnFails(string css)
    {
        var strict = Strict(Document(css));
        Assert.That(Assert.Throws<FactsPdfException>(() => NonStrict(Document(css)))!.Message, Is.EqualTo(strict.Message));
    }

    // Every kind of element the reader styles is checked against such a rule, not only block boxes.
    [TestCase("td", "<table><tr><td>a</td></tr></table>")]
    [TestCase("tr", "<table><tr><td>a</td></tr></table>")]
    [TestCase("tbody", "<table><tbody><tr><td>a</td></tr></tbody></table>")]
    [TestCase("col", "<table><colgroup><col></colgroup><tr><td>a</td></tr></table>")]
    [TestCase("caption", "<table><caption>c</caption><tr><td>a</td></tr></table>")]
    [TestCase("span", "<p><span>a</span></p>")]
    [TestCase("li", "<ul><li>a</li></ul>")]
    [TestCase("br", "<p>a<br>b</p>")]
    [TestCase("input", "<p><input type=\"text\" value=\"a\"></p>")]
    [TestCase("option", "<p><select><option>a</option></select></p>")]
    [TestCase("circle", "<p><svg width=\"10\" height=\"10\" viewBox=\"0 0 10 10\"><circle cx=\"5\" cy=\"5\" r=\"4\"/></svg></p>")]
    [TestCase("div", "<div hidden><p>x</p></div><p>a</p>")]
    [TestCase("div", "<div></div><p>a</p>")]
    [TestCase("html", "<p>a</p>")]
    // A pseudo-element rule fails on its originating element, whether or not the pseudo-element is drawn.
    [TestCase("div::first-letter", "<div>abc abc</div>")]
    [TestCase("div::first-line", "<div>abc abc</div>")]
    [TestCase("p::first-letter", "<p>abc</p>")]
    [TestCase("td::first-letter", "<table><tr><td>abc</td></tr></table>")]
    [TestCase("li::marker", "<ul><li>a</li></ul>")]
    [TestCase("span::before", "<p><span>a</span></p>")]
    [TestCase("div::after", "<div></div><p>a</p>")]
    [TestCase("input::placeholder", "<p><input placeholder=\"x\"></p>")]
    public void ARuleWithUnsupportedCssFailsOnEveryKindOfElementItSelects(string type, string body)
    {
        var error = Assert.Throws<FactsPdfException>(() => NonStrict(Document(type + "{filter:blur(1px)}", body)))!;
        Assert.That(error.Message, Does.Contain("filter supports only none"));
    }

    [TestCase("--strict=true")]
    [TestCase("--strict", "true")]
    public void CliStrictTrueIsTheDefault(params string[] option)
    {
        var html = "<p style='colr:red'>x</p>";
        var (defaultExit, defaultLines, _) = Cli(html);
        var (exit, lines, output) = Cli(html, option);
        Assert.That(exit, Is.EqualTo(3));
        Assert.That(defaultExit, Is.EqualTo(3));
        Assert.That(lines, Is.EqualTo(defaultLines));
        Assert.That(output, Is.Empty);
    }

    [TestCase("--strict", "maybe")]
    [TestCase("--strict=")]
    [TestCase("--strict")]
    [TestCase("--strict=false", "--strict=false")]
    public void CliRejectsOtherStrictValues(params string[] option)
    {
        var (exit, lines, _) = Cli("<p>x</p>", option);
        Assert.That(exit, Is.EqualTo(2));
        Assert.That(lines, Has.Some.Contains("Usage:"));
    }

    // calc(-1 * var(--gutter)) with a unitless zero gutter is a number where a length is needed. The
    // value is valid until the variable is read, so a browser unsets the declaration then.
    [Test]
    public void MathOfTheWrongTypeAfterSubstitutionUnsetsTheDeclarationInNonStrictModeOnly()
    {
        static string Page(string margin) => "<!doctype html><html><head><style>.row{--gutter:0;" + margin + "}</style></head><body><div class='row'><p>A</p></div></body></html>";
        var html = Page("margin-top:calc(-1 * var(--gutter))");
        Assert.That(Assert.Throws<FactsPdfException>(() => FactsPDF.Pdf.Write().ToBytes(html))!.Code, Is.EqualTo("FPDF1202"));
        PdfWarnings? warnings = null;
        var pdf = FactsPDF.Pdf.Write().WithStrict(false).WithWarnings(w => warnings = w).ToBytes(html);
        Assert.That(pdf, Is.EqualTo(FactsPDF.Pdf.Write().ToBytes(Page(""))));
        Assert.That(warnings!.Items.Single().Code, Is.EqualTo("FPDF1202"));
    }
}
