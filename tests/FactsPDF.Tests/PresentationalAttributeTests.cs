using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// Legacy HTML attributes: one that changes the page in Chrome prints as the CSS it stands for, below every author
/// declaration, and one without a meaning on its element prints nothing. Expected values read from Chrome 159.
/// </summary>
[TestFixture]
public sealed class PresentationalAttributeTests
{
    private static readonly PdfOptions Page = new() { Tagged = false, PageWidth = 240, PageHeight = 300, Margin = 20 };

    private static byte[] Draw(string html)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(html, output, Page);
        return output.ToArray();
    }

    private const string Cells = "<tr><td>A B<td>A<br>B</table>";

    [TestCase("<table><tr><td scope=col abbr=x headers=h axis=x>A</table>", "<table><tr><td>A</table>")]
    [TestCase("<table summary=s cols=2 nowrap valign=top hspace=9 vspace=9>" + Cells, "<table>" + Cells)]
    [TestCase("<table><tr rules=all frame=box cols=2><td scope=row char=. charoff=2>A</table>", "<table><tr><td>A</table>")]
    [TestCase("<div name=a width=100 height=20 bgcolor=red valign=top border=1 color=red nowrap>A</div>", "<div>A</div>")]
    [TestCase("<p cite=x datetime=x for=x href=x src=x alt=x clear=all content=x>A</p>", "<p>A</p>")]
    public void AnAttributeWithoutAMeaningOnItsElementChangesNothing(string html, string plain) =>
        Assert.That(Draw(html), Is.EqualTo(Draw(plain)));

    [TestCase("<table bgcolor=#fc0>" + Cells, "<table style='background-color:#fc0'>" + Cells)]
    [TestCase("<table><tr bgcolor=ccc><td bgcolor=Silver>A<td>B</table>", "<table><tr style='background-color:#0c0c0c'><td style='background-color:#c0c0c0'>A<td>B</table>", TestName = "three digits without a hash are one byte each")]
    [TestCase("<table><tr valign=top><td>A<td valign=bottom>A<td>A<br>B</table>", "<table><tr style='vertical-align:top'><td>A<td style='vertical-align:bottom'>A<td>A<br>B</table>")]
    [TestCase("<table width=40><tr><td nowrap>A B A B A B</table>", "<table width=40><tr><td style='white-space:nowrap'>A B A B A B</table>")]
    [TestCase("<table border=3 bordercolor=red>" + Cells, "<table border=3 style='border-style:solid;border-color:red'><tr><td style='border-style:solid;border-color:red'>A B<td style='border-style:solid;border-color:red'>A<br>B</table>")]
    [TestCase("<p><font color=#06c size=5>A</font> <font size=-1>B</font></p>", "<p><span style='color:#06c;font-size:x-large'>A</span> <span style='font-size:small'>B</span></p>")]
    [TestCase("<body leftmargin=30 topmargin=10><p>A</body>", "<body style='margin:10px 30px'><p>A</body>")]
    [TestCase("<ul align=right><li>A</ul>", "<ul style='text-align:right'><li>A</ul>")]
    public void AnAttributeWithAMeaningPrintsAsItsCss(string html, string css) => Assert.That(Draw(html), Is.EqualTo(Draw(css)));

    [TestCase("<style>td{background:#fff;vertical-align:top}</style><table><tr><td bgcolor=red valign=bottom>A<td>A<br>B</table>",
        "<style>td{background:#fff;vertical-align:top}</style><table><tr><td>A<td>A<br>B</table>")]
    public void AuthorCssWins(string html, string css) => Assert.That(Draw(html), Is.EqualTo(Draw(css)));

    [TestCase("<table rules=all><tr><td>A</table>")]
    [TestCase("<table background=a.png><tr><td>A</table>")]
    [TestCase("<hr color=red>")]
    public void AnAttributeThatIsNotModelledFails(string html) =>
        Assert.That(Assert.Throws<FactsPdfException>(() => Draw(html))!.Code, Is.EqualTo("FPDF1103"));

    // Bootstrap's rule: the opacity of one flat colour is the alpha of that colour.
    [TestCase("<hr style='border:0;height:3px;background:#f00;opacity:.4'>", "<hr style='border:0;height:3px;background:rgba(255,0,0,.4)'>")]
    [TestCase("<hr style='border:0;border-top:3px solid;color:#00f;opacity:.4'>", "<hr style='border:0;border-top:3px solid rgba(0,0,255,.4);color:#00f'>")]
    public void ARuleTakesItsOpacityInItsColour(string html, string css) => Assert.That(Draw(html), Is.EqualTo(Draw(css)));

    [TestCase("<style>td{opacity:.5;box-shadow:0 0 3px red}table td{opacity:1;box-shadow:none}</style><table><tr><td>A</table>", TestName = "a later rule takes it back")]
    [TestCase("<style>td{box-shadow:inset 0 0 0 99px transparent}</style><table><tr><td>A</table>", TestName = "a shadow without a colour")]
    [TestCase("<style>.x{opacity:.5}</style><table><tr><td>A<span class=x style='display:none'>B</span></table>", TestName = "a hidden element")]
    public void AnEffectThatShowsNothingIsAccepted(string html) => Assert.That(Draw(html), Is.EqualTo(Draw("<table><tr><td>A</table>")));

    [TestCase("<hr style='height:9px;background:#f00;opacity:.4'>", TestName = "borders on a background need a group")]
    [TestCase("<table><tr><td style='opacity:.5'>A</table>", TestName = "a cell that fades")]
    public void AnEffectThatCannotBePaintedStillFails(string html) =>
        Assert.That(Assert.Throws<FactsPdfException>(() => Draw(html))!.Code, Is.EqualTo("FPDF1201"));

    // A page drawn as a sheet on screen has padding on html that its print rules take back.
    [Test]
    public void PaddingOnHtmlIsRefusedOnlyWhenItApplies()
    {
        Assert.That(Draw("<style>html{padding:36pt}@media print{html{padding:0}}</style><p>A</p>"), Is.EqualTo(Draw("<p>A</p>")));
        Assert.That(Assert.Throws<FactsPdfException>(() => Draw("<style>html{padding:0}@media print{html{padding:36pt}}</style><p>A</p>"))!.Code, Is.EqualTo("FPDF1201"));
    }

    // Without a background on html the one on body is the page's, and its corners round nothing.
    [TestCase("background:#fde", "background:#fde;border-radius:30px", true)]
    [TestCase("border:4px solid #08f", "border:4px solid #08f;border-radius:30px", false)]
    public void TheCornersOfBodyShowOnlyOnItsOwnPaint(string square, string round, bool same) =>
        Assert.That(Draw($"<body style='{round}'><p>A</p>").AsSpan().SequenceEqual(Draw($"<body style='{square}'><p>A</p>")), Is.EqualTo(same));

    // The parser moves a br that is directly in a table, a row group or a row to just before the table.
    [TestCase("X<table><br><tr><td>A</td></tr><br><tr><br><td>B</td></tr></table>Y", "X<br><br><br><table><tr><td>A</td></tr><tr><td>B</td></tr></table>Y")]
    [TestCase("<table><tr><td>Q<table><br><tr><td>A<br>B</td></tr></table></td></tr></table>", "<table><tr><td>Q<br><table><tr><td>A<br>B</td></tr></table></td></tr></table>")]
    public void ALineBreakDirectlyInATableMovesBeforeIt(string html, string moved) => Assert.That(Draw(html), Is.EqualTo(Draw(moved)));

    [TestCase("<table>")]
    [TestCase("<table><svg></table></svg>", TestName = "an end tag inside svg that closes no table")]
    public void LineBreaksMovedOutOfATableAreBounded(string table) =>
        Assert.That(() => Draw(table + string.Concat(Enumerable.Repeat("<br>", 20_000)) + "<tr><td>A</table>"), Throws.InstanceOf<FactsPdfException>());

    [Test]
    public void AHiddenImageNeedsNoSource()
    {
        Assert.That(Draw("<p>A</p><img hidden alt=''><img style='display:none' src=''>"), Is.EqualTo(Draw("<p>A</p>")));
        Assert.That(Assert.Throws<FactsPdfException>(() => Draw("<p>A</p><img alt=''>"))!.Code, Is.EqualTo("FPDF1103"));
    }
}
