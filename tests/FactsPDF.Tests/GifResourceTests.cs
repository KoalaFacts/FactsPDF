using System.Buffers.Binary;
using NUnit.Framework;

namespace FactsPDF.Tests;

// Files are written by hand here; the expected pixels are what Chrome prints of the same files.
public sealed class GifResourceTests
{
    private static readonly byte[] Red = [255, 0, 0], Green = [0, 160, 0], Blue = [0, 0, 255], Yellow = [255, 220, 0], Black = [0, 0, 0];
    private static readonly byte[] Palette = [.. Red, .. Green, .. Blue, .. Yellow];
    private static readonly byte[] Four = [0, 1, 2, 3];

    // Codes of three bits: a clear code before every second pixel keeps the table from growing.
    private static byte[] Codes(byte[] indices, bool end = true)
    {
        var output = new List<byte>(); int held = 0, count = 0;
        void Put(int code)
        {
            held |= code << count; count += 3;
            for (; count >= 8; count -= 8) { output.Add((byte)held); held >>= 8; }
        }
        for (var i = 0; i < indices.Length; i++) { if (i % 2 == 0) Put(4); Put(indices[i]); }
        if (end) Put(5);
        if (count > 0) output.Add((byte)held);
        return [2, (byte)output.Count, .. output, 0];
    }

    private static byte[] Screen(int width, int height, byte[]? palette) =>
        [.. "GIF89a"u8, (byte)width, 0, (byte)height, 0, (byte)(palette is null ? 0 : 0x81), 1, 113, .. palette ?? []];

    private static byte[] Frame(int left, int top, int width, int height, byte[] data, int transparent = -1, bool interlaced = false, byte[]? local = null) =>
    [
        0x21, 0xf9, 4, (byte)(transparent >= 0 ? 1 : 0), 10, 0, (byte)Math.Max(transparent, 0), 0,
        0x2c, (byte)left, 0, (byte)top, 0, (byte)width, 0, (byte)height, 0,
        (byte)((local is null ? 0 : 0x81) | (interlaced ? 0x40 : 0)), .. local ?? [], .. data
    ];

    private static List<(int Id, string Dictionary, byte[] Pixels)> Objects(byte[] gif) =>
        PngFixture.ImageObjects(PngFixture.Pdf(PdfImage.FromBytes(gif)));

    private static byte[] Gif(int width, int height, byte[] frame, byte[]? palette) => [.. Screen(width, height, palette), .. frame, 0x3b];

    [Test]
    public void AFrameOverTheWholeScreenIsAnOpaqueImage()
    {
        var gif = Gif(2, 2, Frame(0, 0, 2, 2, Codes(Four)), Palette);
        var image = PdfImage.FromBytes(gif);
        Assert.That((image.PixelWidth, image.PixelHeight, image.ByteLength), Is.EqualTo((2, 2, gif.Length)));
        var objects = Objects(gif);
        Assert.That(objects, Has.Count.EqualTo(1));
        Assert.That(objects[0].Pixels, Is.EqualTo(Palette));
        Assert.That(objects[0].Dictionary, Does.Contain("/DeviceRGB"));
    }

    [Test]
    public void OnlyTheFirstFrameOfAnAnimationIsDrawn()
    {
        var first = Frame(0, 0, 2, 2, Codes(Four));
        var animated = Gif(2, 2, [.. first, .. Frame(0, 0, 2, 2, Codes([3, 3, 3, 3]))], Palette);
        Assert.That(Objects(animated)[0].Pixels, Is.EqualTo(Palette));
        // Chrome needs no trailer and does not look at what follows the frame.
        byte[] still = [.. Screen(2, 2, Palette), .. first];
        Assert.That(Objects(still)[0].Pixels, Is.EqualTo(Palette));
        Assert.That(Objects([.. still, 1, 2, 3])[0].Pixels, Is.EqualTo(Palette));
    }

    [Test]
    public void TheTransparentColourAndWhatTheFrameLeavesOpenAreTransparent()
    {
        var keyed = Objects(Gif(2, 2, Frame(0, 0, 2, 2, Codes(Four), transparent: 1), Palette));
        Assert.That(keyed[1].Pixels, Is.EqualTo(new byte[] { 255, 0, 255, 255 }));
        // The screen's background colour is index 1, which Chrome does not paint.
        var offset = Objects(Gif(3, 1, Frame(1, 0, 1, 1, Codes([2])), Palette));
        Assert.That(offset[0].Pixels.AsSpan(3, 3).ToArray(), Is.EqualTo(Blue));
        Assert.That(offset[1].Pixels, Is.EqualTo(new byte[] { 0, 255, 0 }));
    }

    [TestCase(1, 1)]
    [TestCase(0, 0)]
    public void TheImageGrowsToHoldAFrameLargerThanTheScreen(int width, int height)
    {
        var image = PdfImage.FromBytes(Gif(width, height, Frame(0, 0, 2, 2, Codes(Four)), Palette));
        Assert.That((image.PixelWidth, image.PixelHeight), Is.EqualTo((2, 2)));
    }

    [Test]
    public void ALocalTableReplacesTheGlobalOneAndNoTableIsBlack()
    {
        byte[] local = [.. Yellow, .. Blue, .. Green, .. Red];
        Assert.That(Objects(Gif(2, 2, Frame(0, 0, 2, 2, Codes(Four), local: local), Palette))[0].Pixels, Is.EqualTo(local));
        Assert.That(Objects(Gif(1, 1, Frame(0, 0, 1, 1, Codes([3])), null))[0].Pixels, Is.EqualTo(Black));
    }

    [Test]
    public void InterlacedRowsGoToTheirPlaces()
    {
        // Ten rows, sent as 0 8, 4, 2 6, 1 3 5 7 9; each holds its row number modulo 4.
        var sent = new[] { 0, 8, 4, 2, 6, 1, 3, 5, 7, 9 }.Select(row => (byte)(row % 4)).ToArray();
        var pixels = Objects(Gif(1, 10, Frame(0, 0, 1, 10, Codes(sent), interlaced: true), Palette))[0].Pixels;
        Assert.That(pixels, Is.EqualTo(Enumerable.Range(0, 10).SelectMany(row => Palette.Skip(row % 4 * 3).Take(3)).ToArray()));
    }

    [Test]
    public void CodesThatGrowAndRepeatTheLastStringAreRead()
    {
        // clear, 1, 6 (the string being defined: 1 1), 7 (1 1 1), then 1 and the end in four bits.
        int[] codes = [4, 1, 6, 7, 1, 5], lengths = [3, 3, 3, 3, 4, 4];
        long bits = 0; var count = 0;
        for (var i = 0; i < codes.Length; i++) { bits |= (long)codes[i] << count; count += lengths[i]; }
        var packed = new byte[8]; BinaryPrimitives.WriteInt64LittleEndian(packed, bits);
        var pixels = Objects(Gif(7, 1, Frame(0, 0, 7, 1, [2, 8, .. packed, 0]), Palette))[0].Pixels;
        Assert.That(pixels, Is.EqualTo(Enumerable.Repeat(Green, 7).SelectMany(p => p).ToArray()));
    }

    // Chrome draws the rows a damaged file still holds; that is refused here, as for a damaged PNG or JPEG.
    [Test]
    public void DamagedFilesAreRefused()
    {
        var whole = Gif(2, 2, Frame(0, 0, 2, 2, Codes(Four)), Palette);
        for (var length = 6; length < whole.Length - 3; length++) Refused(whole[..length]);
        Refused([.. Screen(2, 2, Palette), 0x3b]);
        Refused(Gif(2, 2, Frame(0, 0, 2, 2, Codes([0, 1])), Palette));
        Refused(Gif(2, 2, Frame(0, 0, 0, 2, Codes(Four)), Palette));
        Refused(Gif(1, 1, Frame(0, 0, 1, 1, [2, 1, 0b111_100, 0]), Palette));
        Refused(Gif(1, 1, Frame(0, 0, 1, 1, [9, 1, 0, 0]), Palette));

        static void Refused(byte[] bytes) =>
            Assert.That(Assert.Throws<FactsPdfException>(() => PdfImage.FromBytes(bytes))!.Code, Is.EqualTo("FPDF1601"));
    }

    [Test]
    public void ADataUrlDrawsTheImageAsABoundOneAndAsABackground()
    {
        var gif = Gif(2, 2, Frame(0, 0, 2, 2, Codes(Four)), Palette);
        var url = "data:image/gif;base64," + Convert.ToBase64String(gif);
        Assert.That(PngFixture.Pdf(PdfImage.FromBytes(gif), html: $"<img src='{url}'>"),
            Is.EqualTo(PngFixture.Pdf(PdfImage.FromBytes(gif))));
        var background = PngFixture.Pdf(PdfImage.FromBytes(gif), html: "<div style='background:url(logo) no-repeat'>a</div>");
        Assert.That(PngFixture.ImageObjects(background)[0].Pixels, Is.EqualTo(Palette));
    }

    [Test]
    public void TheLimitsOfAPngApply()
    {
        var gif = Gif(2, 2, Frame(0, 0, 2, 2, Codes(Four)), Palette);
        Assert.That(PdfImage.FromBytes(gif, new() { MaxDimension = 2, MaxPixels = 4, MaxDecodedBytes = 12 }).PixelWidth, Is.EqualTo(2));
        foreach (var limits in new PdfImageLimits[] { new() { MaxDimension = 1 }, new() { MaxPixels = 3 }, new() { MaxDecodedBytes = 11 } })
            Assert.That(Assert.Throws<FactsPdfException>(() => PdfImage.FromBytes(gif, limits))!.Code, Is.EqualTo("FPDF1603"));
    }
}
