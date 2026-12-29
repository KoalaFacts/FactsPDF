using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// CSS font-family against caller-registered families: name matching (ASCII case-insensitive,
/// quoted or not), generic family mapping, the CSS Fonts 4 matching order for stretch, style and
/// weight, the explicit default chains as the final fallback, and Chrome's synthesized bold and
/// italic wherever the matched face lacks them (unless font-synthesis forbids it).
/// </summary>
[TestFixture]
public sealed class FontFamilyMatchingTests
{
    private const string Neutral = "<style>body{margin:0}p{margin:0}</style>";

    internal static PdfFont Face(int advance, int weight = 400, bool italic = false, int widthClass = 5, string? family = null, bool latinOnly = false)
    {
        var bytes = FontFixture.Create(family: family, latinOnly: latinOnly);
        FontFixture.U16(bytes, FontFixture.Table(bytes, "hmtx") + 8, advance);
        var os2 = FontFixture.Table(bytes, "OS/2");
        FontFixture.U16(bytes, os2 + 4, weight);
        FontFixture.U16(bytes, os2 + 6, widthClass);
        FontFixture.U16(bytes, os2 + 62, italic ? 1 : 0);
        return PdfFont.FromBytes(bytes);
    }

    private static readonly PdfFont Regular = Face(200), Bold = Face(250, 700), Italic = Face(260, italic: true);
    private static readonly PdfFont Brand = Face(400), BrandBold = Face(700, 700), BrandItalic = Face(600, italic: true);

    private static PdfWriter Writer(Action<PdfFontSetup>? more = null) => Pdf.Write().WithFonts(f =>
    {
        f.Regular(Regular).Bold(Bold).Italic(Italic).Family("Report Sans", Brand, BrandBold, BrandItalic);
        more?.Invoke(f);
    });

    internal static List<PlacedText> Runs(PdfWriter writer, string html)
    {
        var options = FontRoles.Snapshot(writer.Options);
        return TextLayout.Layout(HtmlDocumentReader.ReadTree(Neutral + html, options, default), options, default)[0].Runs;
    }

    private static PdfFont[] Fonts(PdfWriter writer, string html) => [.. Runs(writer, html).Select(r => r.Font!)];

    internal static FactsPdfException Fails(PdfWriter writer, string html, string code)
    {
        var error = Assert.Throws<FactsPdfException>(() => writer.ToBytes(html))!;
        Assert.That(error.Code, Is.EqualTo(code), error.Message);
        return error;
    }

    [Test]
    public void ARegisteredFamilyIsSelectedByNameCaseInsensitively()
        => Assert.That(Fonts(Writer(), "<p>A<span style=\"font-family:'report sans'\">A</span><span style='font-family:Report   SANS'>A</span>"
            + "<span style='font-family:Unknown'>A</span></p>"), Is.EqualTo(new[] { Regular, Brand, Regular }),
            "the two spans in the same face paint alike, so they are one run");

    // Chrome skips a family that is not installed, but always resolves a generic family: the
    // explicit default chain stands in for an unmapped one, so later entries are never reached.
    [TestCase("Missing, 'Report Sans'", "brand")]
    [TestCase("monospace, 'Report Sans'", "default")]
    [TestCase("'monospace', 'Report Sans'", "brand")]
    [TestCase("serif", "default")]
    public void UnknownFamiliesAreSkippedButAnUnmappedGenericEndsTheList(string families, string expected)
        => Assert.That(Fonts(Writer(), $"<p style=\"font-family:{families}\">A</p>")[0], Is.SameAs(expected == "brand" ? Brand : Regular));

    [Test]
    public void GenericFamiliesMapToRegisteredFamilies()
    {
        var writer = Writer(f => f.Generic("sans-serif", "Report Sans"));
        Assert.That(Fonts(writer, "<p style='font-family:sans-serif'>A<span style='font-family:serif'>A</span></p>"),
            Is.EqualTo(new[] { Brand, Regular }));
    }

    [TestCase(100, 300)]
    [TestCase(350, 300)]
    [TestCase(400, 400)]
    [TestCase(450, 400)]
    [TestCase(500, 400)]
    [TestCase(550, 700)]
    [TestCase(600, 700)]
    [TestCase(800, 900)]
    [TestCase(1000, 900)]
    public void WeightMatchingFollowsTheCssFontsOrder(int weight, int advance)
    {
        var writer = Pdf.Write().WithFonts(f => f.Regular(Regular)
            .Family("Weights", Face(300, 300), Face(400, 400), Face(700, 700), Face(900, 900)));
        Assert.That(Fonts(writer, $"<p style='font-family:Weights;font-weight:{weight}'>A</p>")[0].Width1000(2), Is.EqualTo(advance));
    }

    [Test]
    public void AFamilyWithoutABoldFaceIsSynthesizedAndARealBoldFaceWins()
    {
        // Only the regular face: Chrome fakes bold from it (and so does FactsPDF), not from the default bold chain.
        var writer = Pdf.Write().WithFonts(f => f.Regular(Regular).Bold(Bold).Family("Plain", Brand));
        foreach (var html in new[] { "<p style='font-family:Plain'><b>A</b></p>", "<h1 style='font-family:Plain'>A</h1>",
                     "<p style='font-family:Plain;font-weight:600'>A</p>" })
        {
            var font = Fonts(writer, html)[0];
            Assert.That((font.Program, font.SyntheticBold, font.SyntheticItalic), Is.EqualTo((Brand, true, false)), html);
        }
        // Boundary: a slightly heavier request is drawn with the regular face, as Chrome draws it.
        Assert.That(Fonts(writer, "<p style='font-family:Plain;font-weight:500'>A</p>")[0], Is.SameAs(Brand));
        // Over-correction guard: with a real bold face registered, it is used and nothing is synthesized.
        Assert.That(Fonts(Writer(), "<p style=\"font-family:'Report Sans'\"><b>A</b></p>")[0], Is.SameAs(BrandBold));
        // font-synthesis:none prints the regular face as it is.
        Assert.That(Fonts(writer, "<p style='font-family:Plain;font-synthesis:none'><b>A</b></p>")[0], Is.SameAs(Brand));
        Assert.That(Fonts(writer, "<p style='font-family:Plain;font-synthesis:style'><b>A</b></p>")[0], Is.SameAs(Brand));
    }

    [Test]
    public void ItalicAndObliqueUseTheItalicFaceAndAnUprightFamilyIsSlanted()
    {
        Assert.That(Fonts(Writer(), "<p style=\"font-family:'Report Sans'\"><i>A</i><span style='font-style:oblique'>A</span>"
            + "<span style='font-style:oblique 20deg'>A</span><span style='font-style:oblique 0deg'>A</span></p>"),
            Is.EqualTo(new[] { BrandItalic, Brand }), "the three italic spans are one run in the italic face");
        var upright = Pdf.Write().WithFonts(f => f.Regular(Regular).Italic(Italic).Family("Plain", Brand));
        var slanted = Fonts(upright, "<p style='font-family:Plain'><em>A</em></p>")[0];
        Assert.That((slanted.Program, slanted.SyntheticBold, slanted.SyntheticItalic), Is.EqualTo((Brand, false, true)));
        Assert.That(Fonts(upright, "<p style='font-family:Plain;font-synthesis-style:none'><em>A</em></p>")[0], Is.SameAs(Brand));
    }

    // Stretch narrows first: a condensed bold face wins a condensed request even at weight 400
    // (drawn as it is, since it is heavier rather than lighter than requested).
    [TestCase("condensed", 700)]
    [TestCase("80%", 700)]
    [TestCase("normal", 400)]
    [TestCase("semi-expanded", 400)]
    public void StretchNarrowsBeforeStyleAndWeight(string stretch, int advance)
    {
        var writer = Pdf.Write().WithFonts(f => f.Regular(Regular).Family("Widths", Face(400), Face(700, 700, widthClass: 3)));
        Assert.That(Fonts(writer, $"<p style='font-family:Widths;font-stretch:{stretch}'>A</p>")[0].Width1000(2), Is.EqualTo(advance));
    }

    [Test]
    public void TheDefaultChainStillDrawsCharactersTheFamilyLacks()
    {
        var latin = Face(400, latinOnly: true);
        var writer = Pdf.Write().WithFonts(f => f.Regular(Regular).Family("Latin", latin));
        Assert.That(Fonts(writer, "<p style='font-family:Latin'>A中</p>"), Is.EqualTo(new[] { latin, Regular }));
    }

    [Test]
    public void FacesRegisterUnderTheirNameTableFamily()
    {
        var named = Face(400, family: "Fixture Sans");
        Assert.That(named.FamilyName, Is.EqualTo("Fixture Sans"));
        var writer = Pdf.Write().WithFonts(f => f.Regular(Regular).Faces(named));
        Assert.That(Fonts(writer, "<p style='font-family:\"FIXTURE sans\"'>A</p>")[0], Is.SameAs(named));
    }

    [Test]
    public void RegistrationIsValidated()
    {
        Assert.Throws<ArgumentException>(() => Pdf.Write().WithFonts(f => f.Generic("handwriting", "x")));
        Assert.Throws<ArgumentException>(() => Pdf.Write().WithFonts(f => f.Family("serif", Brand)));
        var unmapped = Pdf.Write().WithFonts(f => f.Regular(Regular).Generic("monospace", "Nowhere"));
        Assert.Throws<ArgumentException>(() => unmapped.ToBytes("<p>A</p>"));
        Assert.Throws<ArgumentException>(() => Pdf.Write().WithFontResource("has space", Brand));
    }

    [Test]
    public void UnregisteredFamilyListsKeepTheExactPage()
    {
        var writer = Pdf.Write().WithFonts(f => f.Regular(Regular));
        const string body = "<p>AB <code>W</code></p><pre>A</pre>"; // the fixture font's glyphs
        Assert.That(writer.ToBytes("<style>body{font-family:'Helvetica Neue',Arial,sans-serif;font-stretch:condensed}</style>" + body),
            Is.EqualTo(writer.ToBytes(body)));
    }

    private static PdfWriter MonospaceWriter(Action<PdfFontSetup>? more = null)
        => Writer(f => { f.Family("Mono", MonoFace).Generic("monospace", "Mono"); more?.Invoke(f); });
    private static readonly PdfFont MonoFace = Face(500);

    // Chrome keeps a 13px default for text whose family list is exactly the generic monospace (the
    // user-agent pre, code, kbd and samp): a keyword size comes from the 13px row of Blink's keyword
    // table (13px medium, 14px large, 18px x-large), and a size without a keyword is scaled by 13/16
    // when the family becomes monospace and by 16/13 when it stops being monospace. An absolute
    // length never changes, and monospace, monospace is not the lone generic.
    [TestCase("<p><code>A</code></p>", 9.75)]
    [TestCase("<p style='font-size:large'><code>A</code></p>", 10.5)]
    [TestCase("<p><code style='font-size:x-large'>A</code></p>", 13.5)]
    [TestCase("<p><code style='font-size:xxx-large'>A</code></p>", 27)]
    [TestCase("<p><code style='font-size:small'>A</code></p>", 9)]
    [TestCase("<p style='font-size:2em'><code>A</code></p>", 19.5)]
    [TestCase("<p><code style='font-size:150%'>A</code></p>", 14.625)]
    [TestCase("<p><code style='font-size:smaller'>A</code></p>", 8.125)]
    [TestCase("<p><code style='font-size:1rem'>A</code></p>", 9.75)]
    [TestCase("<pre>A</pre>", 9.75)]
    [TestCase("<pre><span style='font-size:large'>A</span></pre>", 10.5)]
    [TestCase("<p><kbd>A</kbd></p>", 9.75)]
    [TestCase("<p><samp>A</samp></p>", 9.75)]
    [TestCase("<p style='font-family:monospace'>A</p>", 9.75)]
    public void AMappedMonospaceAloneTakesChromesThirteenPixelDefault(string html, double points)
        => Assert.That(Runs(MonospaceWriter(), html)[0].Style.FontSize, Is.EqualTo(points).Within(1e-9));

    // Over-correction guards: absolute sizes and lists that are not exactly monospace keep their size.
    [TestCase("<p style='font-size:12pt'><code>A</code></p>", 12)]
    [TestCase("<p><code style='font-size:20px'>A</code></p>", 15)]
    [TestCase("<p style='font-size:20px'><code style='font-size:1em'>A</code></p>", 15)]
    [TestCase("<style>code{font-family:monospace,monospace}</style><p><code>A</code></p>", 12)]
    [TestCase("<p style='font-size:large'><span style=\"font-family:'Report Sans'\">A</span></p>", 13.5)]
    public void AbsoluteSizesAndOtherListsKeepTheProportionalSize(string html, double points)
        => Assert.That(Runs(MonospaceWriter(), html)[0].Style.FontSize, Is.EqualTo(points).Within(1e-9));

    // Leaving monospace undoes the rule: a keyword is looked up in the 16px row again, a size
    // without a keyword is scaled back by 16/13.
    [TestCase("<pre><span style=\"font-family:'Report Sans'\">A</span></pre>", 12)]
    [TestCase("<pre style='font-size:x-large'><span style=\"font-family:'Report Sans'\">A</span></pre>", 18)]
    [TestCase("<pre style='font-size:2em'><span style=\"font-family:'Report Sans'\">A</span></pre>", 24)]
    [TestCase("<pre><span style='font-family:Unknown'>A</span></pre>", 12)]
    public void LeavingMonospaceRestoresTheProportionalSize(string html, double points)
        => Assert.That(Runs(MonospaceWriter(), html)[0].Style.FontSize, Is.EqualTo(points).Within(1e-9));

    [Test]
    public void TheMonospaceSizeDrivesLengthsInEmAndTheLineHeight()
    {
        // 13px code text: a 2em line height is 26px (19.5pt), not 32px.
        var runs = Runs(MonospaceWriter(), "<p><code style='line-height:2em'>A</code></p>");
        Assert.That(runs[0].Style.FontSize, Is.EqualTo(9.75));
        Assert.That(runs[0].Style.AbsoluteLineHeight, Is.EqualTo(19.5).Within(1e-9));
    }

    [Test]
    public void TheMonospaceRuleNeedsChromesDefaultBaseSize()
    {
        // Chrome's 13px table is defined against its 16px medium; another configured base size fails
        // where the rule would change the size, and absolute sizes are still accepted.
        var writer = MonospaceWriter(f => f.Size(10));
        Fails(writer, "<p><code>A</code></p>", "FPDF1202");
        Assert.That(Runs(writer, "<p><code style='font-size:9pt'>A</code></p>")[0].Style.FontSize, Is.EqualTo(9));
        Assert.That(Runs(writer, "<style>code{font-family:monospace,monospace}</style><p><code>A</code></p>")[0].Style.FontSize, Is.EqualTo(10));
    }

    [Test]
    public void AnUnmappedMonospaceTakesChromesMonospaceSize()
    {
        // Unmapped, monospace draws from the default chain at Chrome's 13px monospace size (9.75pt), as
        // Chrome prints code with its own monospace face.
        var runs = Runs(Pdf.Write().WithFonts(f => f.Regular(Regular)), "<p><code>A</code></p>");
        Assert.That(runs[0].Font, Is.SameAs(Regular));
        Assert.That(runs[0].Style.FontSize, Is.EqualTo(9.75));
    }

    [Test]
    public void PageMarginBoxesTakeTheirFamilyFromTheBoxThePageOrTheHtmlElement()
    {
        Assert.That(BoxFamily("html{font-family:'Report Sans'}@page{@top-center{content:'A'}}"), Does.Contain("Report Sans"));
        Assert.That(BoxFamily("@page{font-family:'Report Sans';@top-center{content:'A'}}"), Does.Contain("Report Sans"));
        Assert.That(BoxFamily("@page{@top-center{content:'A';font:12pt 'Report Sans'}}"), Does.Contain("Report Sans"));
        Assert.That(BoxFamily("html{font-family:'Report Sans'}@page{@top-center{content:'A';font-family:Unknown}}"), Is.Empty);

        static string BoxFamily(string css)
        {
            var options = FontRoles.Snapshot(Writer().Options);
            var document = HtmlDocumentReader.ReadTree("<style>" + css + "</style><p>A</p>", options, default);
            var families = document.PageRules!.Apply(options, document.RootStyle).PageFurniture!.Default.HeaderCenter!.Style!.Families;
            return families is { IsEmpty: false } ? families.Names : "";
        }
    }

    // font-weight is any number from 1 to 1000; the default chains are bold above 500. bolder and
    // lighter follow the CSS Fonts 4 table, so lighter than 900 is 700 (still bold).
    [TestCase("450", "normal")]
    [TestCase("500.5", "bold")]
    [TestCase("550", "bold")]
    [TestCase("1", "normal")]
    [TestCase("1000", "bold")]
    public void NumericWeightsSelectTheDefaultChainsByMatching(string weight, string role)
        => Assert.That(Fonts(Writer(), $"<p style='font-weight:{weight}'>A</p>")[0], Is.SameAs(role == "bold" ? Bold : Regular));

    [TestCase("900", "lighter", "bold")]
    [TestCase("700", "lighter", "normal")]
    [TestCase("300", "bolder", "normal")]
    [TestCase("400", "bolder", "bold")]
    public void RelativeWeightsFollowTheCssFontsTable(string parent, string relative, string role)
        => Assert.That(Fonts(Writer(), $"<p style='font-weight:{parent}'><span style='font-weight:{relative}'>A</span></p>")[0],
            Is.SameAs(role == "bold" ? Bold : Regular));

    [TestCase("font-weight:0")]
    [TestCase("font-weight:1001")]
    [TestCase("font-style:oblique -10deg")]
    [TestCase("font-style:oblique 91deg")]
    [TestCase("font-stretch:-5%")]
    [TestCase("font-stretch:wide")]
    public void OutOfRangeAndBackslantValuesFail(string css) => Fails(Writer(), $"<p style='{css}'>A</p>", "FPDF1202");

    [Test]
    public void UpToSixtyFourRegisteredFacesAreAcceptedAndSixtyFifthThrows()
    {
        var sixtyFour = Pdf.Write().WithFonts(f =>
        {
            f.Regular(Regular);
            for (var i = 0; i < 16; i++) f.Family($"Family{i}", Regular, Bold, Italic, Bold);
        });
        Assert.That(sixtyFour.ToBytes("<p style='font-family:Family15'>A</p>"), Is.Not.Empty);

        var sixtyFive = Pdf.Write().WithFonts(f =>
        {
            f.Regular(Regular);
            for (var i = 0; i < 16; i++) f.Family($"TooMany{i}", Regular, Bold, Italic, Bold);
            f.Family("Overflow", Regular);
        });
        Assert.Throws<ArgumentException>(() => sixtyFive.ToBytes("<p>A</p>"));
    }

    [Test]
    public void DefaultSerifFamilyResolvesNonNormalFontStretchWithoutFontFamilyDeclaration()
    {
        var condensed = Face(400, widthClass: 3);
        var condensedBold = Face(700, 700, widthClass: 3);
        var writer = Pdf.Write().WithFonts(f => f.Regular(Regular).Bold(Bold)
            .Family("Default Serif", Regular, Bold, condensed, condensedBold)
            .Generic("serif", "Default Serif"));

        Assert.That(Fonts(writer, "<p>A</p>")[0], Is.SameAs(Regular));
        Assert.That(Fonts(writer, "<p style='font-stretch:condensed'>A</p>")[0], Is.SameAs(condensed));
        Assert.That(Fonts(writer, "<p style='font-stretch:condensed'><b>A</b></p>")[0], Is.SameAs(condensedBold));
        Assert.That(Fonts(writer, "<p style='font-family:monospace;font-stretch:condensed'>A</p>")[0], Is.SameAs(Regular));

        var unrelatedSerif = Pdf.Write().WithFonts(f => f.Regular(Regular).Bold(Bold)
            .Family("Other Serif", Brand, condensed)
            .Generic("serif", "Other Serif"));
        Assert.That(Fonts(unrelatedSerif, "<p style='font-stretch:condensed'>A</p>")[0], Is.SameAs(Regular));
    }
}
