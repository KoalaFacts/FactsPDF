using System.Text;
using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// CSS Color 4 syntax for opaque colours: rgba()/hsla() are aliases of rgb()/hsl(), the
/// space form takes an optional "/ alpha", and the comma form an optional fourth alpha.
/// Alpha that clamps or rounds to the opaque byte paints exactly as the opaque colour;
/// translucent alpha is covered by TranslucentColourTests. Malformed alpha still fails FPDF1202.
/// </summary>
[TestFixture]
public sealed class OpaqueSlashAlphaColorTests
{
    private static readonly PdfOptions Options = new() { PageWidth = 300, PageHeight = 500, Margin = 20 };

    private static string Render(string html)
    {
        using var stream = new MemoryStream();
        PdfConverter.Convert(html, stream, Options);
        return Encoding.ASCII.GetString(stream.ToArray());
    }

    private static string Page(string c) => $"<style>h1{{color:{c};font-weight:normal}}</style><h1>Total</h1>" +
        $"<div style='background:{c};border:2pt dashed {c};text-decoration:underline {c}'>A</div>" +
        $"<p style='color:{c}'>B</p>";

    [TestCase("rgb(35 68 107 / 1)", "#23446b")]
    [TestCase("rgb(35 68 107/1)", "#23446b")]
    [TestCase("rgb(35 68 107 / 100%)", "#23446b")]
    [TestCase("rgb(35 68 107 / 1.0)", "#23446b")]
    [TestCase("rgb(35 68 107 / 100.00%)", "#23446b")]
    [TestCase("rgb(35 68 107 / 1e0)", "#23446b")]
    [TestCase("rgba(35 68 107)", "#23446b")]
    [TestCase("rgba(35 68 107 / 1)", "#23446b")]
    [TestCase("rgb(35, 68, 107, 1)", "#23446b")]
    [TestCase("rgba(35, 68, 107, 100%)", "#23446b")]
    [TestCase("RGB(0% 50% 100% / 1)", "#0080ff")]
    [TestCase("hsl(210 50% 40% / 1)", "hsl(210,50%,40%)")]
    [TestCase("hsl(210deg 50% 40% / 100%)", "hsl(210,50%,40%)")]
    [TestCase("hsla(210 50% 40%)", "hsl(210,50%,40%)")]
    [TestCase("hsl(210, 50%, 40%, 1)", "hsl(210,50%,40%)")]
    [TestCase("hsla(210, 50%, 40%, 100%)", "hsl(210,50%,40%)")]
    [TestCase("rgb(35 68 107 / 0.99999999999999999999999999999)", "#23446b")]
    [TestCase("rgb(35 68 107 / 10)", "#23446b")]
    [TestCase("rgb(35 68 107 / 1000%)", "#23446b")]
    public void OpaqueModernSyntaxPaintsLikeTheClassicForm(string modern, string classic) =>
        Assert.That(Render(Page(modern)), Is.EqualTo(Render(Page(classic))));

    [TestCase("color:rgb(35 68 107 / 1px)")]
    [TestCase("color:rgb(35 68 107 /)")]
    [TestCase("color:rgb(35 68 107 1)")]
    [TestCase("color:rgb(35 68 107 , 1)")]
    [TestCase("color:rgb(35, 68, 107 / 1)")]
    [TestCase("color:rgb(35 68 / 1)")]
    [TestCase("color:rgba(35, 68, 107, 50deg)")]
    [TestCase("color:hsl(210 50% 40% / 1 / 1)")]
    public void MalformedAlphaStillFails(string css)
    {
        using var stream = new MemoryStream();
        var error = Assert.Throws<FactsPdfException>(
            () => PdfConverter.Convert($"<div style='{css}'>A</div>", stream, Options));
        Assert.That(error!.Code, Is.EqualTo("FPDF1202"), css);
        Assert.That(stream.Length, Is.Zero);
    }
}
