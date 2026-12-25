using NUnit.Framework;
using System.Text.Json;

namespace FactsPDF.Tests;

public sealed class JpegResourceTests
{
    internal static byte[] Bytes(string name) => File.ReadAllBytes(Path.Combine(
        TestContext.CurrentContext.TestDirectory, "jpeg", name + ".jpg"));

    public static IEnumerable<TestCaseData> Corpus()
    {
        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(
            TestContext.CurrentContext.TestDirectory, "jpeg", "manifest.json")));
        foreach (var item in manifest.RootElement.GetProperty("cases").EnumerateArray())
            yield return new TestCaseData(item.GetProperty("file").GetString()![..^4],
                item.GetProperty("expected_load").GetString()!,
                item.TryGetProperty("width", out var width) ? width.GetInt32() : 0,
                item.TryGetProperty("height", out var height) ? height.GetInt32() : 0);
    }

    private static byte[] Segment(byte marker, params byte[][] parts)
    {
        var payload = parts.SelectMany(p => p).ToArray();
        return [0xff, marker, (byte)((payload.Length + 2) >> 8), (byte)(payload.Length + 2), .. payload];
    }

    private static readonly byte[] Exif = Segment(0xe1, "Exif\0\0"u8.ToArray(), [0x49, 0x49, 0x2a, 0, 8, 0, 0, 0, 0, 0, 0, 0, 0, 0]);
    private static readonly byte[] Ducky = Segment(0xec, "Ducky\0"u8.ToArray(), [1, 0, 4, 0, 0, 0, 60, 0, 0]);
    private static readonly byte[] Xmp = Segment(0xe1, "http://ns.adobe.com/xap/1.0/\0<x:xmpmeta/>"u8.ToArray());
    private static byte[] Adobe(byte transform) => Segment(0xee, "Adobe"u8.ToArray(), [0, 100, 0, 0, 0, 0, transform]);

    // The files image editors and cameras write: Exif first, vendor notes, an Adobe APP14 segment, and JFIF
    // absent or after Exif. A browser decodes all of them as YCbCr, as the PDF DCTDecode filter does.
    [TestCase("exif, ducky, xmp, adobe")]
    [TestCase("exif, jfif, adobe")]
    [TestCase("adobe")]
    [TestCase("exif")]
    [TestCase("app5, jfif")]
    public void ABaselineFileWithoutALeadingJfifSegmentIsEmbeddedAsItIs(string shape)
    {
        var rgb = Bytes("rgb-420");
        var jfif = rgb.AsSpan(2, 18).ToArray();
        Assert.That(jfif.AsSpan(4, 4).SequenceEqual("JFIF"u8), Is.True);
        byte[] bytes = [0xff, 0xd8, .. shape.Split(", ").SelectMany(part => part switch
        {
            "exif" => Exif, "ducky" => Ducky, "xmp" => Xmp, "adobe" => Adobe(1), "jfif" => jfif,
            _ => Segment(0xe5, "vendor"u8.ToArray())
        }), .. rgb.AsSpan(20)];
        var image = PdfImage.FromBytes(bytes);
        Assert.That((image.PixelWidth, image.PixelHeight), Is.EqualTo((320, 160)));
        Assert.That(image.Data.ToArray(), Is.EqualTo(bytes));
    }

    // Still outside the subset: an Adobe segment that marks the components as RGB or YCCK, and a second JFIF segment.
    [TestCase((byte)0)]
    [TestCase((byte)2)]
    public void AnAdobeSegmentWithAnotherTransformFails(byte transform)
    {
        var rgb = Bytes("rgb-420");
        byte[] bytes = [0xff, 0xd8, .. Exif, .. Adobe(transform), .. rgb.AsSpan(20)];
        Assert.That(Assert.Throws<FactsPdfException>(() => PdfImage.FromBytes(bytes))!.Code, Is.EqualTo("FPDF1602"));
        byte[] twice = [.. rgb.AsSpan(0, 20), .. rgb.AsSpan(2, 18), .. rgb.AsSpan(20)];
        Assert.That(Assert.Throws<FactsPdfException>(() => PdfImage.FromBytes(twice))!.Code, Is.EqualTo("FPDF1602"));
    }

    [TestCaseSource(nameof(Corpus))]
    public void ActualEncodedResourceMatchesItsAuthoredContract(string name, string expected, int width, int height)
    {
        var bytes = Bytes(name);
        if (expected != "accept")
        {
            Assert.That(Assert.Throws<FactsPdfException>(() => PdfImage.FromBytes(bytes))!.Code, Is.EqualTo(expected));
            return;
        }
        var image = PdfImage.FromBytes(bytes);
        Assert.Multiple(() =>
        {
            Assert.That(image.PixelWidth, Is.EqualTo(width));
            Assert.That(image.PixelHeight, Is.EqualTo(height));
            Assert.That(image.ByteLength, Is.EqualTo(bytes.Length));
            Assert.That(image.Data.ToArray(), Is.EqualTo(bytes));
        });
    }

    [TestCase("474946383961")]
    [TestCase("524946460000000057454250")]
    [TestCase("ffd8ffe000104a46494600010100000100010000ffc2000b080008000801011100")]
    [TestCase("ff4fff51")]
    [TestCase("6e6f7420616e20696d616765")]
    public void UnsupportedContentHasExplicitDiagnostic(string hex)
        => Assert.That(Assert.Throws<FactsPdfException>(() => PdfImage.FromBytes(Convert.FromHexString(hex)))!.Code,
            Is.EqualTo("FPDF1602"));

    [TestCase("")] [TestCase("ff")] [TestCase("ffd8")]
    public void EmptyOrTruncatedJpegIsInvalid(string hex)
        => Assert.That(Assert.Throws<FactsPdfException>(() => PdfImage.FromBytes(Convert.FromHexString(hex)))!.Code,
            Is.EqualTo("FPDF1601"));

    [Test]
    public void LoadedResourceOwnsItsBytes()
    {
        var input = Bytes("rgb-420"); var expected = input.ToArray();
        var image = PdfImage.FromBytes(input); Array.Fill(input, (byte)0);
        Assert.That(image.Data.ToArray(), Is.EqualTo(expected));
    }

    [Test]
    public void PublicImageResourceLoadsContentThroughFromStream()
    {
        // This first red test exercises the requested public entry without a
        // compile failure when the new resource class has not been introduced.
        var type = typeof(PdfConverter).Assembly.GetType("FactsPDF.PdfImage");
        Assert.That(type, Is.Not.Null, "The explicit immutable image resource is missing.");
        var loader = type!.GetMethods().SingleOrDefault(m => m.Name == "FromStream"
            && m.GetParameters()[0].ParameterType == typeof(Stream));
        Assert.That(loader, Is.Not.Null, "FromStream must accept explicit stream bytes.");
        using var input = File.OpenRead(Path.Combine(TestContext.CurrentContext.TestDirectory,
            "jpeg", "rgb-420.jpg"));
        var image = loader!.Invoke(null, [input, null, CancellationToken.None]);
        Assert.That(type.GetProperty("PixelWidth")!.GetValue(image), Is.EqualTo(320));
        Assert.That(type.GetProperty("PixelHeight")!.GetValue(image), Is.EqualTo(160));
    }
}
