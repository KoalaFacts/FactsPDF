using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// cursor, pointer-events, user-select and resize only change how a screen reacts to a
/// pointer; a PDF page has none. speak (aural rendering, as icon-font stylesheets write it)
/// is dropped likewise, as are text-decoration-skip-ink at auto or none and font-synthesis:none,
/// which ask for no ink skipping or face synthesis (the renderer does neither), and the legacy
/// text-decoration-skip (and -webkit-) at none, auto or objects, since no atomic inline can sit
/// in a line, and font-kerning (with a font that has no kerning data nothing changes). quotes at
/// auto, none, match-parent or pairs of strings changes nothing on a page without q elements or
/// quote content (see QuoteElementTests for the marks it picks). The
/// font-synthesis longhands (-weight, -style, -small-caps, -position) accept none like the
/// shorthand. Every keyword value of them (and a CSS-wide keyword) is
/// validated and dropped, so the page renders byte-identical to the page without them.
/// Any other value (an image, a number, several components) fails with FPDF1202.
/// </summary>
[TestFixture]
public sealed class InteractionOnlyCssTests
{
    private static readonly PdfOptions Page = new() { PageWidth = 300, PageHeight = 400, Margin = 20 };

    private static byte[] Pdf(string html)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(html, output, Page);
        return output.ToArray();
    }

    private static string Report(string declarations) =>
        $"<style>h2{{{declarations}}} .box{{width:200pt;border:1pt solid #333;{declarations}}} .unused{{{declarations}}}</style>" +
        "<h2 style='font-weight:normal'>Invoice</h2>" +
        $"<div class='box'><p style='{declarations}'>Paid in full</p></div>" +
        $"<table style='width:200pt'><colgroup><col style='width:200pt'></colgroup><tbody><tr><td style='{declarations}'>Total</td></tr></tbody></table>" +
        $"<ul><li style='{declarations}'>Line <a href='https://example.com/' style='{declarations}'>item</a></li></ul>";

    [TestCase("cursor:pointer")]
    [TestCase("cursor:auto;cursor:default;cursor:not-allowed;cursor:nwse-resize;cursor:zoom-out")]
    [TestCase("pointer-events:none")]
    [TestCase("pointer-events:auto;pointer-events:visiblePainted")]
    [TestCase("user-select:none")]
    [TestCase("user-select:text;user-select:all;user-select:auto")]
    [TestCase("resize:none;resize:both;resize:vertical")]
    [TestCase("CURSOR:Pointer;User-Select:NONE")]
    [TestCase("cursor:inherit;pointer-events:initial;user-select:unset;resize:inherit")]
    [TestCase("cursor:pointer!important;user-select:none !important")]
    [TestCase("cursor: pointer ;pointer-events: none")]
    [TestCase("speak:none")]
    [TestCase("speak:never;speak:always;speak:auto")]
    [TestCase("speak:normal;speak:spell-out")]
    [TestCase("SPEAK:NONE;speak:inherit !important")]
    [TestCase("font-synthesis:none")]
    [TestCase("text-decoration-skip-ink:none;text-decoration-skip-ink:auto")]
    [TestCase("Font-Synthesis:NONE;text-decoration-skip-ink:unset !important")]
    [TestCase("font-synthesis:inherit;text-decoration-skip-ink:NONE")]
    [TestCase("font-synthesis-weight:none;font-synthesis-style:none")]
    [TestCase("font-synthesis-small-caps:none;font-synthesis-position:none")]
    [TestCase("font-synthesis:weight;font-synthesis:weight style small-caps;font-synthesis-weight:auto;font-synthesis-style:auto")]
    [TestCase("FONT-SYNTHESIS-WEIGHT:None !important;font-synthesis-style:inherit;font-synthesis-position:unset")]
    [TestCase("-webkit-text-decoration-skip:objects")]
    [TestCase("text-decoration-skip:none;text-decoration-skip:auto;text-decoration-skip:objects")]
    [TestCase("-WEBKIT-Text-Decoration-Skip:OBJECTS;text-decoration-skip:inherit !important")]
    [TestCase("font-kerning:auto")]
    [TestCase("font-kerning:none;font-kerning:auto")]
    [TestCase("Font-Kerning:NONE !important;font-kerning:inherit")]
    [TestCase("font-kerning:normal")]
    [TestCase("quotes:none;quotes:auto")]
    [TestCase("Quotes:MATCH-PARENT !important;quotes:inherit")]
    [TestCase("quotes:\"\\201C\" \"\\201D\" \"\\2018\" \"\\2019\"")]
    [TestCase("font-family:Arial")]
    [TestCase("font-family:-apple-system, BlinkMacSystemFont, \"Segoe UI\", Roboto, \"Helvetica Neue\", Arial, sans-serif")]
    [TestCase("FONT-FAMILY:Times New Roman,serif !important")]
    [TestCase("font-family:monospace,monospace;font-family:inherit")]
    [TestCase("font-family:\"\u5FAE\u8F6F\u96C5\u9ED1\", system-ui;font-family:initial")]
    public void KeywordValuesRenderLikeThePageWithoutThem(string declarations)
    {
        Assert.That(Pdf(Report(declarations)), Is.EqualTo(Pdf(Report(""))));
    }

    [TestCase("cursor:url(hand.png), pointer")]
    [TestCase("cursor:url(hand.png)")]
    [TestCase("cursor:hand")]
    [TestCase("cursor:pointer pointer")]
    [TestCase("cursor:'pointer'")]
    [TestCase("cursor:0")]
    [TestCase("pointer-events:bounding-box")]
    [TestCase("user-select:element")]
    [TestCase("resize:auto")]
    [TestCase("resize:var(--r)")]
    [TestCase("user-select:")]
    [TestCase("speak:loud")]
    [TestCase("speak:none none")]
    [TestCase("speak:'none'")]
    [TestCase("text-decoration-skip-ink:auto none")]
    [TestCase("font-synthesis:auto")]
    [TestCase("font-synthesis-small-caps:auto")]
    [TestCase("font-synthesis-position:auto")]
    [TestCase("font-synthesis-weight:none none")]
    [TestCase("font-synthesis-style:0")]
    [TestCase("text-decoration-skip-ink:all")]
    [TestCase("text-decoration-skip-ink:0")]
    [TestCase("text-decoration-skip:ink")]
    [TestCase("-webkit-text-decoration-skip:spaces")]
    [TestCase("text-decoration-skip:objects spaces")]
    [TestCase("text-decoration-skip:edges")]
    [TestCase("font-kerning:auto none")]
    [TestCase("font-kerning:0")]
    [TestCase("quotes:normal")]
    [TestCase("quotes:'a'")]
    [TestCase("quotes:'a' 'b' 'c'")]
    [TestCase("quotes:'a' none")]
    [TestCase("quotes:auto none")]
    [TestCase("quotes:attr(a) 'b'")]
    [TestCase("font-family:")]
    [TestCase("font-family:Arial,")]
    [TestCase("font-family:,serif")]
    [TestCase("font-family:Arial,,serif")]
    [TestCase("font-family:'Open' Sans")]
    [TestCase("font-family:Open 'Sans'")]
    [TestCase("font-family:''")]
    [TestCase("font-family:12px")]
    [TestCase("font-family:inherit,serif")]
    [TestCase("font-family:default")]
    [TestCase("font-family:var(--font)")]
    public void OtherValuesFail(string declaration)
    {
        var error = Assert.Throws<FactsPdfException>(() => Pdf($"<p style=\"{declaration}\">A</p>"));
        Assert.That(error!.Code, Is.EqualTo("FPDF1202"));
    }

    [TestCase("<style>.unused{cursor:url(a.png)}</style><p>A</p>", "cursor supports only a single keyword", "url")]
    [TestCase("<p style='resize:auto'>A</p>", "resize supports only a single keyword", "auto")]
    [TestCase("<p style='speak:loud'>A</p>", "speak supports only a single keyword", "loud")]
    [TestCase("<style>p{font-synthesis:weight weight}</style><p>A</p>", "font-synthesis requires none or one or more of weight", "weight")]
    [TestCase("<p style='-webkit-text-decoration-skip:ink'>A</p>", "text-decoration-skip supports only none, auto or objects", "ink")]
    [TestCase("<p style='text-decoration-skip-ink:all'>A</p>", "text-decoration-skip-ink supports only auto or none", "all")]
    [TestCase("<style>p{font-kerning:loose}</style><p>A</p>", "font-kerning requires auto, normal or none", "loose")]
    [TestCase("<p style='font-synthesis-weight:bold'>A</p>", "font-synthesis-weight requires auto or none", "bold")]
    [TestCase("<style>q,blockquote{quotes:'a'}</style><p>A</p>", "quotes supports only auto, none, match-parent or pairs of strings", "'a'")]
    [TestCase("<style>.unused{font-family:12px}</style><p>A</p>", "font-family supports only a comma-separated list of family names (strings or identifiers) and generic families", "12px")]
    public void FailuresNameThePropertyAndTheValue(string html, string message, string at)
    {
        var error = Assert.Throws<FactsPdfException>(() => Pdf(html));
        Assert.That(error!.Code, Is.EqualTo("FPDF1202"));
        Assert.That(error.Message, Does.Contain(message));
        Assert.That(error.SourceOffset, Is.EqualTo(html.IndexOf(at, StringComparison.Ordinal)));
    }

    [Test]
    public void UnaliasedVendorPrefixedNamesStillFail()
    {
        // -webkit-/-moz-/-ms-user-select are aliases of user-select (ScreenGestureHintTests).
        var error = Assert.Throws<FactsPdfException>(() => Pdf("<p style='-o-user-select:none'>A</p>"));
        Assert.That(error!.Code, Is.EqualTo("FPDF1201"));
    }

    [Test]
    public void TheSdkAcceptsInteractionKeywords()
    {
        var bytes = FactsPDF.Pdf.Write().ToBytes("<p style='cursor:pointer;user-select:none;pointer-events:none'>Paid</p>");
        Assert.That(bytes, Is.EqualTo(FactsPDF.Pdf.Write().ToBytes("<p>Paid</p>")));
    }

    [Test]
    public void FontFamilyOnAStylesheetResolvesToTheSuppliedFontChain()
    {
        // Every family list falls back to the only installed font, so the page is unchanged.
        const string body = "<h1 style='font-weight:normal'>Invoice</h1><p>Total due</p><div class=n><p>Note</p></div>";
        const string css = "<style>html{font-family:system-ui,sans-serif}body{font-family:\"Helvetica Neue\",Arial,sans-serif}" +
            "pre,code{font-family:monospace,monospace}.n{font-family:inherit}</style>";
        Assert.That(Pdf(css + body), Is.EqualTo(Pdf(body)));
    }
}
