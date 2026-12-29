using NUnit.Framework;

namespace FactsPDF.Tests;

// A form control that author CSS reaches is laid out and painted as a box. The sizes and positions are those
// Chrome 158 printed for the same markup.
[TestFixture]
public sealed class StyledControlTests
{
    private const string Reset = "<style>body{margin:0}button,input,select,textarea{line-height:20px}</style>";

    private static readonly PdfOptions Page = new() { Fonts = [PdfFont.FromBytes(FontFixture.Create())], Tagged = false };

    private static LayoutPage Layout(string html) => TableLayoutTests.Layout(Reset + html, Page).Single();

    // The border box of the only control, in CSS px.
    private static (double X, double Top, double Width, double Height) Box(string html)
    {
        var page = Layout("<style>button,input,select,textarea{display:block}</style>" + html);
        var box = page.PaintBoxes.Single();
        return (Px(box.X - Page.Margin), Px(box.Top - Page.Margin), Px(box.Width), Px(box.Height));
    }

    private static double Px(double points) => Math.Round(points / 0.75, 2);

    // ::picker(select) is a valid selector, so the rule is not dropped with it.
    [Test]
    public void ACustomizableSelectIsRefusedInNonStrictMode() =>
        Assert.That(Assert.Throws<FactsPdfException>(() => TableLayoutTests.Layout(
            "<style>select,::picker(select){appearance:base-select}</style><select><option>A</select>", Page with { Strict = false }))!.Code,
            Is.EqualTo("FPDF1202"));

    private static string? Fails(string html) =>
        Assert.Throws<FactsPdfException>(() => Layout(html))!.Code;

    [Test]
    public void AButtonIsSizedByItsBorderBoxAndAFieldByItsContent()
    {
        Assert.That(Box("<button style='border:0;padding:11px 16px;background:#123;width:100px'>A</button>"), Is.EqualTo((0d, 0d, 100d, 42d)));
        Assert.That(Box("<input style='border:1px solid #000;width:100px' value=A>"), Is.EqualTo((0d, 0d, 106d, 24d)));
        Assert.That(Box("<input style='border:1px solid #000;width:100px;box-sizing:border-box' value=A>"), Is.EqualTo((0d, 0d, 100d, 24d)));
        Assert.That(Box("<textarea style='border:0;padding:0;width:100px' rows=3></textarea>").Height, Is.EqualTo(60d));
    }

    // Without a doctype Chrome sizes text fields by their border box as well; box-sizing still decides.
    [TestCase("<input style='border:1px solid #000;width:100px;height:40px' value=A>", 100, 40)]
    [TestCase("<input type=number style='border:1px solid #000;width:100px;height:40px'>", 100, 40)]
    [TestCase("<textarea style='border:1px solid #000;width:100px;height:60px'></textarea>", 100, 60)]
    [TestCase("<input style='border:1px solid #000;width:100px;height:40px;box-sizing:content-box' value=A>", 106, 44)]
    public void InQuirksModeAFieldIsSizedByItsBorderBox(string control, double width, double height)
    {
        var box = TableLayoutTests.Layout(Reset + "<style>input,textarea{display:block}</style>" + control, Page with { Strict = false, QuirksMode = true }).Single().PaintBoxes.Single();
        Assert.That((Px(box.Width), Px(box.Height)), Is.EqualTo((width, height)));
    }

    [Test]
    public void TheArrowBoxOfASelectComesOnTopOfTheAuthorPadding()
    {
        var plain = Box("<select style='border:1px solid #000;padding:0'><option>A</select>");
        var padded = Box("<select style='border:1px solid #000;padding:5px'><option>A</select>");
        Assert.That((padded.Width - plain.Width, padded.Height - plain.Height), Is.EqualTo((10d, 10d)));
        Assert.That(plain.Height, Is.EqualTo(24d), "a line, 1px above and below it, and the border");
    }

    [Test]
    public void AZeroMarginReplacesTheMarginsOfACheckbox()
    {
        double Text(string style) => Layout($"<div><input type=checkbox style='{style}'>A</div>").Runs.Single().X;
        Assert.That(Px(Text("") - Text("margin:0")), Is.EqualTo(7d));
        Assert.That(Px(Text("margin-right:4px") - Text("")), Is.EqualTo(1d));
    }

    [Test]
    public void AnEmptyFieldSitsOnTheLineAsIfItHadText()
    {
        double Baseline(string value) => Layout($"<div>B<input style='border:3px solid #000;padding:9px 2px' value='{value}'></div>")
            .Runs.First().Baseline;
        Assert.That(Baseline(""), Is.EqualTo(Baseline("A")).Within(0.001));
    }

    [Test]
    public void WithoutItsNativeLookASelectLosesItsArrowBoxAndACheckboxIsAnEmptyBox()
    {
        var native = Box("<select style='border:1px solid #000;padding:0'><option>A</select>");
        var bare = Box("<select style='appearance:none;border:1px solid #000'><option>A</select>");
        Assert.That((native.Width - bare.Width, native.Height - bare.Height), Is.EqualTo((20d, 2d)));
        Assert.That(Layout("<div><input type=checkbox checked style='appearance:none'></div>").PaintBoxes, Is.Empty);
        Assert.That(Box("<input type=checkbox style='appearance:none;border:1px solid #000;width:16px;height:16px'>"),
            Is.EqualTo((4d, 3d, 16d, 16d)));
    }

    // Chrome's user-agent colours: a control without its native look has the platform's.
    [TestCase("button", ChromePlatform.Linux, 239)]
    [TestCase("button", ChromePlatform.Windows, 240)]
    [TestCase("button", ChromePlatform.MacOS, 239)]
    [TestCase("select", ChromePlatform.Linux, 239)]
    [TestCase("select", ChromePlatform.Windows, 255)]
    [TestCase("select", ChromePlatform.MacOS, 255)]
    [TestCase("textarea", ChromePlatform.Linux, 255)]
    public void TheFaceOfAStyledControlFollowsThePlatform(string name, ChromePlatform platform, int face)
    {
        var page = TableLayoutTests.Layout($"<div><{name} style='display:block;border:1px solid #000'>{(name == "select" ? "<option>" : "")}A</{name}></div>",
            Page with { ChromePlatform = platform }).Single();
        Assert.That(page.PaintBoxes.Single().Style.BackgroundColor!.Value.R * 255, Is.EqualTo(face).Within(0.001));
    }

    [Test]
    public void SizeDoesNotApplyToANumberField()
        => Assert.That(TableLayoutTests.Pdf("<input type=number size=4>", Page), Is.EqualTo(TableLayoutTests.Pdf("<input type=number>", Page)));

    // Chrome counts the characters of the longest number that the limits and the step allow.
    [TestCase("min=0 max=1000", "min=1 max=9999")]
    [TestCase("min=0 max=1000", "min=0 max=1 step=0.01")]
    [TestCase("min=-5 max=5", "min=0 max=10 step=1")]
    [TestCase("min=0 max=10 step=any", "")]
    [TestCase("min=0", "")]
    public void ANumberFieldIsAsWideAsItsLongestNumber(string limits, string same)
    {
        double Width(string attributes) => Box($"<input type=number style='padding:0' {attributes}>").Width;
        Assert.That(Width(limits), Is.EqualTo(Width(same)));
        Assert.That(Width("min=0 max=10000"), Is.GreaterThan(Width("min=0 max=1000")).And.LessThan(Width("")));
    }

    [Test]
    public void ASelectIsAsWideAsItsTransformedOptions()
        => Assert.That(Box("<select style='text-transform:uppercase;padding:0'><option>aaaa</select>").Width,
            Is.EqualTo(Box("<select style='padding:0'><option>AAAA</select>").Width));

    [Test]
    public void ABorderBoxHeightOfAFlexItemIncludesItsBorder()
    {
        var page = Layout("<div style='display:flex;align-items:flex-start'><button style='background:#123;padding:4px;height:40px'>B</button></div>");
        Assert.That(Px(page.PaintBoxes.Single().Height), Is.EqualTo(40d));
    }

    [Test]
    public void FlexItemsStretch()
    {
        var page = Layout("<div style='display:flex'><div style='height:80px'>A</div><button style='background:#123'>B</button></div>");
        Assert.That(Px(page.PaintBoxes.Single().Height), Is.EqualTo(80d));
    }

    // Chrome scrolls or clips the text inside the box, whatever its length.
    [TestCase("<input style='padding:0' value='AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA'>")]
    [TestCase("<div style='display:flex'><input value='AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA'></div>")]
    [TestCase("<input type=button style='width:30px' value='A A A A A A A A'>")]
    public void TextThatDoesNotFitItsBoxIsRefused(string html) => Assert.That(Fails(html), Is.EqualTo("FPDF1302"));

    [Test]
    public void AButtonWithAnAuthorBoxKeepsItsOutline()
        => Assert.That(Layout("<button style='display:block;background:#123;outline:3px solid blue'>A</button>").PaintBoxes.Single().Style.Outline.EffectiveWidth, Is.EqualTo(2.25));

    [Test]
    public void AGridItemWithItsOwnPlaceIsDrawn()
        => Assert.DoesNotThrow(() => Layout("<div style='display:grid;place-items:center'><input type=checkbox></div>"));

    [Test]
    public void AnUnderlineAroundAControlDoesNotReachItsText()
    {
        const string Native = "<button>A</button>";
        Assert.That(TableLayoutTests.Pdf($"<div><u>{Native}</u></div>", Page), Is.EqualTo(TableLayoutTests.Pdf($"<div>{Native}</div>", Page)));
        Assert.That(Layout("<div><u><button style='background:#123'>A</button></u></div>").Runs.Single().Style.Decoration, Is.EqualTo(TextDecoration.None));
    }

    [TestCase("<button disabled style='background:#123'>A</button>")]
    [TestCase("<div style='height:100px'><input style='padding-top:5%'></div>")]
    [TestCase("<style>input::placeholder{background:#123}</style><input style='padding:0' placeholder=A>")]
    [TestCase("<style>input::before{content:'x'}</style><input type=checkbox>")]
    [TestCase("<input type=submit style='outline:1px solid blue'>")]
    [TestCase("<input style='text-overflow:ellipsis' value=A>")]
    [TestCase("<select style='aspect-ratio:1/1;height:50px'><option>A</select>")]
    [TestCase("<textarea style='display:block;justify-self:stretch'></textarea>")]
    [TestCase("<div style='display:grid'><input type=checkbox></div>")]
    public void WhatCannotBeDrawnIsRefused(string html) => Assert.That(Fails(html), Is.EqualTo("FPDF1201"));
}
