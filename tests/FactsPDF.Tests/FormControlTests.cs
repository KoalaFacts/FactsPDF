using NUnit.Framework;

namespace FactsPDF.Tests;

// button, the push-button inputs and the text-field inputs print as Chrome's native controls (a rounded,
// stroked box with the label, value or placeholder on top), checkboxes and radio buttons as Chrome's native
// parts; every other control still fails explicitly.
[TestFixture]
public sealed class FormControlTests
{
    private static readonly PdfOptions Page = new()
    {
        PageWidth = 300, PageHeight = 200, Margin = 12, Fonts = [PdfFont.FromBytes(FontFixture.Create())]
    };

    private static byte[] Pdf(string html, PdfOptions? options = null)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(html, output, options ?? Page);
        return output.ToArray();
    }

    private static FactsPdfException Fails(string html, PdfOptions? options = null)
    {
        using var output = new MemoryStream();
        var ex = Assert.Throws<FactsPdfException>(() => PdfConverter.Convert(html, output, options ?? Page))!;
        Assert.That(output.Length, Is.Zero);
        return ex;
    }

    [Test]
    public void ButtonWidthFollowsItsLabel()
        => Assert.That(Pdf("<p>W <button>A</button></p>"), Is.Not.EqualTo(Pdf("<p>W <button>AB</button></p>")));

    [Test]
    public void SubmitInputAndButtonElementPrintTheSameBox()
        => Assert.That(Pdf("<p><input type=button value='A B'></p>"), Is.EqualTo(Pdf("<p><button>A B</button></p>")));

    [Test]
    public void ButtonLabelWhitespaceCollapses()
        => Assert.That(Pdf("<p><button>\n  A \n B </button></p>"), Is.EqualTo(Pdf("<p><button>A B</button></p>")));

    [Test]
    public void TextFieldWidthFollowsSizeNotValue()
    {
        Assert.That(Pdf("<p><input size=10></p>"), Is.Not.EqualTo(Pdf("<p><input size=20></p>")));
        Assert.That(Pdf("<p><input size=0></p>"), Is.EqualTo(Pdf("<p><input></p>")), "an invalid size is 20");
        Assert.That(Pdf("<p><input type=email></p>"), Is.EqualTo(Pdf("<p><input type=text></p>")));
    }

    [Test]
    public void PlaceholderShowsOnlyWithoutAValue()
    {
        Assert.That(Pdf("<p><input placeholder=A></p>"), Is.Not.EqualTo(Pdf("<p><input></p>")));
        Assert.That(Pdf("<p><input value=B placeholder=A></p>"), Is.EqualTo(Pdf("<p><input value=B></p>")));
    }

    [Test]
    public void HiddenInputPrintsNothing()
        => Assert.That(Pdf("<p>A<input type=hidden value=B></p>"), Is.EqualTo(Pdf("<p>A</p>")));

    [Test]
    public void ControlsWorkInTableCellsAndSitOnTheTextBaseline()
    {
        Assert.That(Pdf("<table><tbody><tr><td><button>A</button></td></tr></tbody></table>"), Is.Not.Empty);
        Assert.That(Pdf("<p>A <button>A</button> B</p>"), Is.Not.EqualTo(Pdf("<p>A <button style='vertical-align:top'>A</button> B</p>")));
    }

    [TestCase("<input type=range>", "FPDF1103")]
    [TestCase("<input type=search>", "FPDF1103")]
    [TestCase("<input type=checkbox disabled>", "FPDF1103")]
    [TestCase("<button><b>A</b></button>", "FPDF1101")]
    [TestCase("<button></button>", "FPDF1103")]
    [TestCase("<button type=menu>A</button>", "FPDF1103")]
    public void UnsupportedControlsFailExplicitly(string control, string code)
        => Assert.That(Fails($"<p>{control}</p>").Code, Is.EqualTo(code));

    [Test]
    public void DisabledTextAndNumberFieldsRenderLikeChrome()
    {
        Assert.That(Pdf("<p><input disabled></p>"), Is.Not.EqualTo(Pdf("<p><input></p>")), "disabled text fields use the dimmed native parts");
        Assert.That(Pdf("<p><input type=number min=1 max=10></p>"), Is.Not.EqualTo(Pdf("<p><input type=text></p>")), "a constrained number field is the compact 68px control");
        Assert.That(Content("<p><input style='background:#dde8f8;color:#b02040' value=AB></p>"),
            Does.Contain(" 0.1294 0.1294 0.1294 rg").And.Contain(" 0.7922 0.7922 0.7922 rg"), "author backgrounds switch to Chrome\x27s beveled text field");
    }

    [Test]
    public void PlaceholderPseudoStylesTheHintWithoutChangingTheFieldBorder()
    {
        var styled = Content("<style>input::placeholder{color:#b02040;background:#dde8f8}</style><p><input placeholder=AB></p>");
        Assert.That(styled, Does.Contain(" 0.690196 0.12549 0.25098 rg"), "placeholder text takes the pseudo-element colour");
        Assert.That(styled, Does.Contain(" 0.8667 0.9098 0.9725 rg"), "the placeholder background paints the content box");
    }

    [Test]
    public void ValueWiderThanTheFieldAndMissingFontFail()
    {
        Assert.That(Fails($"<p><input size=2 value='{new string('A', 20)}'></p>").Code, Is.EqualTo("FPDF1302"));
        Assert.That(Fails("<p><button>A</button></p>", new PdfOptions { PageWidth = 300, PageHeight = 200 }).Code, Is.EqualTo("FPDF1301"));
    }

    private static string Content(string html, PdfOptions? options = null) => System.Text.Encoding.Latin1.GetString(Pdf(html, options));

    [Test]
    public void CheckedAttributeSelectsChromesCheckedPart()
    {
        var unchecked_ = Content("<p>A <input type=checkbox> B</p>");
        var checked_ = Content("<p>A <input type=checkbox checked> B</p>");
        // Unchecked: a white background under a 1px #767676 border. Checked: an accent (#0075ff) background,
        // no border and a white check mark 0.16 of the 13px part wide.
        Assert.That(unchecked_, Does.Contain(" 0.4627 0.4627 0.4627 RG 1 w"));
        Assert.That(unchecked_, Does.Not.Contain(" 0 0.4588 1 rg"));
        Assert.That(checked_, Does.Contain(" 0 0.4588 1 rg"));
        Assert.That(checked_, Does.Contain(" 1 1 1 RG 2.08 w"));
        Assert.That(checked_, Does.Not.Contain(" 0.4627 0.4627 0.4627 RG"));
    }

    [Test]
    public void CheckedRadioButtonStrokesItsBorderInTheAccentAndFillsADot()
    {
        var radio = Content("<p>A <input type=radio> B</p>");
        var on = Content("<p>A <input type=radio checked> B</p>");
        Assert.That(radio, Does.Contain(" 0.4627 0.4627 0.4627 RG 1 w"));
        Assert.That(on, Does.Contain(" 0 0.4588 1 RG 1 w"), "the border turns to the accent");
        Assert.That(on, Does.Contain(" 0 0.4588 1 rg"), "the dot");
        Assert.That(on, Does.Not.Contain("2.08 w"), "a radio button has no check mark");
        Assert.That(Pdf("<p>A <input type=radio> B</p>"), Is.Not.EqualTo(Pdf("<p>A <input type=checkbox> B</p>")));
    }

    [Test]
    public void AttributesThatChangeNothingOnPaperAreAccepted()
    {
        Assert.That(Pdf("<p><input type=checkbox name=a value=b required readonly></p>"), Is.EqualTo(Pdf("<p><input type=checkbox></p>")));
        Assert.That(Pdf("<p><input value=A readonly></p>"), Is.EqualTo(Pdf("<p><input value=A></p>")), "readonly paints like an editable field");
        Assert.That(Pdf("<p><input value=A checked></p>"), Is.EqualTo(Pdf("<p><input value=A></p>")), "checked means nothing to a text field");
        Assert.That(Pdf("<p><input type=CHECKBOX CHECKED></p>"), Is.EqualTo(Pdf("<p><input type=checkbox checked></p>")));
    }

    [Test]
    public void CheckboxMarginsTakePartInTheLine()
    {
        // The checkbox carries its 3px 3px 3px 4px margins and the radio its 3px 3px 0 5px: different boxes on the
        // same line move the text after them differently.
        Assert.That(Pdf("<p><input type=checkbox>B</p>"), Is.Not.EqualTo(Pdf("<p><input type=radio>B</p>")));
        // vertical-align lengths raise the part's own baseline (the bottom of the part).
        Assert.That(Pdf("<p>A <input type=checkbox style='vertical-align:0'> B</p>"), Is.EqualTo(Pdf("<p>A <input type=checkbox> B</p>")));
        Assert.That(Pdf("<p>A <button style='vertical-align:0'>A</button> B</p>"), Is.EqualTo(Pdf("<p>A <button>A</button> B</p>")));
    }

    [Test]
    public void CheckedSelectorFollowsTheCheckedAttribute()
    {
        Assert.That(Pdf("<style>input:checked + b{color:#f00}</style><p><input type=checkbox checked><b>A</b><input type=checkbox><b>B</b></p>"),
            Is.EqualTo(Pdf("<p><input type=checkbox checked><b style='color:#f00'>A</b><input type=checkbox><b>B</b></p>")));
        Assert.That(Pdf("<style>input:enabled + b{color:#f00}</style><p><input type=checkbox><b>A</b></p>"),
            Is.EqualTo(Pdf("<p><input type=checkbox><b style='color:#f00'>A</b></p>")));
        Assert.That(Pdf("<style>input:read-write + b{color:#f00}</style><p><input><b>A</b><input readonly><b>B</b><input type=radio><b>W</b></p>"),
            Is.EqualTo(Pdf("<p><input><b style='color:#f00'>A</b><input readonly><b>B</b><input type=radio><b>W</b></p>")));
    }

    [Test]
    public void ALabelCanWrapACheckbox()
    {
        var untagged = new PdfOptions { Tagged = false, PageWidth = 300, PageHeight = 200, Margin = 12, Fonts = [PdfFont.FromBytes(FontFixture.Create())] };
        // The fixture font draws A, B and W only.
        Assert.That(Pdf("<p><label><input type=checkbox checked> AB</label></p>", untagged),
            Is.EqualTo(Pdf("<p><span><input type=checkbox checked> AB</span></p>", untagged)));
    }

    [Test]
    public void TwoCheckedRadioButtonsInOneGroupFail()
    {
        Assert.That(Fails("<p><input type=radio name=g checked><input type=radio name=g checked></p>").Code, Is.EqualTo("FPDF1103"));
        Assert.That(Pdf("<p><input type=radio name=g checked><input type=radio name=h checked><input type=radio checked><input type=radio checked></p>"),
            Is.Not.Empty, "different names and unnamed radio buttons are separate groups");
        Assert.That(Pdf("<p><input type=radio name=g checked><input type=radio name=g></p>"), Is.Not.Empty);
    }

    [Test]
    public void AccentColorFailsOnlyWhereItWouldShow()
    {
        Assert.That(Pdf("<style>p{accent-color:#f00}</style><p><input type=checkbox><input type=radio></p>"),
            Is.EqualTo(Pdf("<p><input type=checkbox><input type=radio></p>")), "an unchecked part has no accent");
        Assert.That(Pdf("<style>p{accent-color:auto}</style><p><input type=checkbox checked></p>"),
            Is.EqualTo(Pdf("<p><input type=checkbox checked></p>")));
        Assert.That(Fails("<style>p{accent-color:#f00}</style><p><input type=checkbox checked></p>").Code, Is.EqualTo("FPDF1201"));
        Assert.That(Fails("<p style='accent-color:var(--a, red)'><input type=radio checked></p>").Code, Is.EqualTo("FPDF1201"));
    }

    [Test]
    public void AppearanceCountsOnlyOnAControl()
    {
        Assert.That(Fails("<style>input{appearance:base}</style><p><input type=checkbox></p>").Code, Is.EqualTo("FPDF1201"));
        Assert.That(Pdf("<p><button style='-webkit-appearance:none'>A</button></p>"), Is.Not.EqualTo(Pdf("<p><button>A</button></p>")));
        // Rules that select no control, the spelling only Firefox read and the keywords that behave like auto change nothing.
        Assert.That(Pdf("<style>button.close{appearance:none}button{-moz-appearance:none}</style><p><button>A</button></p>"),
            Is.EqualTo(Pdf("<p><button>A</button></p>")));
        Assert.That(Pdf("<style>p{appearance:none}::-webkit-search-decoration{-webkit-appearance:none}button{appearance:button}</style><p><button>A</button></p>"),
            Is.EqualTo(Pdf("<p><button>A</button></p>")));
    }

    [Test]
    public void DarkSchemeAndDisabledFieldsetFail()
    {
        Assert.That(Fails("<style>:root{color-scheme:dark}</style><p><input type=checkbox></p>").Code, Is.EqualTo("FPDF1201"));
        Assert.That(Fails("<fieldset disabled><p><button>A</button></p></fieldset>").Code, Is.EqualTo("FPDF1103"));
        Assert.That(Pdf("<fieldset disabled><p><input type=hidden></p></fieldset>"), Is.Not.Empty, "a hidden input paints nothing");
    }

    [TestCase("<ruby>A<rt>a</rt></ruby>", "ruby is not supported yet")]
    [TestCase("<option>A</option>", "option is supported only inside a select")]
    public void RubyAndAStandAloneOptionFailWithAPreciseReason(string html, string message)
    {
        var failure = Fails($"<p>{html}</p>");
        Assert.That(failure.Code, Is.EqualTo("FPDF1102"));
        Assert.That(failure.Message, Does.Contain(message));
    }

    // A control stays an atomic box, but display:inline lets the decorations of its line into it.
    [TestCase("<style>.x{display:inline}</style><u><button class='x'>A</button></u>")]
    [TestCase("<style>u > *{display:inline}</style><u><input type='button' value='A'></u>")]
    [TestCase("<p style='text-decoration:line-through'><select style='display:inline'><option>A</option></select></p>")]
    public void DisplayInlineOnAControlInADecoratedLineIsRefused(string html)
    {
        var options = new PdfOptions { Tagged = false, PageWidth = 300, PageHeight = 200, Margin = 12, Fonts = [PdfFont.FromBytes(FontFixture.Create())] };
        Assert.That(Assert.Throws<FactsPdfException>(() => PdfConverter.Convert(html, new MemoryStream(), options))!.Code, Is.EqualTo("FPDF1202"));
    }

    [TestCase("<button STYLE>A</button>")]
    public void DisplayInlineOnAControlInAPlainLineChangesNothing(string html)
    {
        var options = new PdfOptions { Tagged = false, PageWidth = 300, PageHeight = 200, Margin = 12, Fonts = [PdfFont.FromBytes(FontFixture.Create())] };
        byte[] Pdf(string style)
        {
            using var output = new MemoryStream();
            PdfConverter.Convert(html.Replace(" STYLE", style, StringComparison.Ordinal), output, options);
            return output.ToArray();
        }
        Assert.That(Pdf(" style='display:inline'"), Is.EqualTo(Pdf("")));
    }
}
