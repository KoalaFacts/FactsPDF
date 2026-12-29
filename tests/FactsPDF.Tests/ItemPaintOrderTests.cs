using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// Chrome paints a flex item, a grid item and a float whole, one after the other, so one item's background,
/// border or text covers what another lets overflow onto it. Where items overlap, the page paints them in
/// Chrome's order; every case here was compared with Chrome 159, pixel by pixel. An overlap whose order a page
/// cannot show is refused.
/// </summary>
[TestFixture]
public sealed partial class ItemPaintOrderTests
{
    private const string Css = "<style>html,body{margin:0;padding:0}body{font-size:10pt;line-height:20pt}" +
        "div{margin:0;padding:0}.f{display:flex}.g{display:grid;grid-template-columns:40pt 40pt 40pt}" +
        // The background of each item is pure and its text half as bright, so a fill colour names both.
        ".a,.b,.c{width:40pt;height:20pt;white-space:nowrap}" +
        ".a{background:#f00;color:#800}.b{background:#0f0;color:#080}.c{background:#00f;color:#008}</style>";

    private const string Wide = "WIDEWIDEWIDEWIDE";

    private const string Items = $"<div class='a'>{Wide}</div><div class='b'>{Wide}</div><div class='c'>{Wide}</div>";

    private static readonly PdfOptions Page = new() { PageWidth = 300, PageHeight = 400, Margin = 20, Tagged = false };

    [GeneratedRegex(@"(?<r>[\d.]+) (?<g>[\d.]+) (?<b>[\d.]+) rg")]
    private static partial Regex Fill();

    // The order the page paints in: A, B and C are the backgrounds of the items, a, b and c their texts.
    private static string Painted(string body)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(Css + body, output, Page);
        var order = new StringBuilder();
        foreach (Match fill in Fill().Matches(Encoding.Latin1.GetString(output.ToArray())))
        {
            var channels = new[] { fill.Groups["r"].Value, fill.Groups["g"].Value, fill.Groups["b"].Value };
            var item = Array.FindIndex(channels, value => value != "0");
            if (item < 0 || channels.Count(value => value != "0") > 1) continue;
            order.Append((char)((channels[item] == "1" ? 'A' : 'a') + item));
        }
        return order.ToString();
    }

    private static void Refused(string body, string message)
    {
        var error = Assert.Throws<FactsPdfException>(() => Painted(body))!;
        Assert.That(error.Code, Is.EqualTo("FPDF1201"));
        Assert.That(error.Message, Does.Contain(message));
    }

    [TestCase("class='f'", "AaBbCc")]
    [TestCase("class='g'", "AaBbCc")]
    // A reversed container paints from its last item, which stands at the main start of the page.
    [TestCase("class='f' style='flex-direction:row-reverse'", "CcBbAa")]
    public void AnItemCoversWhatTheOneBeforeItLetsOverflow(string container, string order)
        => Assert.That(Painted($"<div {container}>{Items}</div>"), Is.EqualTo(order));

    [Test]
    public void FloatsPaintInDocumentOrderOnEitherSide([Values("left", "right")] string side)
        => Assert.That(Painted($"<div style='overflow:hidden'>{Items.Replace("<div ", $"<div style='float:{side}' ")}</div>"), Is.EqualTo("AaBbCc"));

    // The texts lie below their items here: on the next line, not on the item beside them.
    [TestCase("flex-wrap:wrap", "ABabCc")]
    [TestCase("flex-wrap:wrap-reverse", "CcAaBb")]
    [TestCase("flex-flow:row-reverse wrap-reverse", "CcBbAa")]
    public void LinesPaintFromTheTopOfThePage(string flow, string order)
        => Assert.That(Painted($"<div class='f' style='width:80pt;line-height:50pt;{flow}'>{Items}</div>"), Is.EqualTo(order));

    [TestCase("column", "AaBbCc")]
    [TestCase("column-reverse", "CcBbAa")]
    public void AColumnPaintsFromTheTopOfThePage(string direction, string order)
        => Assert.That(Painted($"<div class='f' style='line-height:50pt;flex-direction:{direction}'>{Items}</div>"), Is.EqualTo(order));

    [TestCase("order:3", "order:2", "order:1", "CcBbAa")]
    // Positioned items and those with a z-index come after the others, by z-index and then in order.
    [TestCase("position:relative", "", "", "BbCcAa")]
    [TestCase("z-index:2", "z-index:1", "", "CcBbAa")]
    [TestCase("order:3;z-index:0", "order:2;z-index:0", "order:1;z-index:0", "CcBbAa")]
    public void OrderAndZIndexChooseThePlaceOfAnItem(string first, string second, string third, string order)
        => Assert.That(Painted($"<div class='f'><div class='a' style='{first}'>{Wide}</div><div class='b' style='{second}'>{Wide}</div>" +
            $"<div class='c' style='{third}'>{Wide}</div></div>"), Is.EqualTo(order));

    [Test]
    public void ABoxOverflowingOntoTheNextItemIsCoveredByItsBackground()
        => Assert.That(Painted("<div class='f'><div style='width:50pt'><div class='a' style='width:90pt'>x</div></div><div class='b'>y</div></div>"),
            Is.EqualTo("AaBb"));

    // The inner container is one item of the outer one: all it paints comes before the next item.
    [Test]
    public void ItemsOfANestedContainerPaintInsideTheirOwnItem()
        => Assert.That(Painted($"<div class='f'><div style='width:60pt'><div class='f'><div class='a' style='flex-shrink:0'>{Wide}</div>" +
            $"<div class='b' style='flex-shrink:0'>{Wide}</div></div></div><div class='c'>{Wide}</div></div>"), Is.EqualTo("AaBbCc"));

    [Test]
    public void AClippedContainerClipsEveryItem()
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(Css + $"<div style='overflow:hidden;width:100pt'><div class='f' style='width:120pt'>{Items}</div></div>", output, Page);
        var pdf = Encoding.Latin1.GetString(output.ToArray());
        Assert.That(pdf.IndexOf("W n", StringComparison.Ordinal), Is.LessThan(pdf.IndexOf("1 0 0 rg", StringComparison.Ordinal)).And.GreaterThan(0));
    }

    // Without an overlap the page keeps its one layer: every box, then every text.
    [TestCase("<div class='f'><div class='a'>A</div><div class='b'>B</div></div>", "ABab")]
    [TestCase($"<div class='f'><div class='a' style='overflow:hidden'>{Wide}</div><div class='b'>B</div></div>", "ABab")]
    [TestCase($"<div class='f'><div class='a'>{Wide}</div><div style='width:150pt'>B</div></div>", "Aa")]
    public void ItemsThatDoNotOverlapStayInOneLayer(string body, string order)
        => Assert.That(Painted(body), Is.EqualTo(order));

    [Test]
    public void OverlappingItemsMakeATaggedDocumentUntaggedWithAWarning()
    {
        using var output = new MemoryStream();
        var warnings = new CssWarnings(10);
        PdfConverter.Convert(Css + $"<div class='f'>{Items}</div>", output, Page with { Tagged = true, CssWarnings = warnings });
        Assert.That(warnings.Total, Is.EqualTo(1));
        Assert.That(Encoding.Latin1.GetString(output.ToArray()), Does.Not.Contain("/StructTreeRoot"));
    }

    // Chrome paints a positioned box inside an item above all the items.
    [TestCase($"<div style='position:relative'>{Wide}</div>")]
    [TestCase($"<span style='position:relative'>{Wide}</span>")]
    public void AnOverlappingItemThatHoldsAPositionedBoxIsRefused(string inner)
        => Refused($"<div class='f'><div class='a'>{inner}</div><div class='b'>B</div></div>", "holds a positioned box");

    // Each line of the grid is a unit of its own beside every other one, so the checks between them must not multiply.
    [Test, CancelAfter(60_000)]
    public void ThousandsOfOverlappingItemsConvertInTime(CancellationToken cancellation)
    {
        var items = string.Concat(Enumerable.Repeat("<div class='n'>W</div>", 6_000));
        using var output = new MemoryStream();
        PdfConverter.Convert("<style>.n{width:3pt;white-space:nowrap;background:#eee}body{margin:0;font-size:5pt;line-height:9pt}</style>" +
            $"<div style='display:grid;grid-template-columns:repeat(40,3pt);grid-auto-rows:5pt'>{items}</div>", output,
            Page with { PageHeight = 2000 }, cancellation);
        Assert.That(output.Length, Is.GreaterThan(0));
    }

    [Test]
    public void LaterTextOnOverlappingItemsIsRefused()
        => Refused($"<div class='f' style='height:10pt'>{Items}</div><div>LATER LATER</div>", "later content of the page");

    [TestCase("<div style='column-count:2'>", "</div>", "a multi-column container")]
    [TestCase("<div><div style='display:inline-block;width:200pt'>", "</div></div>", "an inline-block")]
    public void OverlapInsideAContextThatCannotOrderItIsRefused(string open, string close, string context)
        => Refused($"{open}<div class='f'>{Items}</div>{close}", context);
}
