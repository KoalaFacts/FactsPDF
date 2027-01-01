using NUnit.Framework;

namespace FactsPDF.Tests;

// q is inline text wrapped in the English quotation marks of the HTML user-agent sheet
// (quotes:auto): curly double quotes outside, curly single quotes for every nested q. Normal
// text in the built-in ASCII-only font gets the ASCII marks instead (R5cf). Before, q failed
// FPDF1102.
[TestFixture]
public sealed class QuoteElementTests
{
    private static readonly PdfOptions BuiltIn = new() { Tagged = false, PageWidth = 260, PageHeight = 300, Margin = 12 };

    private static readonly PdfOptions Supplied = BuiltIn with
    {
        Fonts = [PdfFont.FromBytes(FontFixture.Create(quotationMarks: true))],
        BoldFonts = [PdfFont.FromBytes(FontFixture.Create(quotationMarks: true))],
    };

    private static byte[] Pdf(string html, PdfOptions options)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(html, output, options);
        return output.ToArray();
    }

    [TestCase("<p>AB <q>WA</q> B</p>", "<p>AB <span>“WA”</span> B</p>")]
    [TestCase("<p><q>A <q>B</q> W</q></p>", "<p>“A ‘B’ W”</p>")]
    [TestCase("<p><q>A <q>B <q>W</q></q></q></p>", "<p>“A ‘B ‘W’’”</p>")]
    [TestCase("<q>AB</q> A", "<span>“AB”</span> A")]
    [TestCase("<p><q cite='https://example.com/x' id=a class=b lang=en>AB</q></p>", "<p>“AB”</p>")]
    [TestCase("<ul><li><q>AB</q></li></ul>", "<ul><li>“AB”</li></ul>")]
    [TestCase("<p><q></q></p>", "<p>“”</p>")]
    // The marks join the q's own text runs, so an oracle spells the q as a span holding them.
    public void SuppliedFontsGetCurlyMarks(string html, string oracle)
        => Assert.That(Pdf(html, Supplied), Is.EqualTo(Pdf(oracle, Supplied)));

    [TestCase("<p>She said <q>pay by Friday</q>.</p>", "<p>She said <span>\"pay by Friday\"</span>.</p>")]
    [TestCase("<p><q>Outer <q>inner</q> end</q></p>", "<p>\"Outer 'inner' end\"</p>")]
    [TestCase("<div><q>Anonymous</q> text</div>", "<div><span>\"Anonymous\"</span> text</div>")]
    public void TheBuiltInFontGetsAsciiMarks(string html, string oracle)
        => Assert.That(Pdf(html, BuiltIn), Is.EqualTo(Pdf(oracle, BuiltIn)));

    [Test]
    public void MarksTakeTheQuoteElementsStyle()
        => Assert.That(Pdf("<style>q{color:#c00;font-weight:bold}</style><p>AB <q>W</q> A</p>", Supplied),
            Is.EqualTo(Pdf("<p>AB <span style='color:#c00;font-weight:bold'>“W”</span> A</p>", Supplied)));

    [Test]
    public void TableCellQuotesRenderLikeText()
    {
        static string Table(string cell) =>
            // The 236pt column fills the page content box, so the user-agent body margin is zeroed.
            $"<style>body{{margin:0}}</style><table><colgroup><col style='width:236pt'></colgroup><tbody><tr><td>{cell}</td></tr></tbody></table>";
        Assert.That(Pdf(Table("<q>AB</q>"), Supplied), Is.EqualTo(Pdf(Table("“AB”"), Supplied)));
    }

    // Chrome's quotes-custom, quotes-none, quotes-open-close and quotes-unbalanced probes: the quotes property
    // picks the marks (the last pair repeats below the pairs given), none prints none, and q elements and
    // open-quote/close-quote content share one depth, which no-open-quote deepens silently and a close quote
    // at depth zero leaves alone. Generated text paints as its own runs, as an inline element's text does
    // (its style does not carry the paragraph's margins), so the oracles spell those runs as spans.
    [TestCase("<style>q{quotes:'<' '>' '[' ']'}</style><p><q>a <q>b <q>c</q></q></q></p>", "<p>&lt;a [b [c]]&gt;</p>")]
    [TestCase("<style>q{quotes:none}</style><p><q>none</q></p>", "<p>none</p>")]
    [TestCase("<style>p{quotes:'(' ')'}</style><p><q>inherited</q></p>", "<p>(inherited)</p>")]
    [TestCase("<style>p.c::before{content:open-quote}p.c::after{content:close-quote}p.n::before{content:no-open-quote 'x'}p.n::after{content:close-quote}</style><p class='c'>Quoted</p><p class='n'>Counted</p>",
        "<p><span>\"</span>Quoted<span>\"</span></p><p><span>x</span>Counted<span>\"</span></p>")]
    [TestCase("<style>span.o::before{content:open-quote}span.c::after{content:close-quote}</style><p><span class='o'>one</span> <span class='o'>two</span> <span class='c'>three</span> <span class='c'>four</span> <span class='c'>five</span></p>",
        "<p><span>\"one</span> <span>'two</span> <span>three'</span> <span>four\"</span> <span>five</span></p>")]
    [TestCase("<p lang='fr' style='quotes:\"<<\" \">>\"'><q>fr</q></p>", "<p>&lt;&lt;fr&gt;&gt;</p>")]
    public void QuotesPropertyAndQuoteContentMatchChrome(string html, string oracle)
        => Assert.That(Pdf(html, BuiltIn), Is.EqualTo(Pdf(oracle, BuiltIn)));

    [TestCase("<p lang='fr'><q>fr</q></p>", "FPDF1103")]
    [TestCase("<style>p::before{content:open-quote}</style><p lang='de'>de</p>", "FPDF1103")]
    [TestCase("<pre><q><p>Block</p></q></pre>", "FPDF1101")]
    [TestCase("<p><q><em>Open</p>B", "FPDF1101")]
    [TestCase("<q href='x'>A</q>", "FPDF1103")]
    [TestCase("<ruby>A</ruby>", "FPDF1102")]
    public void UnsupportedUsesStillFail(string html, string code)
    {
        using var output = new MemoryStream();
        var ex = Assert.Throws<FactsPdfException>(() => PdfConverter.Convert(html, output, BuiltIn))!;
        Assert.Multiple(() =>
        {
            Assert.That(ex.Code, Is.EqualTo(code));
            Assert.That(output.Length, Is.Zero);
        });
    }
}
