using NUnit.Framework;

namespace FactsPDF.Tests;

// The CSS Grid names of the gap properties share the slot, values and errors of the CSS Box Alignment names.
[TestFixture]
public sealed class GridGapAliasTests
{
    private static byte[] Pdf(string style)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert($"<div style='display:grid;grid-template-columns:1fr 1fr;{style}'><p>a</p><p>b</p><p>c</p></div>", output, new PdfOptions());
        return output.ToArray();
    }

    [TestCase("grid-gap:10px 20px", "gap:10px 20px")]
    [TestCase("grid-row-gap:10px", "row-gap:10px")]
    [TestCase("grid-column-gap:10px", "column-gap:10px")]
    [TestCase("grid-gap:10px;gap:30px", "gap:30px")]
    [TestCase("gap:30px;grid-column-gap:10px", "row-gap:30px;column-gap:10px")]
    public void ALegacyNamePrintsTheSameBytes(string legacy, string standard) =>
        Assert.That(Pdf(legacy), Is.EqualTo(Pdf(standard)));

    [TestCase("grid-gap:-1px")]
    [TestCase("grid-row-gap:auto")]
    [TestCase("grid-column-gap:1px 2px")]
    public void AnInvalidValueFails(string style) =>
        Assert.That(Assert.Throws<FactsPdfException>(() => Pdf(style))!.Code, Is.EqualTo("FPDF1202"));
}
