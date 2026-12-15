using System.Text;
using NUnit.Framework;

namespace FactsPDF.Tests;

// A closed select, textarea, meter and progress print as Chrome 158 prints them (the C18 reference pack:
// headless Chrome, --print-to-pdf, the same font file). The vector paths are written in CSS px inside each
// control's own box, so the operators below are Chrome's geometry relative to the control's origin. The
// fixture font has a 600-unit A and B, an 800/200 ascent and descent and no OS/2 average width, so at the
// controls' 13.3333px an average character is 8px and a line of line-height:normal is 11 + 3 = 14px.
[TestFixture]
public sealed class SelectTextareaGaugeTests
{
    private static readonly PdfOptions Page = new()
    {
        PageWidth = 400, PageHeight = 300, Margin = 12, Fonts = [PdfFont.FromBytes(FontFixture.Create())]
    };

    private static byte[] Pdf(string html)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(html, output, Page);
        return output.ToArray();
    }

    private static string Content(string html) => Encoding.Latin1.GetString(Pdf(html));

    private static FactsPdfException Fails(string html)
    {
        using var output = new MemoryStream();
        var ex = Assert.Throws<FactsPdfException>(() => PdfConverter.Convert(html, output, Page))!;
        Assert.That(output.Length, Is.Zero);
        return ex;
    }

    [Test]
    public void ClosedSelectIsChromesRoundedFieldWithAChevron()
    {
        // The widest option (A, 8px) + 22 = 30px wide, one 14px line + 4 = 18px tall.
        var select = Content("<p><select><option>A</option><option>B</option></select></p>");
        // A white fill and a 1px (1 w) #767676 border inset 0.5px with radius 2: the top edge ends at
        // 30 - 0.5 - 2 and the right edge at 18 - 0.5 - 2.
        Assert.That(select, Does.Contain(" 1 1 1 rg 0.5 2.5 m"));
        Assert.That(select, Does.Contain(" 0.4627 0.4627 0.4627 RG 1 w 4 M 0.5 2.5 m"));
        Assert.That(select, Does.Contain(" 27.5 0.5 l"));
        Assert.That(select, Does.Contain(" 29.5 15.5 l"));
        // The chevron: a 2px stroke in the text colour from (W-13, floor(H/2)-2) down 4px and back up, 8px wide.
        Assert.That(select, Does.Contain("q 0 0 0 RG 2 w 4 M 17 7 m 21 11 l 25 7 l S Q"));
    }

    [Test]
    public void ChevronFollowsTheTextColour()
        => Assert.That(Content("<p><select style='color:#f00'><option>A</option></select></p>"),
            Does.Contain("q 1 0 0 RG 2 w 4 M 17 7 m 21 11 l 25 7 l S Q"));

    [Test]
    public void SelectShowsTheSelectedOptionAndIsAsWideAsTheWidest()
    {
        // The last selected option shows; without one, the first that is not disabled.
        Assert.That(Pdf("<p><select><option>A<option selected>B</select></p>"), Is.EqualTo(Pdf("<p><select><option>B<option>A</select></p>")));
        Assert.That(Pdf("<p><select><option selected>A<option selected>B</select></p>"), Is.EqualTo(Pdf("<p><select><option>B<option>A</select></p>")));
        Assert.That(Pdf("<p><select><option disabled>A<option>B</select></p>"), Is.EqualTo(Pdf("<p><select><option>B<option disabled>A</select></p>")));
        // The label attribute replaces the text; whitespace collapses.
        Assert.That(Pdf("<p><select><option label=B>A</option></select></p>"), Is.EqualTo(Pdf("<p><select><option>B</option></select></p>")));
        Assert.That(Pdf("<p><select><option>\n A  B </option></select></p>"), Is.EqualTo(Pdf("<p><select><option>A B</option></select></p>")));
        // An option wider than the shown one widens the box: 8 + 8 = 16px of text, 38px in all.
        Assert.That(Content("<p><select><option>A<option>AB</select></p>"), Does.Contain(" 25 7 m 29 11 l 33 7 l S"));
        // size=1 is the drop-down; name, form, required and autocomplete change nothing on paper.
        Assert.That(Pdf("<p><select size=1 name=n form=f required autocomplete=off><option>A</select></p>"),
            Is.EqualTo(Pdf("<p><select><option>A</select></p>")));
    }

    [Test]
    public void SelectSitsOnTheTextBaseline()
        => Assert.That(Pdf("<p>A <select><option>A</select> B</p>"),
            Is.Not.EqualTo(Pdf("<p>A <select style='vertical-align:5px'><option>A</select> B</p>")));

    [TestCase("<select multiple><option>A</select>", "FPDF1103")]
    [TestCase("<select size=3><option>A<option>B</select>", "FPDF1103")]
    [TestCase("<select disabled><option>A</select>", "FPDF1103")]
    [TestCase("<select><option disabled>A</select>", "FPDF1103")]
    [TestCase("<select><optgroup label=g><option>A</optgroup></select>", "FPDF1103")]
    // The tree builder ends the select at an hr, leaving the next option outside it.
    [TestCase("<select><option>A<hr><option>B</select>", "FPDF1102")]
    [TestCase("<select><option hidden>A</select>", "FPDF1103")]
    [TestCase("<select style='width:60pt'><option>A</select>", "FPDF1201")]
    [TestCase("<select style='line-height:2'><option>A</select>", "FPDF1201")]
    [TestCase("<select><option style='font-size:20px'>A</select>", "FPDF1201")]
    public void UnsupportedSelectsFailExplicitly(string select, string code)
        => Assert.That(Fails($"<p>{select}</p>").Code, Is.EqualTo(code));

    [Test]
    public void SelectIgnoresDirectTextAndUnknownTagsLikeChrome()
    {
        Assert.That(Pdf("<p><select>B<option>A</select></p>"), Is.EqualTo(Pdf("<p><select><option>A</option></select></p>")));
        Assert.That(Pdf("<p><select><option>A<b>B</b></option></select></p>"), Is.EqualTo(Pdf("<p><select><option>AB</option></select></p>")));
        Assert.That(Pdf("<p><select></select></p>"), Is.Not.Empty, "an empty select draws Chrome's 22px control with its chevron");
    }

    [Test]
    public void AuthorOptionFontsFailButAUniversalFamilyIsAccepted()
    {
        Assert.That(Fails("<style>option{letter-spacing:1px}</style><p><select><option>A</select></p>").Code, Is.EqualTo("FPDF1201"));
        Assert.That(Pdf("<style>*{font-family:serif}</style><p><select><option>A</select></p>"), Is.Not.Empty);
        Assert.That(Pdf("<style>option{color:#f00}</style><p><select><option>A</select></p>"),
            Is.EqualTo(Pdf("<p><select><option>A</select></p>")), "an option's colour does not reach the closed select");
    }

    [Test]
    public void TextareaIsColsAveragesPlusTheScrollbarGutterByRowsLines()
    {
        // 20 cols x 8px + 15px gutter + 2 x (1px border + 2px padding) = 181px; 2 rows x 14px + 6 = 34px.
        var empty = Content("<p><textarea></textarea></p>");
        Assert.That(empty, Does.Contain(" 1 1 1 rg 0.5 2.5 m"));
        Assert.That(empty, Does.Contain(" 0.4627 0.4627 0.4627 RG 1 w 4 M 0.5 2.5 m"));
        Assert.That(empty, Does.Contain(" 178.5 0.5 l"));
        Assert.That(empty, Does.Contain(" 180.5 31.5 l"));
        // The resize grip: black, then white, 1px diagonals at 0.6 alpha, 3px from the corner.
        Assert.That(empty, Does.Contain(" 0 0 0 RG 1 w 4 M 178 24 m 171 31 l 178 28 m 175 31 l S Q"));
        Assert.That(empty, Does.Contain(" 1 1 1 RG 1 w 4 M 178 25 m 172 31 l 178 29 m 176 31 l S Q"));
        // rows=4 cols=30: 6 + 240 + 15 = 261px by 6 + 4 x 14 = 62px.
        var sized = Content("<p><textarea rows=4 cols=30>A</textarea></p>");
        Assert.That(sized, Does.Contain(" 260.5 59.5 l"));
        Assert.That(sized, Does.Contain(" 258 52 m 251 59 l"));
        // Invalid or zero rows and cols fall back to 2 and 20.
        Assert.That(Pdf("<p><textarea rows=0 cols=x></textarea></p>"), Is.EqualTo(Pdf("<p><textarea></textarea></p>")));
    }

    [Test]
    public void TextareaTextKeepsItsLinesAndDropsTheFirstNewline()
    {
        Assert.That(Pdf("<p><textarea>\nA</textarea></p>"), Is.EqualTo(Pdf("<p><textarea>A</textarea></p>")));
        Assert.That(Pdf("<p><textarea>\r\nA</textarea></p>"), Is.EqualTo(Pdf("<p><textarea>A</textarea></p>")));
        Assert.That(Pdf("<p><textarea>&#65;</textarea></p>"), Is.EqualTo(Pdf("<p><textarea>A</textarea></p>")));
        Assert.That(Pdf("<p><textarea>A\nB</textarea></p>"), Is.Not.EqualTo(Pdf("<p><textarea>A B</textarea></p>")));
        Assert.That(Pdf("<p><textarea>A  B</textarea></p>"), Is.Not.EqualTo(Pdf("<p><textarea>A B</textarea></p>")), "spaces are preserved");
        // readonly and the other submission attributes paint like an editable textarea.
        Assert.That(Pdf("<p><textarea readonly name=n required wrap=hard maxlength=4>A</textarea></p>"),
            Is.EqualTo(Pdf("<p><textarea>A</textarea></p>")));
    }

    [Test]
    public void TextareaPlaceholderShowsOnlyWithoutText()
    {
        Assert.That(Content("<p><textarea placeholder=A></textarea></p>"), Does.Contain(" 0.458824 0.458824 0.458824 rg"));
        Assert.That(Pdf("<p><textarea placeholder=B>A</textarea></p>"), Is.EqualTo(Pdf("<p><textarea>A</textarea></p>")));
    }

    [TestCase("<textarea>A\nB\nA</textarea>", "FPDF1302")]
    [TestCase("<textarea cols=2>AAA</textarea>", "FPDF1302")]
    [TestCase("<textarea>A\tB</textarea>", "FPDF1103")]
    [TestCase("<textarea cols=5000></textarea>", "FPDF1103")]
    [TestCase("<textarea disabled></textarea>", "FPDF1103")]
    [TestCase("<textarea style='padding:0'></textarea>", "FPDF1201")]
    public void UnsupportedTextareasFailExplicitly(string textarea, string code)
        => Assert.That(Fails($"<p>{textarea}</p>").Code, Is.EqualTo(code));

    [TestCase("<style>textarea:placeholder-shown{color:#f00}</style><p><textarea placeholder=A></textarea></p>", "FPDF1203")]
    [TestCase("<style>select{appearance:none}</style><p><select><option>A</select></p>", "FPDF1201")]
    [TestCase("<style>textarea{-webkit-appearance:none}</style><p><textarea></textarea></p>", "FPDF1201")]
    [TestCase("<style>meter{appearance:base}</style><p><meter value=0.5></meter></p>", "FPDF1201")]
    public void StylesheetsThatReachTheNewControlsFail(string html, string code)
        => Assert.That(Fails(html).Code, Is.EqualTo(code));

    [Test]
    public void TextareaWithAsManyLinesAsRowsPrints()
        => Assert.That(Pdf("<p><textarea rows=3>A\nB\nA</textarea></p>"), Is.Not.Empty);

    [TestCase("value=0.6", "0.0627 0.4863 0.0627 rg", 46)]
    [TestCase("min=0 max=100 low=30 high=70 optimum=80 value=20", "0.8471 0.2314 0.0039 rg", 15)]
    [TestCase("min=0 max=100 low=30 high=70 optimum=80 value=50", "1 0.7255 0 rg", 39)]
    [TestCase("min=0 max=100 low=30 high=70 optimum=80 value=90", "0.0627 0.4863 0.0627 rg", 70)]
    public void MeterValueBarMatchesChromesRegionsAndWidths(string attributes, string colour, int width)
    {
        var meter = Content($"<p><meter {attributes}></meter></p>");
        // The #efefef track (80 x 8px, radius 4, 4px below the top of the 16px box) and the even-odd ring around the
        // inner track inset 1px.
        Assert.That(meter, Does.Contain(" 0.9373 0.9373 0.9373 rg 0 8 m"));
        Assert.That(meter, Does.Contain(" 0.4627 0.4627 0.4627 rg 0 8 m"));
        Assert.That(meter, Does.Contain(" f* Q"));
        // The value bar, clipped to the inner track (radius 3), floor(ratio x 78) wide.
        Assert.That(meter, Does.Contain($" 1 8 m"));
        Assert.That(meter, Does.Contain($"{colour} 1 5 m {1 + width} 5 l {1 + width} 11 l 1 11 l h f Q"));
    }

    [Test]
    public void MeterAttributesFollowTheHtmlNumberRules()
    {
        Assert.That(Pdf("<p><meter value=' 0.6x'></meter></p>"), Is.EqualTo(Pdf("<p><meter value=0.6></meter></p>")));
        Assert.That(Pdf("<p><meter value=0.6>60%</meter></p>"), Is.EqualTo(Pdf("<p><meter value=0.6></meter></p>")), "fallback content is not rendered");
        // max below min becomes min, so the ratio is 0 and no bar is drawn, like value 0.
        Assert.That(Pdf("<p><meter min=2 max=1 value=5></meter></p>"), Is.EqualTo(Pdf("<p><meter value=0></meter></p>")));
        Assert.That(Content("<p><meter value=0></meter></p>"), Does.Not.Contain(" 1 5 m"));
    }

    [Test]
    public void ProgressIsChromesTrackValueAndBorder()
    {
        var half = Content("<p><progress value=50 max=100></progress></p>");
        Assert.That(half, Does.Contain(" 0.9373 0.9373 0.9373 rg 0 8 m"));
        Assert.That(half, Does.Contain(" 0 0.4588 1 rg 0 4 m 80 4 l 80 12 l 0 12 l h f Q"));
        Assert.That(half, Does.Contain(" 0.4627 0.4627 0.4627 RG 1 w 4 M 0.5 8 m"));
        var none = Content("<p><progress value=0 max=100></progress></p>");
        Assert.That(none, Does.Not.Contain(" 0 0.4588 1 rg"));
        Assert.That(none, Does.Contain(" 0.4627 0.4627 0.4627 RG 1 w 4 M 0.5 8 m"));
        // Indeterminate: Chrome's first frame, a 32px accent pill 4px in.
        Assert.That(Content("<p><progress></progress></p>"), Does.Contain(" 0 0.4588 1 rg 4 8 m"));
        Assert.That(Pdf("<p><progress value=150 max=100></progress></p>"), Is.EqualTo(Pdf("<p><progress value=1></progress></p>")), "the value is clamped to max");
        Assert.That(Pdf("<p><progress value=1 max=-3></progress></p>"), Is.EqualTo(Pdf("<p><progress value=1></progress></p>")), "a max that is not positive is 1");
    }

    [Test]
    public void GaugesUseTheUserAgentVerticalAlign()
    {
        Assert.That(Pdf("<p>A <meter value=0.5></meter> B</p>"), Is.Not.EqualTo(Pdf("<p>A <meter value=0.5 style='vertical-align:baseline'></meter> B</p>")));
        Assert.That(Pdf("<p>A <progress value=1></progress> B</p>"), Is.EqualTo(Pdf("<p>A <progress value=1 style='vertical-align:-.2em'></progress> B</p>")));
    }

    [TestCase("<p style='font-size:10pt'><meter value=0.5></meter></p>", "FPDF1201")]
    [TestCase("<p style='font-size:10pt'><progress value=1></progress></p>", "FPDF1201")]
    [TestCase("<p><meter value=0.5 style='width:100px'></meter></p>", "FPDF1201")]
    [TestCase("<p><progress style='height:4px'></progress></p>", "FPDF1201")]
    [TestCase("<style>p{accent-color:#f00}</style><p><progress value=1></progress></p>", "FPDF1201")]
    [TestCase("<style>:root{color-scheme:dark}</style><p><meter value=0.5></meter></p>", "FPDF1201")]
    [TestCase("<p><meter value=0.5 form=f></meter></p>", "FPDF1103")]
    [TestCase("<style>progress:indeterminate{color:#f00}</style><p><progress></progress></p>", "FPDF1203")]
    public void UnsupportedGaugesFailExplicitly(string html, string code)
        => Assert.That(Fails(html).Code, Is.EqualTo(code));
}
