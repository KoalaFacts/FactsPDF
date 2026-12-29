using System.Text;
using System.Xml;

namespace FactsPDF;

/// <summary>
/// An SVG file supplied as an image. The XML is read once into the start and end tokens <see cref="SvgReader"/>
/// draws an inline svg from, with the file's own CSS folded into presentation attributes; what is never rendered
/// (metadata, scripts, titles, editor data in other namespaces) is left out. No page CSS reaches an image.
/// </summary>
internal sealed class SvgFile
{
    private const int MaxElements = 50_000;

    private SvgFile(List<HtmlToken> tokens, double width, double height, SvgFileSize size)
    {
        Tokens = tokens;
        Width = width;
        Height = height;
        Size = size;
    }

    internal List<HtmlToken> Tokens { get; }
    /// <summary>The natural size in CSS px, or the terms of the ratio when the file has only a viewBox.</summary>
    internal double Width { get; }
    internal double Height { get; }
    internal SvgFileSize Size { get; }

    /// <summary>Whether the bytes are XML text, which only an SVG image is.</summary>
    internal static bool Recognizes(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith("\uFEFF"u8)) bytes = bytes[3..];
        var start = bytes.IndexOfAnyExcept(" \t\r\n"u8);
        return start >= 0 && bytes[start] == '<';
    }

    internal static SvgFile Read(byte[] bytes, PdfImageLimits limits, CancellationToken cancellation)
    {
        var settings = new XmlReaderSettings
        {
            // The document type is skipped: no entity is declared or expanded and nothing is loaded.
            DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, IgnoreComments = true,
            IgnoreProcessingInstructions = true, MaxCharactersInDocument = limits.MaxBytes,
        };
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            using var reader = XmlReader.Create(stream, settings);
            return Read(reader, cancellation);
        }
        catch (XmlException error)
        {
            throw JpegErrors.Invalid($"The SVG image is not well-formed XML (line {error.LineNumber}, column {error.LinePosition}); a browser does not draw it either.");
        }
    }

    // An element as read: its name, its attributes under the reader's lower-case names, and its end tag.
    private sealed record Node(string Name, List<KeyValuePair<string, string>> Attributes, bool Empty);

    private static SvgFile Read(XmlReader xml, CancellationToken cancellation)
    {
        var nodes = new List<Node?>(); // null closes the innermost open element
        var css = new StringBuilder();
        var elements = 0;
        xml.MoveToContent();
        if (xml.NodeType != XmlNodeType.Element || xml.LocalName != "svg" || xml.NamespaceURI != SvgReader.Namespace)
            throw JpegErrors.Invalid($"An XML image must have an svg root element in the namespace {SvgReader.Namespace}.");
        var more = true;
        while (more)
        {
            cancellation.ThrowIfCancellationRequested();
            if (xml.NodeType == XmlNodeType.Element)
            {
                if (++elements > MaxElements) throw JpegErrors.Limit($"An SVG image supports at most {MaxElements} elements.");
                if (xml.NamespaceURI == SvgReader.Namespace && xml.LocalName == "style")
                {
                    var type = xml.GetAttribute("type");
                    var media = xml.GetAttribute("media");
                    if (media is not (null or "" or "all"))
                        throw JpegErrors.Unsupported("A media attribute on an SVG image's style element is not supported.");
                    var text = xml.ReadElementContentAsString(); // moves past the end tag
                    if (type is null or "" || type.Trim().Equals("text/css", StringComparison.OrdinalIgnoreCase)) css.Append(text).Append('\n');
                    more = !xml.EOF;
                    continue;
                }
                if (xml.NamespaceURI != SvgReader.Namespace || xml.LocalName is "metadata" or "script" or "title" or "desc")
                {
                    xml.Skip();
                    more = !xml.EOF;
                    continue;
                }
                nodes.Add(new(xml.LocalName, Attributes(xml), xml.IsEmptyElement));
            }
            else if (xml.NodeType == XmlNodeType.EndElement) nodes.Add(null);
            more = xml.Read();
        }
        return Build(nodes, SvgFileStyles.Parse(css.ToString(), cancellation), cancellation);
    }

    private static List<KeyValuePair<string, string>> Attributes(XmlReader xml)
    {
        var attributes = new List<KeyValuePair<string, string>>(xml.AttributeCount);
        // SvgDropShadow reads every attribute of a filter; colour properties without effect elsewhere count there.
        var filter = FilterElement(xml.LocalName);
        for (var more = xml.MoveToFirstAttribute(); more; more = xml.MoveToNextAttribute())
        {
            // Namespace declarations and the attributes of other vocabularies (xlink, xml, an editor's own).
            if (xml.NamespaceURI.Length > 0) continue;
            if (filter) { attributes.Add(new(xml.LocalName.ToLowerInvariant(), xml.Value)); continue; }
            var name = xml.LocalName switch
            {
                "viewBox" => "viewbox",
                "preserveAspectRatio" => "preserveaspectratio",
                "pathLength" => "pathlength",
                "clipPathUnits" => "clippathunits",
                // XML names are case-sensitive: in any other spelling these are unknown and ignored.
                "viewbox" or "preserveaspectratio" or "pathlength" or "clippathunits" => null,
                var other => other,
            };
            if (name is not null && !SvgFileStyles.WithoutEffect(name)) attributes.Add(new(name, xml.Value));
        }
        xml.MoveToElement();
        return attributes;
    }

    private static bool FilterElement(string name) => name == "filter" || name.StartsWith("fe", StringComparison.Ordinal);

    private static SvgFile Build(List<Node?> nodes, SvgFileStyles styles, CancellationToken cancellation)
    {
        var tokens = new List<HtmlToken>(nodes.Count);
        var open = new Stack<string>();
        (double, double, SvgFileSize) size = default;
        foreach (var node in nodes)
        {
            cancellation.ThrowIfCancellationRequested();
            if (node is null)
            {
                tokens.Add(new(HtmlTokenKind.End, open.Pop(), false, 0));
                continue;
            }
            var filter = FilterElement(node.Name);
            var attributes = filter ? node.Attributes : styles.Apply(node.Name, node.Attributes);
            if (tokens.Count == 0) size = Root(attributes);
            var name = node.Name == "clipPath" ? "clippath" : filter ? node.Name.ToLowerInvariant() : node.Name;
            tokens.Add(new AttributedHtmlToken(name, new HtmlAttributes([.. attributes]), node.Empty, 0));
            if (!node.Empty) open.Push(name);
        }
        return new(tokens, size.Item1, size.Item2, size.Item3);
    }

    // The natural size of the image, and the viewBox Chrome gives an image that has a size but none of its own.
    private static (double Width, double Height, SvgFileSize Size) Root(List<KeyValuePair<string, string>> attributes)
    {
        string? Value(string name)
        {
            foreach (var (key, value) in attributes) if (key == name) return value.Trim();
            return null;
        }
        foreach (var (name, _) in attributes)
            if (!SvgReader.RootAttribute(name) && !(name is "id" or "class" || name.StartsWith("data-", StringComparison.Ordinal) || HtmlAttributeNames.Ignored(name)))
                throw JpegErrors.Unsupported($"The attribute or property '{name}' is not supported on the svg element of an SVG image.");
        double? Side(string name)
        {
            if (Value(name) is not { } value || value is "auto" || value.EndsWith('%')) return null;
            return SvgReader.Length(value, -1, name, nonNegative: true);
        }
        var (width, height) = (Side("width"), Side("height"));
        if (width <= 0 || height <= 0) throw JpegErrors.Unsupported("An SVG image needs a positive width and height.");
        (double Width, double Height)? box = null;
        if (Value("viewbox") is { } viewBox)
        {
            var (_, _, boxWidth, boxHeight) = SvgReader.ViewBox(viewBox, -1);
            box = (boxWidth, boxHeight);
        }
        // Sizing belongs to the img; the drawing fills the box it gets.
        attributes.RemoveAll(a => a.Key is "width" or "height");
        if (width is { } w && height is { } h)
        {
            if (box is null)
            {
                attributes.RemoveAll(a => a.Key == "preserveaspectratio");
                attributes.Add(new("viewbox", FormattableString.Invariant($"0 0 {w:R} {h:R}")));
                attributes.Add(new("preserveaspectratio", "none"));
            }
            return (w, h, SvgFileSize.Natural);
        }
        if (box is not { } ratio) return (width ?? 300, height ?? 150, SvgFileSize.Sides);
        if (Value("preserveaspectratio") is { } align && align.StartsWith("none", StringComparison.Ordinal))
            throw JpegErrors.Unsupported("An SVG image with preserveAspectRatio=\"none\" needs a width and a height.");
        if (width is { } known) return (known, known * ratio.Height / ratio.Width, SvgFileSize.Natural);
        if (height is { } side) return (side * ratio.Width / ratio.Height, side, SvgFileSize.Natural);
        return (ratio.Width, ratio.Height, SvgFileSize.Ratio);
    }

    /// <summary>The drawing, read once per conversion with a stylesheet that has no rules.</summary>
    internal SvgGraphic Draw(CssStylesheets sheets, PdfOptions options, CancellationToken cancellation)
    {
        var document = new SvgDocument(options.MaxDisplayCommands, cancellation);
        var position = 0;
        var graphic = SvgReader.Read(Tokens, ref position, document, sheets, [CssElement.From(Tokens[0], 0)], 0, options.MaxDepth, new(0, 0, 0));
        document.Resolve(Tokens);
        return graphic;
    }
}

/// <summary>What an SVG image says about its size: a natural size, only a ratio, or sides without a ratio.</summary>
internal enum SvgFileSize : byte { Natural, Ratio, Sides }
