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

    [Test]
    public void SizeDoesNotApplyToANumberField()
        => Assert.That(TableLayoutTests.Pdf("<input type=number size=4>", Page), Is.EqualTo(TableLayoutTests.Pdf("<input type=number>", Page)));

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
    public void WhatCannotBeDrawnIsRefused(string html) => Assert.That(Fails(html), Is.EqualTo("FPDF1201"));
}
