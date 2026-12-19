using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>display:inline-table on a table: the block table layout honours the parent first-line indent.</summary>
[TestFixture]
public sealed class InlineTableLayoutTests
{
    private static readonly PdfOptions Page = new() { PageWidth = 300, PageHeight = 400, Margin = 20, Tagged = false };

    [Test]
    public void AnInlineTableMovesRightByTheParentsFirstLineIndentAndCanOverflowThePage()
    {
        const string html = "<style>html,body{margin:0}table{display:inline-table;border-spacing:0;border-collapse:collapse}td{padding:0}</style>" +
            "<body><div style='text-indent:36pt'><table style='width:100%'><tr><td>A</td></tr></table></div>" +
            "<div><table style='width:100%'><tr><td>B</td></tr></table></div></body>";
        var document = HtmlDocumentReader.ReadTree(html, Page, default);
        var body = (BlockNode)document.Children[0];
        var panel = (BlockNode)body.Children[0];
        var table = (TableNode)panel.Children[0];
        Assert.That(table.BoxStyle.Flex.InlineTable, Is.True);
        var runs = TextLayout.Layout(document, Page, default)[0].Runs;
        Assert.Multiple(() =>
        {
            Assert.That(runs.Single(run => run.Text == "A").X, Is.EqualTo(56).Within(0.001));
            Assert.That(runs.Single(run => run.Text == "B").X, Is.EqualTo(20).Within(0.001));
        });
        using var output = new MemoryStream();
        PdfConverter.Convert(html, output, Page);
        var text = System.Text.Encoding.Latin1.GetString(output.ToArray());
        // The 36pt overflow makes Chrome print-shrink the wider layout page back to 300pt.
        Assert.That(text, Does.Contain("/MediaBox [0 0 300 400]"));
    }
}
