using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// Chrome paints a flex item, a grid item and a float whole, one after the other, so a later one's
/// background or border covers what an earlier one lets overflow onto it. A page here paints boxes
/// before text and cannot show that, so content of one item on the paint of another is refused;
/// overflow onto nothing painted, or cut by overflow:hidden, draws as before. Each case was compared with Chrome.
/// </summary>
[TestFixture]
public sealed class ItemPaintOrderTests
{
    private const string Css = "<style>html,body{margin:0;padding:0}body{font-size:10pt;line-height:20pt}" +
        "div{margin:0;padding:0}.w{white-space:nowrap}.cf:after{display:table;content:\" \";clear:both}</style>";

    private const string Wide = "WIDEWIDEWIDEWIDEWIDEWIDE";

    private static readonly PdfOptions Page = new() { PageWidth = 300, PageHeight = 400, Margin = 20, Tagged = false };

    private static List<PlacedText> Runs(string body)
        => TextLayout.Layout(HtmlDocumentReader.ReadTree(Css + body, Page, default), Page, default)
            .SelectMany(page => page.Runs).ToList();

    private static void Refused(string body)
    {
        var error = Assert.Throws<FactsPdfException>(() => Runs(body))!;
        Assert.That(error.Code, Is.EqualTo("FPDF1201"));
        Assert.That(error.Message, Does.Contain("covers the overflow"));
    }

    [Test]
    public void TextOverflowingOntoTheBackgroundOfALaterFlexItemIsRefused()
        => Refused($"<div style='display:flex'><div class='w' style='width:50pt'>{Wide}</div>" +
            "<div style='width:150pt;background:#eee'>B</div></div>");

    [Test]
    public void TextOverflowingOntoTheBackgroundOfALaterGridItemIsRefused()
        => Refused($"<div style='display:grid;grid-template-columns:50pt 150pt'><div class='w'>{Wide}</div>" +
            "<div style='background:#eee'>B</div></div>");

    [Test]
    public void TextOverflowingOntoTheBackgroundOfALaterFloatIsRefused()
        => Refused($"<div class='cf'><div class='w' style='float:left;width:50pt'>{Wide}</div>" +
            "<div style='float:left;width:150pt;background:#eee'>B</div></div>");

    [Test]
    public void TextOverflowingOntoTheBorderOfALaterItemIsRefused()
        => Refused($"<div style='display:flex'><div class='w' style='width:50pt'>{Wide}</div>" +
            "<div style='width:20pt;border-left:2pt solid #000'>B</div></div>");

    [Test]
    public void TextOverflowingOntoAnItemThatPaintsNothingIsDrawn()
    {
        var runs = Runs($"<div style='display:flex'><div class='w' style='width:50pt'>{Wide}</div><div style='width:150pt'>B</div></div>");
        Assert.That(runs.Select(run => run.Text), Is.EquivalentTo(new[] { Wide, "B" }));
    }

    // In a reversed row Chrome covers the later item's text with the earlier item's background.
    [Test]
    public void TextOverflowingOntoTheBackgroundOfAnEarlierItemIsRefused()
        => Refused("<div style='display:flex;flex-direction:row-reverse'><div style='width:100pt;background:#eee'>A</div>" +
            $"<div class='w' style='width:50pt'>{Wide}</div></div>");

    [Test]
    public void OverflowCutByOverflowHiddenIsDrawn()
    {
        var runs = Runs($"<div style='display:flex'><div class='w' style='width:50pt;overflow:hidden'>{Wide}</div>" +
            "<div style='width:150pt;background:#eee'>B</div></div>");
        Assert.That(runs.Select(run => run.Text), Does.Contain("B"));
    }

    // The wide box is relatively positioned, so Chrome paints it above the second item; in another
    // container it would lie below. Neither order is the one a page here paints in every case.
    [TestCase("position:relative;z-index:1")]
    [TestCase("")]
    public void ABoxOverflowingOntoTheBoxOfAnotherItemIsRefused(string style)
    {
        var error = Assert.Throws<FactsPdfException>(() => Runs("<div style='display:flex'><div style='width:50pt'>" +
            $"<div style='width:120pt;height:6pt;background:#808;{style}'></div></div><div style='width:100pt;padding-top:10pt;background:#ff0'>B</div></div>"))!;
        Assert.That(error.Code, Is.EqualTo("FPDF1201"));
        Assert.That(error.Message, Does.Contain("lies on one of another"));
    }

    [Test]
    public void ABoxCutByOverflowHiddenIsDrawn()
    {
        var runs = Runs("<div style='display:flex'><div style='width:50pt;overflow:hidden'>" +
            "<div style='width:120pt;height:6pt;background:#808'></div></div><div style='width:100pt;background:#ff0'>B</div></div>");
        Assert.That(runs.Select(run => run.Text), Is.EquivalentTo(new[] { "B" }));
    }

    [Test]
    public void ItemsThatKeepTheirTextInsideAreDrawn()
    {
        var runs = Runs("<div style='display:flex'><div style='width:100pt;background:#ddd'>A</div>" +
            "<div style='width:100pt;background:#eee'>B</div></div>" +
            "<div style='display:flex;flex-direction:column'><div style='background:#ddd'>C</div><div style='background:#eee'>D</div></div>");
        Assert.That(runs, Has.Count.EqualTo(4));
    }
}
