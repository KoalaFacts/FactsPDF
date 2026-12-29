using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// Arabic and Hebrew words inside left-to-right paragraphs: joined letter forms and the order the words, numbers
/// and brackets are painted in. The expected orders were read from Chrome's printed PDF of the same texts.
/// Letters: alef (joins only the letter before it), beh and lam (join both ways); the fixture font draws a joined
/// form with the glyph of its presentation form character.
/// </summary>
[TestFixture]
public sealed class RightToLeftTextTests
{
    private const string Sheet = "<style>html,body{margin:0}p{margin:0}</style>";
    private const string Alef = "\u0627", Beh = "\u0628", Lam = "\u0644";
    private static readonly PdfFont Arabic = PdfFont.FromBytes(KerningFontFixture.CreateArabic());
    private static readonly TextStyle Style = new(12, 1.2, new Rgb(0, 0, 0), TextAlignment.Left);

    private static PdfOptions Options(PdfFont? font = null) => new() { Tagged = false, Fonts = [font ?? Arabic], PageWidth = 400, PageHeight = 300, Margin = 20 };

    private static PlacedText[] Runs(string body) => [.. TableLayoutTests.Layout(Sheet + body, Options()).SelectMany(page => page.Runs)];

    private static string Glyphs(string text) => string.Concat(TextShaping.ShapeRun(Arabic, Style, text)
        .Select(g => g.LigatureTail ? '_' : KerningFontFixture.ArabicCharacter(g.GlyphId)));

    // What a line shows from left to right, one character per letter; the runs must follow each other without gaps.
    private static string Painted(string body)
    {
        var painted = "";
        var x = 20d;
        foreach (var run in Runs(body))
        {
            Assert.That(run.X, Is.EqualTo(x).Within(1e-6));
            x += run.Width;
            painted += Bidi.IsRightToLeft(run.Text) ? Bidi.Visual(run.Text) : run.Text;
        }
        return painted;
    }

    [TestCase("\u0628", "\u0628", TestName = "a letter alone")]
    [TestCase("\u0628\u0628\u0628", "\uFE91\uFE92\uFE90", TestName = "first, middle and last")]
    [TestCase("\u0628\u0627\u0628", "\uFE91\uFE8E\u0628", TestName = "alef does not join the letter after it")]
    [TestCase("\u0644\u0627", "\uFEFB_", TestName = "lam and alef form a ligature")]
    [TestCase("\u0628\u0644\u0627", "\uFE91\uFEFC_", TestName = "the ligature joined to the letter before it")]
    [TestCase("\u0628\u0628 \u0628", "\uFE91\uFE90 \u0628", TestName = "a space parts words")]
    public void ArabicLettersTakeTheirJoinedForms(string text, string glyphs) => Assert.That(Glyphs(text), Is.EqualTo(glyphs));

    // Hebrew letters stand in for right-to-left letters where joining does not matter.
    [TestCase("a \u05D0\u05D1 b", "a \u05D1\u05D0 b")]
    [TestCase("a \u05D0 \u05D1 b", "a \u05D1 \u05D0 b")]
    [TestCase("\u05D0\u05D1 12 b", "12 \u05D1\u05D0 b")]
    [TestCase("12 \u05D0\u05D1", "12 \u05D1\u05D0")]
    [TestCase("\u05D0 12.21$ \u05D1", "\u05D1 12.21$ \u05D0")]
    [TestCase("a \u05D0 1,2% b", "a 1,2% \u05D0 b")]
    [TestCase("a \u0627 1,2% b", "a 1,2 \u0627% b")]
    [TestCase("\u05D0 (\u05D1) b", "(\u05D1) \u05D0 b")]
    [TestCase("(\u05D0) b", "(\u05D0) b")]
    [TestCase("\u05D0 (ab) \u05D1", "\u05D0 (ab) \u05D1")]
    [TestCase("\u05D0 [\u05D1 1] b", "[1 \u05D1] \u05D0 b")]
    [TestCase("\u05D0. b", "\u05D0. b")]
    [TestCase("\u05D0 \u0663\u0663 \u05D1", "\u05D1 \u0663\u0663 \u05D0")]
    [TestCase("\u05D0-1 \u05D1", "\u05D1 1-\u05D0")]
    [TestCase("\u05D0 1 2 \u05D1", "\u05D1 2 1 \u05D0")]
    public void WordsAndNumbersArePaintedInChromesOrder(string text, string painted) => Assert.That(Painted($"<p>{text}</p>"), Is.EqualTo(painted));

    [Test]
    public void EachLineIsOrderedOnItsOwn()
    {
        var lines = Runs("<p style='width:60px'>\u05D0\u05D0 \u05D1\u05D1 \u05D0\u05D1 \u05D1\u05D0</p>").GroupBy(run => run.Baseline).ToArray();
        Assert.That(lines, Has.Length.GreaterThan(1));
        Assert.That(lines[0].First().Text, Does.StartWith("\u05D0\u05D0"), "the first words stay on the first line");
        Assert.That(lines[0].First().X, Is.EqualTo(20).Within(1e-6), "the paragraph still starts at the left");
    }

    // A break starts a new paragraph for the ordering: the number after it no longer follows a right-to-left word.
    [Test]
    public void AForcedBreakEndsTheOrdering()
    {
        var runs = Runs("<p>\u05D0<br>1 b</p>");
        Assert.That(runs.Select(run => run.Text), Is.EqualTo(new[] { "\u05D0", "1 b" }));
    }

    [Test]
    public void StyledWordsChangePlacesAndKeepTheirStyle()
    {
        var runs = Runs("<p>\u05D0 <span style='color:red'>\u05D1</span> b</p>");
        Assert.That(runs.Select(run => run.Text.Trim()).Where(text => text.Length > 0), Is.EqualTo(new[] { "\u05D1", "\u05D0", "b" }));
        Assert.That(runs[0].Style.Color, Is.EqualTo(new Rgb(255, 0, 0)));
    }

    [Test]
    public void TheLastGlyphOfARightToLeftRunIsShownFirstAndCopiesAsItsLetters()
    {
        var pdf = TableLayoutTests.Pdf($"{Sheet}<p>{Beh}{Lam}{Alef}</p>", Options());
        var codes = PaintedContent.Texts(pdf).Single().Codes;
        Assert.That(codes, Has.Length.EqualTo(8), "two glyphs");
        var first = PaintedContent.Character(pdf, codes[..4]);
        var second = PaintedContent.Character(pdf, codes[4..]);
        Assert.That((first, second), Is.EqualTo((Lam + Alef, Beh)));
    }

    // What Chrome draws and FactsPDF cannot yet fails, never silently.
    [TestCase("<p style='letter-spacing:1px'>\u05D0</p>")]
    [TestCase("<p style='text-emphasis:dot'>\u05D0</p>")]
    [TestCase("<p>\u0628<b style='color:red'>\u0628</b></p>")]
    [TestCase("<p>\u0628<span style='font-size:20px'>\u0628</span></p>")]
    [TestCase("<p>\u05D0 <span style='padding:2px'>a \u05D1</span> \u05D0</p>", TestName = "a box whose text the writing direction takes apart")]
    [TestCase("<p>\u05D0 <span style='display:inline-block'>a</span> \u05D1</p>")]
    [TestCase("<p style='width:40px;overflow:hidden;white-space:nowrap;text-overflow:ellipsis'>\u05D0\u05D0\u05D0\u05D0\u05D0\u05D0\u05D0\u05D0</p>")]
    [TestCase("<p style='width:20px;overflow-wrap:anywhere'>\u0628\u0628\u0628\u0628\u0628\u0628</p>")]
    [TestCase("<p>\u0628&zwj;</p>")]
    [TestCase("<p>\u05D0 \u2045\u05D1\u2046</p>")]
    [TestCase("<p>\u0628\u064E</p>")]
    public void WhatIsNotImplementedFails(string body) =>
        Assert.That(Assert.Throws<FactsPdfException>(() => Runs(body))!.Code, Is.EqualTo("FPDF1305"));

    // The space after a right-to-left word is shaped with that word, so Latin kerning does not pull the next word to it.
    [TestCase("a b", -200)]
    [TestCase("\u05D0 b", 0)]
    [TestCase("\u0627 b", 0)]
    public void ASpaceAfterARightToLeftWordDoesNotKern(string text, int kerning)
    {
        var width = text.Sum(c => Advance(c)) + kerning;
        Assert.That(Runs($"<p>{text}</p>").Sum(run => run.Width), Is.EqualTo(width * 12 / KerningFontFixture.UnitsPerEm).Within(1e-3));

        static double Advance(char c) => TextShaping.ShapeRun(Arabic, Style, c.ToString()).Single().Width1000 * KerningFontFixture.UnitsPerEm / 1000;
    }

    // Chrome gives such a letter no width and hangs it on the letter before it.
    [Test]
    public void ALetterTheFontClassesAsAMarkFails()
    {
        var font = PdfFont.FromBytes(KerningFontFixture.CreateArabic(mark: '\u0627'));
        var error = Assert.Throws<FactsPdfException>(() => TableLayoutTests.Layout($"<p>{Beh}{Alef}</p>", Options(font)));
        Assert.That(error!.Code, Is.EqualTo("FPDF1305"));
        Assert.That(error.Message, Does.Contain("U+0627 is a combining mark"));
    }

    // Numbers and signs that change direction at every step, with no letter to give them a script: each step must
    // not read the rest of the paragraph again. Quadratic work takes minutes here; the limit is far above linear work.
    [Test, CancelAfter(30_000)]
    public void ManyChangesOfDirectionStayLinear(CancellationToken cancellation)
    {
        var text = string.Concat(Enumerable.Repeat("\u0663.. ", 60_000));
        var laidOut = Task.Run(() => TextLines.ShapeText(text, Style, 0, Options(), []), cancellation);
        Assert.That(laidOut.Wait(20_000, cancellation), Is.True);
        Assert.That(laidOut.Result.Select(glyph => glyph.Level).Distinct().Order(), Is.EqualTo(new byte[] { 0, 1, 2 }));
    }

    [Test]
    public void ArabicNeedsAFontThatJoinsIt()
    {
        var plain = PdfFont.FromBytes(KerningFontFixture.CreateArabic(joining: false));
        var error = Assert.Throws<FactsPdfException>(() => TableLayoutTests.Layout($"<p>{Beh}</p>", Options(plain)));
        Assert.That(error!.Code, Is.EqualTo("FPDF1305"));
        Assert.That(error.Message, Does.Contain("init, medi, fina"));
    }
}
