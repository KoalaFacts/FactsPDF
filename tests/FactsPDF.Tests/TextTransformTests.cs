using System.Text;
using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// text-transform case changes (Chrome's ICU full case mappings for uppercase and lowercase, simple
/// titlecase at UAX #29 word starts for capitalize, Turkic/Lithuanian/Greek language rules) must reach
/// glyph lookup, PDF paint and pagination.
/// </summary>
[TestFixture]
public sealed class TextTransformTests
{
    private static readonly PdfOptions Page = new() { Tagged = false, PageWidth = 180, PageHeight = 240, Margin = 20 };

    // The narrow pages and single-run assertions below are sized without the default 8px body margin.
    private const string NoBodyMargin = "<style>html,body{margin:0}</style>";

    private static List<LayoutPage> Layout(string html, PdfOptions? options = null)
    {
        var o = options ?? Page;
        return TextLayout.Layout(HtmlDocumentReader.ReadTree(html, o, default), o, default);
    }

    private static byte[] Pdf(string html, PdfOptions? options = null)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(html, output, options ?? Page);
        return output.ToArray();
    }

    private static void Reject(string html, string code, PdfOptions? options = null)
    {
        using var output = new MemoryStream();
        output.Write("existing-report"u8);
        output.Position = 4;
        var exception = Assert.Throws<FactsPdfException>(
            () => PdfConverter.Convert(html, output, options ?? Page));
        Assert.That(exception!.Code, Is.EqualTo(code));
        Assert.That(output.ToArray(), Is.EqualTo("existing-report"u8.ToArray()));
        Assert.That(output.Position, Is.EqualTo(4));
    }

    [Test]
    public void NoneAndUnstyledOutputRemainByteIdentical()
    {
        const string sample = "Invoice <span>ref ab-1042</span>";
        Assert.That(Pdf("<p style='text-transform:none'>" + sample + "</p>"),
            Is.EqualTo(Pdf("<p>" + sample + "</p>")));
    }

    [Test]
    public void UpperAndLowerCaseUseTheActualPdfGlyphs()
    {
        const string label = "Invoice ref ab-1042";
        Assert.That(Pdf("<p style='text-transform:uppercase'>" + label + "</p>"),
            Is.EqualTo(Pdf("<p>INVOICE REF AB-1042</p>")));
        Assert.That(Pdf("<h2 style='font-weight:normal;text-transform:lowercase'>INVOICE REF AB-1042</h2>"),
            Is.EqualTo(Pdf("<h2 style='font-weight:normal'>invoice ref ab-1042</h2>")));
        Assert.That(Layout(NoBodyMargin + "<p style='text-transform:uppercase'>" + label + "</p>")
            .Single().Runs.Single().Text, Is.EqualTo("INVOICE REF AB-1042"));
    }

    [Test]
    public void CascadeImportantInheritInitialUnsetAndInlineResetControlRuns()
    {
        const string html = "<style>div{text-transform:uppercase}p{text-transform:lowercase}" +
            ".label{text-transform:uppercase!important}.reset{text-transform:initial!important}" +
            ".unset{text-transform:unset!important}</style>" +
            "<div><p class='label'>ab<span style='text-transform:none'>Cd</span>ef</p>" +
            "<p class='reset'>Mixed</p><p class='unset'>Mixed</p></div>";
        var paragraphs = HtmlDocumentReader.Read(html, Page, default);
        Assert.That(paragraphs.Select(p => p.Style.Transform),
            Is.EqualTo(new[] { TextTransform.Uppercase, TextTransform.None, TextTransform.Uppercase }));
        Assert.That(Layout(html).SelectMany(p => p.Runs).Select(r => r.Text),
            Is.EqualTo(new[] { "AB", "Cd", "EF", "Mixed", "MIXED" }));
        Assert.That(Pdf(html), Is.Not.Empty);
        Assert.That(Pdf("<div style='text-transform:uppercase'><p style='text-transform:inherit'>ab</p></div>"),
            Is.EqualTo(Pdf("<p>AB</p>")));
    }

    [Test]
    public void ActualWrapAndPagePositionsRetainTransformedTextWithoutClipping()
    {
        var narrow = Page with { PageWidth = 102, PageHeight = 86, Margin = 20 };
        const string report = "item paid item due item sent item closed";
        var changed = Layout("<p style='text-transform:uppercase'>" + report + "</p>", narrow);
        var projected = Layout("<p>ITEM PAID ITEM DUE ITEM SENT ITEM CLOSED</p>", narrow);
        Assert.That(changed.Count, Is.GreaterThan(1));
        Assert.That(changed.SelectMany(p => p.Runs).Select(r => (r.Text, r.X, r.Baseline, r.Width)),
            Is.EqualTo(projected.SelectMany(p => p.Runs).Select(r => (r.Text, r.X, r.Baseline, r.Width))));
        Assert.That(Pdf("<p style='text-transform:uppercase'>" + report + "</p>", narrow),
            Is.EqualTo(Pdf("<p>ITEM PAID ITEM DUE ITEM SENT ITEM CLOSED</p>", narrow)));
    }

    [Test]
    public void CjkCaselessCharactersStayIntactWhileLatinGlyphsChangeInTrueType()
    {
        var options = Page with { Fonts = [PdfFont.FromBytes(FontFixture.Create())] };
        const string transformed = "<p style='text-transform:uppercase'>中文ab</p>";
        const string projected = "<p>中文AB</p>";
        Assert.That(Pdf(transformed, options), Is.EqualTo(Pdf(projected, options)));
        Assert.That(Layout(transformed, options).Single().Runs.Single().Text, Is.EqualTo("中文AB"));
        Assert.That(Encoding.Latin1.GetString(Pdf(transformed, options)), Does.Contain("/FontFile2"));
    }

    // Roman numerals (LetterNumber) and circled letters (OtherSymbol) have case mappings too.
    [TestCase("\u2170", "\u2160")]
    [TestCase("\u24d0", "\u24b6")]
    public void OtherUnicodeCasedSymbolsMapToTheirCapitals(string input, string capital)
    {
        var options = Page with { Fonts = [PdfFont.FromBytes(FontFixture.Create(unicodeCaseSymbols: true))] };
        Assert.That(Pdf("<p style='text-transform:uppercase'>" + input + "</p>", options),
            Is.EqualTo(Pdf("<p>" + capital + "</p>", options)));
        Assert.That(Pdf("<p style='text-transform:lowercase'>" + capital + "</p>", options),
            Is.EqualTo(Pdf("<p>" + input + "</p>", options)));
    }

    [Test]
    public void CaseChangeSelectsActualGlyphInsteadOfCheckingOnlyTheInputCodepoint()
    {
        var options = Page with { Fonts = [PdfFont.FromBytes(FontFixture.Create())] };
        // The fixture contains capital A but deliberately lacks lowercase a.
        Reject("<p style='text-transform:lowercase'>A</p>", "FPDF1504", options);
    }

    [Test]
    public void CapitalizePaintsFirstAsciiWordLetterAcrossStyledSpanBoundaries()
    {
        const string input = "<p style='text-transform:capitalize'>wo<span style='color:#23446b'>rk</span> order: fuel-check 12ab rEVIEWed " +
            "<span style='text-transform:none'>Acme PTY Ltd</span> after<br>next line</p>";
        const string oracle = "<p style='text-transform:capitalize'>Wo<span style='color:#23446b'>rk</span> Order: Fuel-Check 12ab REVIEWed " +
            "<span style='text-transform:none'>Acme PTY Ltd</span> After<br>Next Line</p>";
        Assert.That(Pdf(input), Is.EqualTo(Pdf(oracle)));
        Assert.That(Layout(input).SelectMany(page => page.Runs).Select(run => run.Text).ToArray(),
            Is.EqualTo(Layout(oracle).SelectMany(page => page.Runs).Select(run => run.Text).ToArray()));
    }

    [Test]
    public void CapitalizePreservesWordStateAcrossUntransformedInlineFragments()
    {
        const string transformed = "<p style='text-transform:capitalize'>wo<span style='text-transform:none'>rk</span>order</p>";
        const string oracle = "<p style='text-transform:capitalize'>Wo<span style='text-transform:none'>rk</span>order</p>";
        Assert.That(Pdf(transformed), Is.EqualTo(Pdf(oracle)));
        // An oracle that runs the same transformation cannot alone prove
        // word-state preservation: assert the actual emitted glyph runs.
        Assert.That(Layout(transformed).Single().Runs.Select(run => run.Text),
            Is.EqualTo(new[] { "Wo", "rk", "order" }));
    }

    [Test]
    public void CapitalizePrecedesTrueTypeGlyphResolution()
    {
        var options = Page with { Fonts = [PdfFont.FromBytes(FontFixture.Create())] };
        // The synthetic font contains A and lowercase i, but no a or capital I.
        Assert.That(Pdf("<p style='text-transform:capitalize'>a</p>", options),
            Is.EqualTo(Pdf("<p>A</p>", options)));
        Reject("<p style='text-transform:capitalize'>i</p>", "FPDF1504", options);
    }

    [Test]
    public void CapitalizeAffectsActualWrapAndPageFragments()
    {
        var narrow = Page with { PageWidth = 110, PageHeight = 90, Margin = 18 };
        var source = NoBodyMargin + string.Concat(Enumerable.Range(1, 42).Select(i =>
            $"<p style='text-transform:capitalize'>inspection task {i}: asset-a{i}</p>"));
        var oracle = NoBodyMargin + string.Concat(Enumerable.Range(1, 42).Select(i =>
            $"<p>Inspection Task {i}: Asset-A{i}</p>"));
        Assert.That(Layout(source, narrow).Count, Is.GreaterThan(1));
        Assert.That(Pdf(source, narrow), Is.EqualTo(Pdf(oracle, narrow)));
    }

    [TestCase("full-width")]
    [TestCase("uppercase lowercase")]
    [TestCase("auto")]
    [TestCase("none !oops")]
    public void UnsupportedValuesDoNotOverwriteAnExistingPdf(string value)
        => Reject("<p style='text-transform:" + value + "'>Invoice</p>", "FPDF1202");

    [Test]
    public void UnmatchedUnsupportedValueIsNotSilentlyIgnored()
        => Reject("<style>.missing{text-transform:full-width}</style><p>Invoice</p>", "FPDF1202");

    // A font with the Latin, Greek and Cyrillic letters the cases below read and print.
    private static readonly PdfOptions Cased = Page with
    {
        Fonts = [PdfFont.FromBytes(FontFixture.Create(extraScalars:
            [.. Enumerable.Range('a', 26), .. Enumerable.Range('A', 26), .. Enumerable.Range(0xC0, 0x250 - 0xC0),
             .. Enumerable.Range(0x370, 0x400 - 0x370), .. Enumerable.Range(0x400, 0x460 - 0x400), .. Enumerable.Range(0x1F00, 0x100),
             '\'', '_', '.', '-', 0x02BC, 0x2019, 0x3041, 0x30A2]))]
    };

    private static string[] Texts(string html) => [.. Layout(NoBodyMargin + html, Cased).SelectMany(p => p.Runs).Select(r => r.Text)];

    private static void PrintsAs(string transformed, string literal)
    {
        Assert.That(Texts(transformed), Is.EqualTo(Texts(literal)), transformed);
        Assert.That(Pdf(transformed, Cased), Is.EqualTo(Pdf(literal, Cased)), transformed);
    }

    // ICU's full uppercase mapping: SpecialCasing expansions change the glyph count, so wrapping,
    // the PDF text and the searchable text all see the expanded letters.
    [TestCase("stra\u00dfe", "STRASSE")]
    [TestCase("caf\u00e9", "CAF\u00c9")]
    [TestCase("\u0149", "\u02bcN")]
    [TestCase("\u01c6\u01c5", "\u01c4\u01c4")]
    [TestCase("\u0131\u017f", "IS")]
    [TestCase("\u1f80\u1fb3", "\u1f08\u0399\u0391\u0399")]
    [TestCase("\u0430\u0431\u0432", "\u0410\u0411\u0412")]
    public void UppercaseUsesTheFullUnicodeMapping(string input, string expected)
        => PrintsAs("<p style='text-transform:uppercase'>" + input + "</p>", "<p>" + expected + "</p>");

    // The ligatures themselves are outside the simple text subset, but their uppercase is plain ASCII.
    [Test]
    public void UppercaseExpandsLigatures()
        => PrintsAs("<p style='text-transform:uppercase'>\ufb01\ufb00</p>", "<p>FIFF</p>");

    // Greek capital sigma lowercases to the final form at the end of a word (Final_Sigma): a cased
    // letter before it and no cased letter after it, case-ignorable characters skipped.
    [TestCase("\u039f\u0394\u039f\u03a3", "\u03bf\u03b4\u03bf\u03c2")]
    [TestCase("\u039f\u03a3 \u039f", "\u03bf\u03c2 \u03bf")]
    [TestCase("\u03a3\u0391", "\u03c3\u03b1")]
    [TestCase("\u03a3", "\u03c3")]
    [TestCase("\u0391\u03a3'\u0391", "\u03b1\u03c3'\u03b1")]
    [TestCase("\u0391\u03a3.", "\u03b1\u03c2.")]
    [TestCase("CAF\u00c9 \u1e9e", "caf\u00e9 \u00df")]
    public void LowercaseUsesTheFullUnicodeMappingWithFinalSigma(string input, string expected)
        => PrintsAs("<p style='text-transform:lowercase'>" + input + "</p>", "<p>" + expected + "</p>");

    // capitalize titlecases (simple mapping) the first letter of each UAX #29 word and nothing else:
    // apostrophes and periods between letters and underscores join words; the sharp s keeps its form; DŽ
    // takes its titlecase Dž; Hiragana is not a letter, so a Latin word right after it starts a word.
    [TestCase("don't stop", "Don't Stop")]
    [TestCase("l\u2019\u00e9t\u00e9", "L\u2019\u00e9t\u00e9")]
    [TestCase("e.g. foo_bar", "E.g. Foo_bar")]
    [TestCase("\u00dfa \u01c6emal", "\u00dfa \u01c5emal")]
    [TestCase("\u00e9cole \u03b1\u03b2 \u0431\u0432", "\u00c9cole \u0391\u03b2 \u0411\u0432")]
    [TestCase("\u3041ab \u30a2ab", "\u3041Ab \u30a2Ab")]
    [TestCase("'quoted' -dash", "'Quoted' -Dash")]
    public void CapitalizeTitlecasesTheFirstLetterOfEachWord(string input, string expected)
        => PrintsAs("<p style='text-transform:capitalize'>" + input + "</p>", "<p>" + expected + "</p>");

    // Turkic languages map i to dotted capital İ and I to dotless ı; other languages, and Turkish
    // capitalize (Blink titlecases without the language), keep the root mapping.
    [TestCase("tr", "uppercase", "i\u0131", "\u0130I")]
    [TestCase("az-Latn", "uppercase", "i", "\u0130")]
    [TestCase("TR-tr", "lowercase", "I\u0130", "\u0131i")]
    [TestCase("en", "uppercase", "i", "I")]
    [TestCase("tr", "capitalize", "istanbul", "Istanbul")]
    [TestCase("trk", "uppercase", "i", "I")]
    public void TurkicLanguagesUseTheDottedAndDotlessI(string lang, string transform, string input, string expected)
        => PrintsAs($"<p lang='{lang}' style='text-transform:{transform}'>{input}</p>", "<p>" + expected + "</p>");

    [Test]
    public void TheNearestLangDecidesTheCaseRules()
    {
        PrintsAs("<div lang='tr'><p style='text-transform:uppercase'>i<span lang='en'>i</span></p></div>",
            "<div lang='tr'><p>\u0130<span lang='en'>I</span></p></div>");
        // A user-agent-only sibling with another lang does not reuse the first sibling's rules.
        PrintsAs("<p style='text-transform:uppercase'><b lang='tr'>i</b><b>i</b></p>",
            "<p><b>\u0130</b><b>I</b></p>");
    }

    // Mappings Chrome prints with a combining mark (which needs mark positioning) and Greek-language
    // uppercasing (which drops accents) fail instead of printing different text.
    [TestCase("", "uppercase", "\u01f0")]
    [TestCase("", "uppercase", "\u0390")]
    [TestCase("", "lowercase", "\u0130")]
    [TestCase("lt", "lowercase", "\u00cc")]
    [TestCase("el", "uppercase", "\u03ac")]
    [TestCase("el-GR", "uppercase", "\u1f00")]
    public void MappingsBeyondTheSimpleTextSubsetFailExplicitly(string lang, string transform, string input)
        => Reject($"<p lang='{lang}' style='text-transform:{transform}'>{input}</p>", "FPDF1305", Cased);

    // Over-correction guards: the same letters without the language rule print as the root mapping.
    [TestCase("", "lowercase", "\u00cc", "\u00ec")]
    [TestCase("", "uppercase", "\u03ac", "\u0386")]
    [TestCase("el", "lowercase", "\u0386", "\u03ac")]
    [TestCase("el", "capitalize", "\u03ac", "\u0386")]
    public void TheLanguageRulesApplyOnlyWhereTheyDiffer(string lang, string transform, string input, string expected)
        => PrintsAs($"<p lang='{lang}' style='text-transform:{transform}'>{input}</p>", "<p>" + expected + "</p>");
}
