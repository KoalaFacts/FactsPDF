using System.Text;
using NUnit.Framework;

namespace FactsPDF.Tests;

[TestFixture]
public sealed class ListMarkerStyleTests
{
    private static readonly PdfOptions Page = new() { PageWidth = 300, PageHeight = 140, Margin = 20 };

    private static List<LayoutPage> Layout(string html, PdfOptions? options = null)
    {
        var actual = options ?? Page;
        return TextLayout.Layout(HtmlDocumentReader.ReadTree(html, actual, default), actual, default);
    }

    private static byte[] Pdf(string html, PdfOptions? options = null)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(html, output, options ?? Page);
        return output.ToArray();
    }

    private static void Fails(string html, string code, PdfOptions? options = null)
    {
        using var output = new MemoryStream();
        output.Write("sentinel"u8);
        output.Position = 2;
        var error = Assert.Throws<FactsPdfException>(() => PdfConverter.Convert(html, output, options ?? Page));
        Assert.That(error!.Code, Is.EqualTo(code));
        Assert.That(error.SourceOffset, Is.GreaterThanOrEqualTo(0));
        Assert.That(output.ToArray(), Is.EqualTo("sentinel"u8.ToArray()));
        Assert.That(output.Position, Is.EqualTo(2));
    }

    [TestCase("lower-alpha", "a.", "z.", "aa.")]
    [TestCase("upper-alpha", "A.", "Z.", "AA.")]
    public void AlphabeticMarkersAreRealMeasuredPdfGlyphs(string kind, string first, string twentySixth, string twentySeventh)
    {
        var html = "<ol style='list-style-type:" + kind + "'>" +
            string.Concat(Enumerable.Range(1, 27).Select(i => "<li>Entry" + i + "</li>")) + "</ol>";
        var page = Layout(html, Page with { PageHeight = 3000 })[0];
        var runs = page.Runs;
        var markers = runs.Where(r => r.Text.EndsWith('.')).ToArray();
        Assert.That(markers, Has.Length.EqualTo(27));
        Assert.That(markers[0].Text, Is.EqualTo(first));
        Assert.That(markers[25].Text, Is.EqualTo(twentySixth));
        Assert.That(markers[26].Text, Is.EqualTo(twentySeventh));
        Assert.That(runs.Single(r => r.Text == "Entry27").X, Is.EqualTo(56).Within(0.000001)); // 20 page + 6 body + 30 (40px) list padding
        // The marker box "aa. " (28.8pt in the built-in font, rounded up to 1/64 px) ends at the item's x of 56.
        Assert.That(markers[26].X, Is.EqualTo(56 - ListLayout.Ceil64(28.8)).Within(0.000001));
        Assert.That(Pdf(html, Page with { PageHeight = 3000 }).AsSpan(0, 4).SequenceEqual("%PDF"u8), Is.True);
    }

    [TestCase("lower-roman", "i.", "iv.", "ix.", "xiv.")]
    [TestCase("upper-roman", "I.", "IV.", "IX.", "XIV.")]
    public void RomanMarkersUseSubtractiveNumberingAndKeepOneMarkerPerItem(
        string kind, string one, string four, string nine, string fourteen)
    {
        var html = "<ol style='list-style-type:" + kind + "'>" +
            string.Concat(Enumerable.Range(1, 14).Select(i => "<li>Row" + i + "</li>")) + "</ol>";
        var pages = Layout(html, Page with { PageHeight = 95 });
        var markers = pages.SelectMany(p => p.Runs).Where(r => r.Text.EndsWith('.'))
            .Select(r => r.Text).ToArray();
        Assert.That(pages.Count, Is.GreaterThan(2));
        Assert.That(markers, Has.Length.EqualTo(14));
        Assert.That(markers[0], Is.EqualTo(one));
        Assert.That(markers[3], Is.EqualTo(four));
        Assert.That(markers[8], Is.EqualTo(nine));
        Assert.That(markers[13], Is.EqualTo(fourteen));
        Assert.That(Pdf(html, Page with { PageHeight = 95 }).Length, Is.GreaterThan(300));
    }

    // Chrome's ::marker has text-transform:none (li-uppercase probe: lower-alpha in an uppercase list prints
    // "a."), so the item's transform never reaches the generated marker string.
    [TestCase("<ol style='list-style-type:lower-alpha;text-transform:uppercase'><li>A</li></ol>", "a.")]
    [TestCase("<ol style='list-style-type:upper-roman;text-transform:lowercase'><li>i</li></ol>", "I.")]
    [TestCase("<ol style='list-style-type:lower-roman;text-transform:capitalize'><li>A</li><li>A</li></ol>", "i.", "ii.")]
    public void ItemTextTransformDoesNotChangeTheMarker(string html, params string[] expected)
    {
        var fonts = Page with
        {
            Fonts = [PdfFont.FromBytes(FontFixture.Create(listCaseMarkers: true))]
        };
        var page = Layout(html, fonts).Single();
        Assert.That(page.Runs.Where(r => r.Text.EndsWith('.')).Select(r => r.Text), Is.EqualTo(expected));
        Assert.That(page.Runs.Where(r => r.Text.EndsWith('.')).Select(r => r.Style.Transform), Is.All.EqualTo(TextTransform.None));
    }

    [Test]
    public void DefaultDecimalAndDiscRemainByteIdenticalToExplicitStyle()
    {
        Assert.That(Pdf("<ol style='list-style-type:decimal'><li>A</li><li>B</li></ol>"),
            Is.EqualTo(Pdf("<ol><li>A</li><li>B</li></ol>")));
        Assert.That(Pdf("<ul style='list-style-type:disc'><li>A</li><li>B</li></ul>"),
            Is.EqualTo(Pdf("<ul><li>A</li><li>B</li></ul>")));
    }

    [Test]
    public void CascadeImportantAndInlineStyleProduceSameRealPdf()
    {
        var source = "<style>ol {list-style-type:upper-alpha!important}</style>" +
            "<ol style='list-style-type:lower-alpha'><li>First</li><li>Second</li></ol>";
        var expected = "<ol style='list-style-type:upper-alpha'><li>First</li><li>Second</li></ol>";
        Assert.That(Pdf(source), Is.EqualTo(Pdf(expected)));
        Assert.That(Layout(source)[0].Runs.Where(r => r.Text.EndsWith('.'))
            .Select(r => r.Text), Is.EqualTo(new[] { "A.", "B." }));
    }

    [Test]
    public void ItemsCanOverrideInheritedKindAndNestedListsMayInherit()
    {
        var source = "<ol style='list-style-type:lower-alpha'>" +
            "<li>A<ul style='list-style-type:inherit'><li>B</li></ul></li>" +
            "<li style='list-style-type:initial'>C</li>" +
            "<li style='list-style-type:unset'>D</li></ol>";
        var pages = Layout(source, Page with { PageHeight = 3000 });
        var runs = pages.SelectMany(p => p.Runs).Select(r => r.Text).ToArray();
        Assert.That(runs.Where(x => x.EndsWith('.')),
            Is.EqualTo(new[] { "a.", "a.", "c." }));
        Assert.That(pages.Sum(p => p.Discs.Count), Is.EqualTo(1));
        Assert.That(Pdf(source).Length, Is.GreaterThan(300));
    }

    [Test]
    public void NoneSuppressesOnlyMarkersWhilePreservingReportItemIndent()
    {
        const string source = "<ol style='list-style-type:none'><li>A</li><li>B</li></ol>";
        var pages = Layout(source);
        Assert.That(pages.SelectMany(p => p.Runs).Select(r => r.Text), Is.EqualTo(new[] { "A", "B" }));
        Assert.That(pages.SelectMany(p => p.Runs).Select(r => r.X),
            Is.All.EqualTo(56).Within(0.000001)); // 20 page + 6 body + 30 list padding, with or without a marker
        Assert.That(pages.Sum(p => p.Discs.Count), Is.Zero);
        Assert.DoesNotThrow(() => Pdf(source, Page with { MaxDisplayCommands = 2 }));
        Fails("<ol><li>A</li><li>B</li></ol>", "FPDF1401", Page with { MaxDisplayCommands = 2 });
    }

    [Test]
    public void ListStyleOnOneItemDoesNotRenumberOrModifyItsSiblings()
    {
        var source = "<ol><li>A</li><li style='list-style-type:none'>B</li>" +
            "<li style='list-style-type:upper-roman'>C</li><li>D</li></ol>";
        var pages = Layout(source);
        Assert.That(pages.SelectMany(p => p.Runs).Where(r => r.Text.EndsWith('.'))
            .Select(r => r.Text), Is.EqualTo(new[] { "1.", "III.", "4." }));
        Assert.That(Pdf(source).Length, Is.GreaterThan(300));
    }

    // Chrome's type-upper-roman probe: 3999 is the last roman ordinal; 4000, 0 and -1 print in decimal.
    [Test]
    public void RomanOutsideItsRangeFallsBackToDecimalLikeChrome()
    {
        Assert.That(ListMarkerTypes.MarkerText(ListMarkerKind.UpperRoman, 3999, 1), Is.EqualTo("MMMCMXCIX. "));
        Assert.That(ListMarkerTypes.MarkerText(ListMarkerKind.LowerAlpha, 27, 1), Is.EqualTo("aa. "));
        Assert.That(ListMarkerTypes.MarkerText(ListMarkerKind.UpperRoman, 4000, 20), Is.EqualTo("4000. "));
        Assert.That(ListMarkerTypes.MarkerText(ListMarkerKind.LowerRoman, 0, 20), Is.EqualTo("0. "));
        Assert.That(ListMarkerTypes.MarkerText(ListMarkerKind.LowerRoman, -1, 20), Is.EqualTo("-1. "));
    }


    [TestCase("circle", "Circle", " c S Q")]
    [TestCase("square", "Square", " re f Q")]
    public void HollowAndSquareVectorMarkersPaintInRealMultipagePdfs(
        string value, string expectedKind, string paintTerminator)
    {
        var options = Page with { PageHeight = 95 };
        var kind = Enum.Parse<ListMarkerKind>(expectedKind);
        var html = "<ul style='list-style-type:" + value + ";color:#28557a'>" +
            string.Concat(Enumerable.Range(1, 18).Select(i => "<li>Entry" + i + "</li>")) + "</ul>";
        var pages = Layout(html, options);
        var markers = pages.SelectMany(p => p.Discs).ToArray();
        var body = pages.SelectMany(p => p.Runs)
            .Where(r => r.Text.StartsWith("Entry", StringComparison.Ordinal)).ToArray();
        Assert.That(pages.Count, Is.GreaterThan(2));
        Assert.That(markers, Has.Length.EqualTo(18));
        Assert.That(markers.Select(m => m.Kind), Is.All.EqualTo(kind));
        // C13 symbol side (ListLayout): ascent round(0.8 * 12pt * 4/3) = 13px, two thirds 8px, side
        // (8 + 1) / 2 = 4px = 3pt, so the radius is 1.5pt.
        Assert.That(markers.All(m => Math.Abs(m.Radius - 1.5) < 0.000001), Is.True);
        Assert.That(body, Has.Length.EqualTo(18));
        Assert.That(body.Select(r => r.X).Distinct().Count(), Is.EqualTo(1));
        Assert.That(markers.All(m => m.X + m.Radius < body[0].X - 3), Is.True);
        var pdf = Encoding.ASCII.GetString(Pdf(html, options));
        Assert.That(pdf.Split(paintTerminator, StringSplitOptions.None).Length - 1, Is.EqualTo(18));
        Assert.That(pdf, Does.Contain("%PDF-1.7"));
        if (kind == ListMarkerKind.Circle)
            Assert.That(pdf, Does.Contain(" RG ").And.Contain(" w "));
    }

    [Test]
    public void CircleAndSquareParticipateInCascadeInheritanceAndOneItemOverrides()
    {
        const string source = "<style>ul {list-style-type:circle!important}</style>" +
            "<ul style='list-style-type:square'><li>A</li><li style='list-style-type:square'>B</li>" +
            "<li style='list-style-type:initial'>C</li><li style='list-style-type:inherit'>D</li></ul>";
        var shapes = Layout(source).SelectMany(p => p.Discs).ToArray();
        Assert.That(shapes.Select(m => m.Kind),
            Is.EqualTo(new[] { ListMarkerKind.Circle, ListMarkerKind.Square, ListMarkerKind.Disc, ListMarkerKind.Circle }));
        Assert.That(Pdf(source).Length, Is.GreaterThan(300));
        var none = "<ul style='list-style-type:square'><li style='list-style-type:none'>A</li></ul>";
        Assert.That(Layout(none).Sum(p => p.Discs.Count), Is.Zero);
    }

    [Test]
    public void VectorMarkerPaintUsesTheSameDisplayCommandBudgetAndRecoversAfterFailure()
    {
        Fails("<ul style='list-style-type:circle'><li>A</li></ul>", "FPDF1401",
            Page with { MaxDisplayCommands = 1 });
        Fails("<ul style='list-style-type:square'><li>A</li></ul>", "FPDF1401",
            Page with { MaxDisplayCommands = 1 });
        Assert.That(Pdf("<ul style='list-style-type:circle'><li>A</li></ul>").Length, Is.GreaterThan(300));
    }

    [Test]
    public void InvalidValuesContextsAndUnmatchedRulesFailWithoutClobberingOutput()
    {
        Fails("<ol style='list-style-type:diamond'><li>A</li></ol>", "FPDF1202");
        Fails("<ul style='list-style-type:lower-alpha upper-alpha'><li>A</li></ul>", "FPDF1202");
        Fails("<li style='list-style-type:100'>A</li>", "FPDF1202");
        Fails("<table><tr><td style='list-style-position:inside'>A</td></tr></table>", "FPDF1201");
        Fails("<ol style='list-style:disc inside outside'><li>A</li></ol>", "FPDF1202");
        Fails("<style>.unused {list-style-type:diamond}</style><ol><li>A</li></ol>", "FPDF1202");
        Fails("<ol style='list-style-type:circle square'><li>A</li></ol>", "FPDF1202");
    }

    [Test]
    public void StyleInheritsWithoutChangingUnstyledNestedListDefaults()
    {
        var source = "<ol style='list-style-type:lower-alpha'><li>A<ul><li>B</li></ul></li></ol>";
        var actual = Layout(source);
        Assert.That(actual.SelectMany(p => p.Runs).Where(r => r.Text.EndsWith('.'))
            .Select(r => r.Text), Is.EqualTo(new[] { "a." }));
        Assert.That(actual.Sum(p => p.Discs.Count), Is.EqualTo(1));
        Assert.That(Pdf(source).Length, Is.GreaterThan(300));
    }

    [Test]
    public void MarkerStylesArePreservedInFragmentLayoutContainers()
    {
        const string style = "<style>li::marker{content:'X ';color:#c00}</style>";
        var cases = new[]
        {
            style + "<p>A <span style='display:inline-block'><ul style='margin:0'><li>B</li></ul></span></p>",
            style + "<table><tr><td><ul><li>B</li></ul></td></tr></table>",
            style + "<div style='display:flex'><ul><li>B</li></ul></div>",
            style + "<div style='display:grid'><ul><li>B</li></ul></div>",
            style + "<div style='column-count:2'><ul><li>B</li></ul><div>C</div></div>",
        };
        foreach (var html in cases)
        {
            var marker = Layout(html, Page with { PageHeight = 400 })[0].Runs.Single(r => r.Text.Trim() == "X");
            Assert.That(marker.Style.Color, Is.EqualTo(new Rgb(0.8, 0, 0)), html);
        }
    }

    [Test]
    public void MarkerMeasureCountsWordSpacing()
    {
        const string plain = "<ol style='list-style-type:\"A B \";padding-left:40pt'><li>Item</li></ol>";
        const string spaced = "<style>li::marker{word-spacing:12pt}</style>" + plain;
        var plainMarker = Layout(plain)[0].Runs.First(r => r.Text.TrimEnd() == "A B");
        var spacedMarker = Layout(spaced)[0].Runs.First(r => r.Text.TrimEnd() == "A B");
        Assert.That(spacedMarker.X, Is.LessThanOrEqualTo(plainMarker.X - 12 + 1e-6));
    }

    [Test]
    public void NonCounterMarkerContentWorksOnListItemWithValueAttribute()
    {
        const string html = "<style>li.attr::marker{content:attr(data-label)}li.quote::marker{content:open-quote}</style>" +
            "<ol><li class='attr' value='3' data-label='Step'>One</li><li class='quote' value='5'>Two</li></ol>";
        var texts = Layout(html)[0].Runs.Select(r => r.Text).ToList();
        Assert.That(texts, Does.Contain("Step"));
        Assert.That(texts, Does.Contain("\""));
        Fails("<style>li::marker{content:counter(list-item)}</style><ol><li value='3'>One</li></ol>", "FPDF1201");
    }
}
