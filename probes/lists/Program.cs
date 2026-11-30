using System.Text.Json;
using FactsPDF;

// Verification-only direct public API host: input.html output.pdf font-manifest.json.
if (args.Length != 3) return 2;
using var manifest = JsonDocument.Parse(File.ReadAllText(args[2]));
var fonts = manifest.RootElement.GetProperty("roles").GetProperty("normal").EnumerateArray()
    .Select(path => PdfFont.FromBytes(File.ReadAllBytes(path.GetString()!))).ToArray();
var options = new PdfOptions { Fonts = fonts, SubsetFonts = true };
var html = File.ReadAllText(args[0]);
byte[] Convert(string input, PdfOptions settings)
{
    using var output = new MemoryStream();
    PdfConverter.Convert(input, output, settings);
    return output.ToArray();
}
var pdf = Convert(html, options);
File.WriteAllBytes(args[1], pdf);
var errors = new List<object>();
foreach (var (name, input, settings, expected) in new[]
{
    // Lists nest past two levels and number from zero or below as in Chrome (wave C13; rendered below);
    // text directly in a list and ordinals outside -999999..999999 still fail.
    ("third-level-text", "<ol><li><ul><li><ol>Loose text</ol></li></ul></li></ol>", options, "FPDF1101"),
    ("orphan", "<li>A</li>", options, "FPDF1101"),
    ("attribute", "<ol start='1000000'><li>A</li></ol>", options, "FPDF1103"),
    // list-style-type is now a recognized, bounded property. An unsupported
    // marker VALUE must fail FPDF1202 (rather than the old unknown-property
    // FPDF1201); keep checking the exact diagnostic and untouched destination.
    ("list-css", "<ul style='list-style-type:diamond'><li>A</li></ul>", options, "FPDF1202"),
    ("marker-style", "<style>@font-face{font-family:W;src:url(w.woff2)}</style><ol><li style='font-family:W'><p style='font-family:serif'>A</p></li></ol>", options, "FPDF1508"),
    ("pages", html, options with { MaxPages = 1 }, "FPDF1303"),
    ("commands", "<ul><li>A</li><li>B</li></ul>", options with { MaxDisplayCommands = 3 }, "FPDF1401"),
    ("bytes", "<ol><li>A</li></ol>", options with { MaxOutputBytes = 100 }, "FPDF1401")
})
{
    using var output = new MemoryStream(); output.Write("sentinel"u8); output.Position = 2;
    try { PdfConverter.Convert(input, output, settings); throw new InvalidOperationException("Expected failure: " + name); }
    catch (FactsPdfException error)
    {
        if (error.Code != expected || output.Position != 2 || !output.ToArray().AsSpan().SequenceEqual("sentinel"u8))
            throw new InvalidOperationException("Wrong diagnostic or changed output: " + name, error);
        errors.Add(new { name, code = error.Code, sourceOffset = error.SourceOffset, outputUnchanged = true });
    }
}
var rendered = new List<string>();
foreach (var (name, input) in new[]
{
    ("third-level", "<ol><li>A<ul><li>B<ol><li>C<ul><li>D</li></ul></li></ol></li></ul></li></ol>"),
    ("zero-start", "<ol start='0'><li>A</li></ol>"),
    ("negative-value", "<ol><li value='-2'>A</li></ol>")
})
{
    if (!Convert(input, options).AsSpan().StartsWith("%PDF-"u8)) throw new InvalidOperationException("Expected a PDF: " + name);
    rendered.Add(name);
}
using (var output = new MemoryStream())
{
    output.Write("sentinel"u8); output.Position = 2;
    try { PdfConverter.Convert(html, output, options, new CancellationToken(true)); throw new InvalidOperationException("Expected cancellation"); }
    catch (OperationCanceledException)
    {
        if (output.Position != 2 || !output.ToArray().AsSpan().SequenceEqual("sentinel"u8)) throw new InvalidOperationException("Cancellation changed output");
        errors.Add(new { name = "cancelled", code = "cancelled", sourceOffset = -1, outputUnchanged = true });
    }
}
if (!Convert(html, options).AsSpan().SequenceEqual(pdf)) throw new InvalidOperationException("Success/failure/success differs");
Console.WriteLine(JsonSerializer.Serialize(new { bytes = pdf.Length, errors, rendered, recoveryByteEquality = true }));
return 0;
