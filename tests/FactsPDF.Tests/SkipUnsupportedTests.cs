using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// WithUnsupportedSkipped: CSS that is valid but not implemented is left out and reported instead of
/// failing. The page is the page without those declarations, and every one of them is in the report.
/// </summary>
[TestFixture]
public sealed class SkipUnsupportedTests
{
    private static readonly PdfWriter Writer = Pdf.Write().WithPage(p => p.Size(300, 400).Margin(20));

    private static string Document(string css, string body = "<div class='panel'><p class='lead'>Paid in full</p></div><p>Thanks, <span>Dana</span></p>") =>
        $"<!doctype html><html><head><style>{css}</style></head><body>{body}</body></html>";

    private static (byte[] Pdf, PdfWarnings Warnings) Skip(string html)
    {
        PdfWarnings? warnings = null;
        var pdf = Writer.WithUnsupportedSkipped().WithWarnings(report => warnings = report).ToBytes(html);
        return (pdf, warnings!);
    }

    [TestCase(".lead{text-shadow:0 0 4pt red;color:#c00}", ".lead{color:#c00}", 1, Description = "one declaration of a rule")]
    [TestCase(".lead{position:sticky;text-shadow:0 0 4pt red;writing-mode:vertical-rl}", "", 3, Description = "every declaration of a rule is reported")]
    [TestCase("p{text-shadow:0 0 4pt red}.panel{position:sticky}", "", 2, Description = "several rules")]
    [TestCase("p{color:#c00}span{opacity:.5;color:#00c}", "p{color:#c00}span{color:#00c}", 1, Description = "a paint effect, refused after the cascade")]
    [TestCase(".lead::before{content:\"x\";text-shadow:0 0 4pt red}", ".lead::before{content:\"x\"}", 1, Description = "a pseudo-element")]
    public void UnsupportedCssInARuleIsLeftOutAndReported(string css, string same, int count)
    {
        var strict = Assert.Throws<FactsPdfException>(() => Writer.ToBytes(Document(css)))!;
        Assert.That(Assert.Throws<FactsPdfException>(() => Writer.WithStrict(false).ToBytes(Document(css)))!.Code, Is.EqualTo(strict.Code));
        var (pdf, warnings) = Skip(Document(css));
        Assert.That(pdf, Is.EqualTo(Writer.ToBytes(Document(same))));
        Assert.That(warnings.Items, Has.Count.EqualTo(count));
        Assert.That(warnings.Items, Has.All.Property(nameof(PdfWarning.Skipped)).True);
        Assert.That(warnings.Items[0].Code, Is.EqualTo(strict.Code));
        Assert.That(warnings.Items[0].SourceOffset, Is.EqualTo(strict.SourceOffset));
    }

    [Test]
    public void UnsupportedCssInAStyleAttributeIsLeftOutAndReported()
    {
        var (pdf, warnings) = Skip(Document("", "<p style='text-shadow:0 0 4pt red;color:#c00'>Paid</p>"));
        Assert.That(pdf, Is.EqualTo(Writer.ToBytes(Document("", "<p style='color:#c00'>Paid</p>"))));
        Assert.That(warnings.Items.Single().Skipped, Is.True);
        Assert.That(warnings.Items.Single().Code, Is.EqualTo("FPDF1202"));
    }

    [TestCase("p{--s:0 0 10px red;text-shadow:var(--s);color:#c00}", "p{color:#c00}", "FPDF1202", Description = "a value that arrives through var()")]
    [TestCase("p{--w:-2pt;padding:4pt;padding:var(--w)}", "p{padding:unset}", null, Description = "an invalid one is still unset, as in a browser")]
    [TestCase("@page{transform:none}", "", "FPDF1201", Description = "a declaration of @page")]
    [TestCase("@page :first{margin:50pt}", "", "FPDF1204", Description = "margins of a page selector")]
    [TestCase("@page{@top-left{content:'Invoice';background:red}}", "@page{@top-left{content:'Invoice'}}", "FPDF1201", Description = "a margin box")]
    public void ADeclarationThatIsReadLaterOrInAPageRuleIsLeftOutAndReported(string css, string same, string? code)
    {
        var (pdf, warnings) = Skip(Document(css));
        Assert.That(pdf, Is.EqualTo(Writer.ToBytes(Document(same))));
        Assert.That(warnings.Items.Where(w => w.Skipped).Select(w => w.Code), Is.EqualTo(code is null ? [] : new[] { code }));
        Assert.That(warnings.Items.Single(w => !w.Skipped || w.Code == code), Is.Not.Null);
    }

    [Test]
    public void AnUnsupportedAttributeIsLeftOutAndReported()
    {
        const string body = "<form AXIS><p>Item</p></form>";
        var strict = Assert.Throws<FactsPdfException>(() => Writer.ToBytes(Document("", body.Replace("AXIS", "axis='a'"))))!;
        var (pdf, warnings) = Skip(Document("", body.Replace("AXIS", "axis='a'")));
        Assert.That(pdf, Is.EqualTo(Writer.ToBytes(Document("", body.Replace(" AXIS", "")))));
        Assert.That(warnings.Items.Single(), Is.EqualTo(new PdfWarning("FPDF1103", "Attribute 'axis' is not supported.", strict.SourceOffset) { Skipped = true }));
    }

    [Test]
    public void InvalidCssIsStillAWarningThatChangesNothing()
    {
        var (pdf, warnings) = Skip(Document("p{colour:red;text-shadow:0 0 4pt red}"));
        Assert.That(pdf, Is.EqualTo(Writer.ToBytes(Document(""))));
        Assert.That(warnings.Items.Select(w => w.Skipped), Is.EquivalentTo(new[] { false, true }));
    }

    [Test]
    public void ADocumentWithoutUnsupportedCssIsTheSamePageAndReportsNothing()
    {
        var html = Document(".lead{color:#c00;margin-left:4pt}");
        var (pdf, warnings) = Skip(html);
        Assert.That(pdf, Is.EqualTo(Writer.ToBytes(html)));
        Assert.That(warnings.Items, Is.Empty);
    }

    [Test]
    public void StrictStaysTheDefaultAndWhatIsNotCssStillFails()
    {
        Assert.That(Writer.Options.Strict, Is.True);
        Assert.That(Writer.Options.SkipUnsupported, Is.False);
        // An element the renderer cannot draw is not a declaration to leave out.
        Assert.That(Assert.Throws<FactsPdfException>(() => Skip("<!doctype html><p>a</p><li>b</li>"))!.Code, Is.EqualTo("FPDF1101"));
    }
}
