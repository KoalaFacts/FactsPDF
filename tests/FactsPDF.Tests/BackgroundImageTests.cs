using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace FactsPDF.Tests;

// The expected rectangles are what Chrome paints for a 40x30 pixel image in a 211x97 pixel box at (20, 20).
public sealed partial class BackgroundImageTests
{
    private const string Box = "<style>@page{size:A4;margin:0}body{margin:0}</style><div style='margin:20px;width:211px;height:97px;background:url(logo) CSS'></div>";

    private static readonly PdfImage Logo = PdfImage.FromBytes(PngFixture.Image(new byte[30 * 121], width: 40, height: 30, type: 2));
    private static readonly PdfOptions Options = new()
    {
        Images = new Dictionary<string, PdfImage>
        {
            ["logo"] = Logo,
            ["drawing"] = PdfImage.FromBytes("<svg xmlns='http://www.w3.org/2000/svg' width='4' height='4'/>"u8.ToArray())
        }
    };

    [GeneratedRegex(@"q ([\d.-]+) 0 0 ([\d.-]+) ([\d.-]+) ([\d.-]+) cm /Im1 Do Q")]
    private static partial Regex Tile();

    // Each tile as left, top, width and height in CSS pixels from the page's corner.
    private static List<double[]> Tiles(string css)
    {
        var pdf = Pdf(Box.Replace("CSS", css));
        return [.. Tile().Matches(pdf).Select(match =>
        {
            double Value(int group) => double.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture);
            return new[] { Value(3) / 0.75, (841.89 - Value(4) - Value(2)) / 0.75, Value(1) / 0.75, Value(2) / 0.75 };
        })];
    }

    private static string Pdf(string html)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(html, output, Options);
        return Encoding.Latin1.GetString(output.ToArray());
    }

    private static FactsPdfException Failure(string html) => Assert.Throws<FactsPdfException>(() => Pdf(html))!;

    [TestCase("no-repeat", 20, 20, 40, 30)]
    [TestCase("no-repeat;background-size:33%", 20, 20, 70, 52, Description = "69.63x52.22 is stretched to whole pixels")]
    [TestCase("no-repeat 0 0/50px", 20, 20, 50, 38)]
    [TestCase("no-repeat center", 106, 54, 40, 30, Description = "85.5 and 33.5 from the corner round up")]
    [TestCase("no-repeat right 5px bottom 7px", 186, 80, 40, 30)]
    [TestCase("no-repeat 0 0/2em auto", 20, 20, 32, 24)]
    [TestCase("no-repeat 0 0/contain", 20, 20, 129, 97)]
    [TestCase("round no-repeat", 20, 20, 42.1875, 32, Description = "round shrinks or grows the tile and its automatic height")]
    public void TheFirstTileIsWhereChromePaintsIt(string css, double left, double top, double width, double height) =>
        Assert.That(Tiles(css)[0], Is.EqualTo(new[] { left, top, width, height }).Within(0.01));

    [TestCase("no-repeat", 1)]
    [TestCase("repeat", 6 * 4)]
    [TestCase("repeat-x", 6)]
    [TestCase("repeat-y", 4)]
    [TestCase("space", 5 * 3)]
    [TestCase("round", 6 * 4, Description = "5x3 tiles held in 1/64 pixel end just short of the edge, and Chrome paints that sliver too")]
    [TestCase("space;background-size:150px", 1, Description = "one tile fits, so it does not repeat")]
    [TestCase("no-repeat;background-size:0 0", 0)]
    [TestCase("no-repeat;background-position:-40px 0", 0)]
    public void TilesFillTheBox(string css, int count) => Assert.That(Tiles(css), Has.Count.EqualTo(count));

    [Test]
    public void SpacedTilesTouchBothEdges()
    {
        var tiles = Tiles("space");
        Assert.That(tiles[0][0], Is.EqualTo(20).Within(0.01));
        Assert.That(tiles[4][0] + tiles[4][2], Is.EqualTo(231).Within(0.01));
    }

    [Test]
    public void AnImageCutByTheBoxKeepsItsScale()
    {
        // 263.75x197.81: only the box clips it, so its near edges stay and its size is not rounded.
        var tile = Tiles("no-repeat;background-size:125%")[0];
        Assert.That(tile, Is.EqualTo(new[] { 20, 20, 263.75, 197.8125 }).Within(0.01));
    }

    [Test]
    public void TilesRunUnderTheBorderFromThePaddingBox()
    {
        var tiles = Tiles("repeat;border:5px solid transparent");
        Assert.That(tiles[0][0], Is.EqualTo(25 - 40).Within(0.01));
        Assert.That(Tiles("no-repeat;border:5px solid transparent")[0][0], Is.EqualTo(25).Within(0.01));
    }

    [Test]
    public void TheImageIsPaintedOverTheColourAndEmbeddedOnce()
    {
        var pdf = Pdf("<div style='background:#ff0 url(logo) no-repeat'>a</div><p style='background-image:url(\"logo\")'>b</p><img src=logo alt=c>");
        Assert.That(pdf.IndexOf("1 1 0 rg", StringComparison.Ordinal), Is.LessThan(pdf.IndexOf("/Im1 Do", StringComparison.Ordinal)));
        Assert.That(Regex.Count(pdf, "/Subtype /Image"), Is.EqualTo(1));
    }

    [TestCase("<table><tr><td style='background:url(logo)'>a</table>")]
    [TestCase("<p>a <span style='background:url(logo)'>b</span></p>")]
    [TestCase("<ul style='background:url(logo)'><li>a</ul>")]
    [TestCase("<blockquote style='background:url(logo)'>a</blockquote>")]
    public void EveryBoxWithABackgroundTakesAnImage(string html) => Assert.That(Pdf(html), Does.Contain("/Im1 Do"));

    [Test]
    public void ADataUrlIsAnImageToo()
    {
        var data = Convert.ToBase64String(PngFixture.Image([0, 80, 100], type: 0));
        Assert.That(Pdf($"<div style='background:url(data:image/png;base64,{data}) no-repeat'>a</div>"), Does.Contain("/Im1 Do"));
    }

    [TestCase("<div style='background:url(missing.png)'>a</div>", "FPDF1604")]
    [TestCase("<div style='background:url(https://example.com/a.png)'>a</div>", "FPDF1202")]
    [TestCase("<div style='background:url(drawing)'>a</div>", "FPDF1202")]
    [TestCase("<div style='background:url(logo),url(logo)'>a</div>", "FPDF1202")]
    [TestCase("<div style='background:url(logo) fixed'>a</div>", "FPDF1202")]
    [TestCase("<div style='background-size:50%'><p style='background:url(logo);background-size:inherit'>a</p></div>", "FPDF1202")]
    [TestCase("<style>body{background:url(logo)}</style><p>a", "FPDF1201")]
    [TestCase("<table><tr style='background:url(logo)'><td>a</table>", "FPDF1201")]
    [TestCase("<div style='background:url(logo)'><p style='background-image:inherit'>a</p></div>", "FPDF1201")]
    [TestCase("<div style='background:url(logo);height:1500px'>a<br>b</div>", "FPDF1302")]
    [TestCase("<div style='background:url(logo) 0 0/1px;height:200px'>a</div>", "FPDF1401")]
    public void WhatWouldBeDrawnDifferentlyIsRefused(string html, string code) =>
        Assert.That(Failure(html).Code, Is.EqualTo(code));

    [Test]
    public void AnImageOfARuleThatSelectsNothingIsNotNeeded() =>
        Assert.That(Pdf("<style>.unused{background:url(missing.png)}</style><p>a"), Is.EqualTo(Pdf("<p>a")));
}
