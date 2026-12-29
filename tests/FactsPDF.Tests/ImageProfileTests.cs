using NUnit.Framework;
using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;

namespace FactsPDF.Tests;

// Chrome prints an image's pixels unconverted and names its ICC profile as their colour space.
public sealed class ImageProfileTests
{
    private static byte[] Profile(string space = "RGB ", string last = "bTRC", int padding = 0)
    {
        string[] tags = ["rXYZ", "gXYZ", "bXYZ", "rTRC", "gTRC", last];
        var bytes = new byte[132 + 12 * tags.Length + 20 + padding];
        BinaryPrimitives.WriteInt32BigEndian(bytes, bytes.Length);
        bytes[8] = 2;
        Encoding.ASCII.GetBytes("mntr" + space + "XYZ ").CopyTo(bytes, 12);
        "acsp"u8.CopyTo(bytes.AsSpan(36));
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(128), tags.Length);
        for (var i = 0; i < tags.Length; i++)
        {
            Encoding.ASCII.GetBytes(tags[i]).CopyTo(bytes, 132 + 12 * i);
            BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(136 + 12 * i), 132 + 12 * tags.Length);
            BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(140 + 12 * i), 20);
        }
        return bytes;
    }

    private static byte[] Png(byte[] profile, byte type = 2) => PngFixture.File(("IHDR", PngFixture.Header(1, 1, type: type)),
        ("iCCP", [.. "name\0\0"u8, .. PngFixture.Zlib(profile)]), ("IDAT", PngFixture.Zlib(type == 2 ? [0, 10, 20, 30] : [0, 10])), ("IEND", []));

    private static byte[] Jpeg(string fixture, params (byte Index, byte Count, byte[] Bytes)[] parts)
    {
        var bytes = JpegResourceTests.Bytes(fixture);
        return [.. bytes.AsSpan(0, 20), .. parts.SelectMany(part => new byte[] { 0xff, 0xe2,
            (byte)((part.Bytes.Length + 16) >> 8), (byte)(part.Bytes.Length + 16) }
            .Concat("ICC_PROFILE\0"u8.ToArray()).Concat([part.Index, part.Count]).Concat(part.Bytes)), .. bytes.AsSpan(20)];
    }

    private static string Code(byte[] image) => Assert.Throws<FactsPdfException>(() => PdfImage.FromBytes(image))!.Code;

    [Test]
    public void APngKeepsItsPixelsAndNamesItsProfile()
    {
        var pdf = PngFixture.Pdf(PdfImage.FromBytes(Png(Profile())));
        var image = PngFixture.ImageObjects(pdf).Single();
        Assert.That(image.Pixels, Is.EqualTo(new byte[] { 10, 20, 30 }));
        var id = Regex.Match(image.Dictionary, @"/ColorSpace \[/ICCBased (\d+) 0 R\]").Groups[1].Value;
        Assert.That(Encoding.Latin1.GetString(pdf), Does.Contain($"\n{id} 0 obj\n<< /N 3 /Alternate /DeviceRGB "));
    }

    // The profile of a JPEG may be split; the segments are numbered and may come in any order.
    [TestCase("rgb-420")]
    [TestCase("progressive")]
    public void AJpegIsEmbeddedAsItIsBesideItsProfile(string fixture)
    {
        var profile = Profile();
        var bytes = Jpeg(fixture, (2, 2, profile[100..]), (1, 2, profile[..100]));
        var image = PdfImage.FromBytes(bytes);
        Assert.That(image.Data.ToArray(), Is.EqualTo(bytes));
        Assert.That(image.Profile, Is.EqualTo(PdfImage.FromBytes(Png(profile)).Profile));
        Assert.That(PngFixture.ImageObjects(PngFixture.Pdf(image)).Single().Dictionary, Does.Contain("/ICCBased"));
        Assert.That(Code(Jpeg(fixture, (2, 2, profile[100..]))), Is.EqualTo("FPDF1602"));
    }

    [Test]
    public void ImagesWithOneProfileShareIt()
    {
        var images = new Dictionary<string, PdfImage> { ["a"] = PdfImage.FromBytes(Png(Profile())), ["b"] = PdfImage.FromBytes(Jpeg("rgb-420", (1, 1, Profile()))) };
        using var output = new MemoryStream();
        PdfConverter.Convert("<img src=a><img src=b>", output, new() { Images = images });
        Assert.That(Regex.Count(Encoding.Latin1.GetString(output.ToArray()), "/N 3 /Alternate"), Is.EqualTo(1));
    }

    [Test]
    public void AProfileThatCannotDescribeTheImageFails() => Assert.Multiple(() =>
    {
        Assert.That(Code(Png(Profile("CMYK"))), Is.EqualTo("FPDF1602"));
        Assert.That(Code(Png(Profile(last: "text"))), Is.EqualTo("FPDF1602"));
        Assert.That(Code(Png(Profile()[..^1])), Is.EqualTo("FPDF1602"));
        Assert.That(Code(Png(Profile(), type: 0)), Is.EqualTo("FPDF1602"));
        Assert.That(Code(Png(Profile(padding: IccProfile.MaxBytes))), Is.EqualTo("FPDF1603"));
    });

    // The last scan of the fixture refines bits that the scans before it left.
    [Test]
    public void ProgressiveScansMustFollowEachOther()
    {
        var bytes = JpegResourceTests.Bytes("progressive");
        var scans = Enumerable.Range(0, bytes.Length - 1).Where(i => bytes[i] == 0xff && bytes[i + 1] == 0xda).ToArray();
        Assert.That(scans, Has.Length.EqualTo(10));
        var end = bytes.Length - 2;
        Assert.Multiple(() =>
        {
            Assert.That(Code([.. bytes.AsSpan(0, end), .. bytes.AsSpan(scans[^1])]), Is.EqualTo("FPDF1601"), "a scan twice");
            Assert.That(Code([.. bytes.AsSpan(0, scans[^1] - 9), 0xff, 0xd9]), Is.EqualTo("FPDF1601"), "a scan cut short");
            Assert.That(Code(bytes[..end]), Is.EqualTo("FPDF1601"), "no end marker");
            Assert.That(Code([.. bytes, 0]), Is.EqualTo("FPDF1601"), "trailing data");
        });
    }
}
