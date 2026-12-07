using System.IO.Compression;
using System.Text;
using NUnit.Framework;

namespace FactsPDF.Tests;

[TestFixture]
public sealed class FormControlAndInlineLayoutParityTests
{
    private static PdfFont CreateSyntheticFont(string family, short unitsPerEm, short xMin, short xMax, short xAvgCharWidth)
    {
        var bytes = FontFixture.Create(family: family,
            extraScalars: Enumerable.Range(' ', 95));
        var head = FontFixture.Table(bytes, "head");
        FontFixture.U16(bytes, head + 18, (ushort)unitsPerEm);
        FontFixture.U16(bytes, head + 36, unchecked((ushort)xMin));
        FontFixture.U16(bytes, head + 40, unchecked((ushort)xMax));
        var os2 = FontFixture.Table(bytes, "OS/2");
        FontFixture.U16(bytes, os2 + 2, unchecked((ushort)xAvgCharWidth));
        return PdfFont.FromBytes(bytes);
    }

    private static PdfOptions ControlFontOptions(bool tagged = false)
    {
        // Match DejaVu Serif / Sans / Sans Mono metrics used by Chrome's UA form control styles.
        var serif = CreateSyntheticFont("SerifTest", 2048, -1576, 4312, 1050);
        var sans = CreateSyntheticFont("SansTest", 2048, -2090, 3673, 1038);
        var mono = CreateSyntheticFont("MonoTest", 2048, -1142, 1470, 1233);
        var writer = Pdf.Write().WithFonts(f => f
            .Regular(serif)
            .Family("SansTest", sans)
            .Generic("sans-serif", "SansTest")
            .Family("MonoTest", mono)
            .Generic("monospace", "MonoTest"));
        return FontRoles.Snapshot(writer.Options) with
        {
            PageWidth = 300,
            PageHeight = 400,
            Margin = 20,
            Tagged = tagged,
        };
    }

    private static byte[] TinyPng()
    {
        // Minimal valid 2x2 RGBA PNG in memory.
        var png = new List<byte> { 137, 80, 78, 71, 13, 10, 26, 10 };
        void AddChunk(string type, byte[] data)
        {
            Span<byte> len = stackalloc byte[4];
            System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
            png.AddRange(len.ToArray());
            var typeBytes = Encoding.ASCII.GetBytes(type);
            png.AddRange(typeBytes);
            png.AddRange(data);
            var crc = Crc32(typeBytes, data);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(len, crc);
            png.AddRange(len.ToArray());
        }
        static uint Crc32(byte[] a, byte[] b)
        {
            uint crc = 0xffff_ffff;
            foreach (var x in a.Concat(b))
            {
                crc ^= x;
                for (var bit = 0; bit < 8; bit++)
                    crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xedb8_8320u : crc >> 1;
            }
            return crc ^ 0xffff_ffff;
        }
        var ihdr = new byte[13];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0, 4), 2);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4, 4), 2);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 6; // RGBA
        AddChunk("IHDR", ihdr);
        using var ms = new MemoryStream();
        using (var zlib = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true))
        {
            byte[] scanlines = [0, 255, 0, 0, 255, 255, 0, 0, 255, 0, 255, 0, 0, 255, 255, 0, 0, 255];
            zlib.Write(scanlines);
        }
        AddChunk("IDAT", ms.ToArray());
        AddChunk("IEND", []);
        return [.. png];
    }

    private static string StreamText(byte[] pdf) => Encoding.Latin1.GetString(pdf);

    [Test]
    public void InputTextUsesUaSansSerifAndMatchesChrome179PxWidth()
    {
        var options = ControlFontOptions();
        const string html = "<p>Before</p><input type='text' value='abc'><p>After</p>";
        using var output = new MemoryStream();
        PdfConverter.Convert(html, output, options);
        var stream = StreamText(output.ToArray());

        // Control box SVG uses width = 179px * 0.75 = 134.25pt and inner rounded edge 176.5.
        Assert.That(stream, Does.Contain("176.5 0.5 l"));
        Assert.That(stream, Does.Contain("/BaseFont /FactsPDFTest"));

        var pages = TextLayout.Layout(HtmlDocumentReader.ReadTree(html, options, default), options, default);
        var image = pages[0].Images.Single();
        Assert.That(image.Width, Is.EqualTo(179 * 0.75).Within(0.01));
    }

    [Test]
    public void TextareaMatchesChrome182PxWidthWithMonospaceMetrics()
    {
        var options = ControlFontOptions();
        const string html = "<p>Before</p><textarea>Sample</textarea><p>After</p>";
        using var output = new MemoryStream();
        PdfConverter.Convert(html, output, options);
        var stream = StreamText(output.ToArray());

        // 20 cols * ceil(8.0273) = 161px + 15px gutter + 6px edges = 182px; top edge ends at 182 - 2.5 = 179.5.
        Assert.That(stream, Does.Contain("179.5 0.5 l"));

        var pages = TextLayout.Layout(HtmlDocumentReader.ReadTree(html, options, default), options, default);
        var image = pages[0].Images.Single();
        Assert.That(image.Width, Is.EqualTo(182 * 0.75).Within(0.01));
    }

    [TestCase("width:0px;height:48pt")]
    [TestCase("width:48pt;height:0px")]
    [TestCase("width:48pt;height:48pt;max-width:0px")]
    [TestCase("width:48pt;height:48pt;max-height:0px")]
    public void ZeroSizedInlineImageKeepsBorderAndBackgroundWithoutDrawingImageOrFigure(string sizeDecl)
    {
        var png = TinyPng();
        var options = ControlFontOptions(tagged: true) with
        {
            Images = new Dictionary<string, PdfImage> { ["sample.png"] = PdfImage.FromBytes(png) },
        };
        var html = $"<img style='{sizeDecl};border:1pt solid #444;background:#e8eef8' src='sample.png' alt='sample'>";
        using var output = new MemoryStream();
        PdfConverter.Convert(html, output, options);
        var pdf = StreamText(output.ToArray());

        Assert.That(pdf, Does.Not.Contain(" Do "), "Zero-sized image must not invoke an XObject Do operator.");
        Assert.That(pdf, Does.Not.Contain("/Figure"), "Decoration-only zero-sized image should not emit a /Figure tag.");
        Assert.That(pdf, Does.Contain("0.91 0.933 0.973 rg"), "Background fill #e8eef8 must still be painted.");
        Assert.That(pdf, Does.Contain("0.267 0.267 0.267 rg"), "Border #444 must still be painted.");
    }

    [TestCase("<code>Sample code</code>")]
    [TestCase("<small>Sample small</small>")]
    [TestCase("<sub>Sample sub</sub>")]
    public void StandaloneInlineTagsUseBodyStrutNotInnerInlineStyle(string inlineElement)
    {
        var options = ControlFontOptions();
        var body = $"<p>Before</p>{inlineElement}<p>After</p>";
        var pages = TextLayout.Layout(HtmlDocumentReader.ReadTree(body, options, default), options, default);

        var root = HtmlDocumentReader.ReadTree(body, options, default);
        var docBody = (BlockNode)root.Children[0];
        var anon = docBody.Children.OfType<Paragraph>().Single(p => p.IsAnonymous);
        Assert.That(anon.Style.FontSize, Is.EqualTo(12).Within(0.01));

        // Compare <p>After</p> baseline against an explicit margin:0 paragraph holding the same inline element.
        var afterY = pages[0].Runs.Last().Baseline;
        Assert.That(afterY, Is.GreaterThan(0));
        var withBlockStrut = TextLayout.Layout(HtmlDocumentReader.ReadTree($"<p>Before</p><p style='margin:0'>{inlineElement}</p><p>After</p>", options, default), options, default);
        Assert.That(afterY, Is.EqualTo(withBlockStrut[0].Runs.Last().Baseline).Within(0.01));
    }

    [TestCase("<div style='font-family:monospace;width:6.1ch'><span style='word-break:break-all'>bbbbbbbbbb</span></div>", "bbbbbb", "bbbb")]
    [TestCase("<div style='font-family:monospace;width:6.1ch'>aaaaaaa<span style='word-break:break-all'>bbb</span></div>", "aaaaaaa", "bbb")]
    [TestCase("<div style='font-family:monospace;width:6.1ch'>aaaa<span style='word-break:break-all'>bbbbbbbbbbb</span>ccccc</div>", "aaaabb", "bbbbbb", "bb", "bccccc")]
    [TestCase("<div style='font-family:monospace;width:15ch;word-break:break-all'>A simple <span style='word-break:keep-all'>sentence</span> in english.</div>", "A simple", "sentence in eng", "lish.")]
    public void InlineWordBreakAppliesPerSpanInAnonymousParagraphs(string html, params string[] expectedLines)
    {
        var options = new PdfOptions { PageWidth = 300, PageHeight = 400, Margin = 20 };
        var pages = TextLayout.Layout(HtmlDocumentReader.ReadTree(html, options, default), options, default);
        var lines = pages.SelectMany(page => page.Runs)
            .GroupBy(run => Math.Round(run.Baseline, 1))
            .OrderByDescending(group => group.Key)
            .Select(group => string.Concat(group.OrderBy(run => run.X).Select(run => run.Text)).TrimEnd())
            .ToArray();
        Assert.That(lines, Is.EqualTo(expectedLines));
    }

    [Test]
    public void LineBreakAnalyzerTracksMixedInlineStylesAndDiscard()
    {
        const string sample = "aaaabbbbbb123";
        Span<int> scalars = stackalloc int[sample.Length];
        Span<byte> styles = stackalloc byte[sample.Length];
        for (var i = 0; i < sample.Length; i++)
        {
            scalars[i] = sample[i];
            styles[i] = i is >= 4 and < 10
                ? LineBreakAnalyzer.PackStyle(LineBreakStrictness.Normal, WordBreakMode.BreakAll)
                : LineBreakAnalyzer.PackStyle(LineBreakStrictness.Normal, WordBreakMode.Normal);
        }

        var full = new LineBreakAnalyzer();
        full.Reset(LineBreakStrictness.Normal, WordBreakMode.Normal);
        full.Append(scalars, styles, final: true);
        var fullBreaks = full.Breaks.ToArray();

        for (var i = 5; i <= 9; i++)
            Assert.That(fullBreaks[i], Is.EqualTo(LineBreakAnalyzer.Allowed), $"Break should be allowed inside break-all span at index {i}.");
        Assert.That(fullBreaks[11], Is.EqualTo(LineBreakAnalyzer.No), "Digit boundary after span must remain unbroken under Normal.");
        Assert.That(fullBreaks[12], Is.EqualTo(LineBreakAnalyzer.No), "Digit boundary must remain unbroken under Normal.");

        var chunked = new LineBreakAnalyzer();
        chunked.Reset(LineBreakStrictness.Normal, WordBreakMode.Normal);
        chunked.Append(scalars[..7], styles[..7], final: false);
        var dropped = chunked.Discard(5);
        Assert.That(dropped, Is.GreaterThan(0));
        chunked.Append(scalars[7..], styles[7..], final: true);
        Assert.That(chunked.Breaks.ToArray(), Is.EqualTo(fullBreaks[dropped..]));

        // KeepAll and LineBreakStrictness.Anywhere in one mixed run: CJK ideographs (U+4E2D) keep together under KeepAll
        // and break anywhere under LineBreakStrictness.Anywhere.
        int[] mixed = [0x4E2D, 0x4E2D, 0x4E2D, (int)'x', (int)'y'];
        byte[] mixedStyles =
        [
            LineBreakAnalyzer.PackStyle(LineBreakStrictness.Normal, WordBreakMode.KeepAll),
            LineBreakAnalyzer.PackStyle(LineBreakStrictness.Normal, WordBreakMode.KeepAll),
            LineBreakAnalyzer.PackStyle(LineBreakStrictness.Normal, WordBreakMode.KeepAll),
            LineBreakAnalyzer.PackStyle(LineBreakStrictness.Anywhere, WordBreakMode.Normal),
            LineBreakAnalyzer.PackStyle(LineBreakStrictness.Anywhere, WordBreakMode.Normal),
        ];
        full.Reset(LineBreakStrictness.Normal, WordBreakMode.Normal);
        full.Append(mixed, mixedStyles, final: true);
        Assert.That(full.Breaks[1], Is.EqualTo(LineBreakAnalyzer.No));
        Assert.That(full.Breaks[2], Is.EqualTo(LineBreakAnalyzer.No));
        Assert.That(full.Breaks[4], Is.EqualTo(LineBreakAnalyzer.Allowed));
    }

    [TestCase("<input type='text' value='abc'>")]
    [TestCase("<input type='text' placeholder='hint'>")]
    public void TextInputStrokesOpaque767676BorderWithoutAlphaState(string control)
    {
        var options = ControlFontOptions();
        using var output = new MemoryStream();
        PdfConverter.Convert(control, output, options);
        var stream = StreamText(output.ToArray());

        Assert.That(stream, Does.Contain(" 0.4627 0.4627 0.4627 RG 1 w 4 M 0.5 2.5 m"));
        Assert.That(stream, Does.Not.Contain("/ABF gs"));
    }

    [Test]
    public void TextareaSitsOnBottomMarginEdgeLikeChromeInlineBlockOverflow()
    {
        var options = ControlFontOptions();
        const string html = "<p>Before</p><p>X <textarea>Sample textarea</textarea></p><p>After</p>";
        var pages = TextLayout.Layout(HtmlDocumentReader.ReadTree(html, options, default), options, default);
        var image = pages[0].Images.Single();
        var xRun = pages[0].Runs.Single(run => run.Text.StartsWith('X'));
        var textareaBottom = options.PageHeight - (image.Top + image.Height);
        Assert.That(textareaBottom, Is.EqualTo(xRun.Baseline).Within(0.05));
    }

    [Test]
    public void OpenPseudoClassMatchesOpenDetailsAndSkipsClosedDetails()
    {
        const string html = "<details id='o' open><summary>S1</summary></details><details id='c'><summary>S2</summary></details>";
        var matched = SelectorOracle.Matched("details:open", html);
        Assert.That(matched, Is.EqualTo(new[] { "o" }));
    }

    [Test]
    public void NewSourceFileHasNoBom()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", ".."));
        var path = Path.Combine(repoRoot, "tests", "FactsPDF.Tests", "FormControlAndInlineLayoutParityTests.cs");
        if (!File.Exists(path)) return;
        var bytes = File.ReadAllBytes(path);
        var bom = Encoding.UTF8.GetPreamble();
        Assert.That(bytes.AsSpan(0, Math.Min(bytes.Length, bom.Length)).SequenceEqual(bom), Is.False);
    }
}
