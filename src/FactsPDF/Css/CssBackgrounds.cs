using System.Globalization;
using FactsPDF.CssSyntax;

namespace FactsPDF;

/// <summary>
/// The background shorthand with an image or several values, background-image, and the properties that place the
/// image (CSS Backgrounds 3). One image is painted: a linear gradient as large as the box, or a url().
/// </summary>
internal static class CssBackgrounds
{
    private const string Unsupported = "FPDF1202";

    /// <summary>One longhand: its value as normalised text and, for an image, the compiled image.</summary>
    internal readonly record struct Part(CssProperty Property, string Name, string Value, int Offset, object? Image = null);

    /// <summary>The longhands the background shorthand resets besides the colour.</summary>
    internal static readonly (CssProperty Property, string Name)[] Resets =
    [
        (CssProperty.BackgroundClip, "background-clip"), (CssProperty.BackgroundImage, "background-image"),
        (CssProperty.BackgroundSize, "background-size"), (CssProperty.BackgroundPosition, "background-position"),
        (CssProperty.BackgroundRepeat, "background-repeat"),
    ];

    /// <summary>Whether a background value is more than one colour or keyword.</summary>
    internal static bool IsLayer(CssDeclarationNode node)
    {
        var count = 0;
        for (var i = 0; i < node.Values.Count; i++)
        {
            if (IsSpace(node.Values[i])) continue;
            if (++count > 1 || IsImage(node.Values[i])) return true;
        }
        return false;
    }

    internal static List<Part> Compile(string name, CssDeclarationNode node)
    {
        var values = node.Values.Where(v => !IsSpace(v)).ToList();
        if (values.Count == 0) throw new FactsPdfException(Unsupported, "Empty CSS declaration.", node.Span.Start);
        if (name == "background") return Shorthand(values, node);
        var property = name switch
        {
            "background-image" => CssProperty.BackgroundImage, "background-size" => CssProperty.BackgroundSize,
            "background-position" => CssProperty.BackgroundPosition, _ => CssProperty.BackgroundRepeat
        };
        var offset = values[0].Span.Start;
        if (values.Count == 1 && Ident(values[0]) is "inherit" or "initial" or "unset" or "revert" or "revert-layer")
            return [new(property, name, Ident(values[0])!, offset)];
        if (property == CssProperty.BackgroundImage)
        {
            if (values.Count == 1 && Ident(values[0]) == "none") return [new(property, name, "none", offset)];
            if (values.Count == 1 && IsImage(values[0]))
                return [new(property, name, CssVariables.Text(node.Values), offset, Image(values[0]))];
            throw new FactsPdfException(Unsupported, "background-image supports only none, one url() and one linear-gradient().", offset);
        }
        // Only the first image exists, so only the first item of a list applies.
        var end = values.FindIndex(v => v is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Comma });
        var first = end < 0 ? values : values.GetRange(0, end);
        return [new(property, name, Terms(first), offset)];
    }

    private static List<Part> Shorthand(List<CssSyntaxComponent> values, CssDeclarationNode node)
    {
        string? color = null, image = null;
        var colorOffset = node.Span.Start;
        object? compiled = null;
        List<CssSyntaxComponent> position = [], size = [], repeat = [];
        var afterSlash = false;
        foreach (var value in values)
        {
            var offset = value.Span.Start;
            var word = Ident(value);
            var sizing = afterSlash && size.Count < 2 && (word is "auto" or "cover" or "contain" || IsLength(value));
            if (sizing) { size.Add(value); continue; }
            if (afterSlash && size.Count == 0) throw Invalid(offset);
            if (value is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Delim, Value: "/" } } && position.Count > 0 && !afterSlash)
                afterSlash = true;
            else if (IsImage(value) && image is null)
            {
                image = CssVariables.Text(node.Values);
                compiled = Image(value);
            }
            else if (word == "none" && image is null) image = word;
            else if (word is "repeat" or "no-repeat" or "repeat-x" or "repeat-y" or "space" or "round" && repeat.Count < 2) repeat.Add(value);
            else if (word is "left" or "right" or "top" or "bottom" or "center" || IsLength(value))
            {
                if (afterSlash || position.Count == 4) throw Invalid(offset);
                position.Add(value);
            }
            // The canvas never scrolls, and scroll is the initial value.
            else if (word == "scroll") { }
            else if (word is "fixed" or "local" or "border-box" or "padding-box" or "content-box" or "text")
                throw new FactsPdfException(Unsupported, $"'{word}' is not supported in the background shorthand.", offset);
            else if (value is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Comma })
                throw new FactsPdfException(Unsupported, "Only one background layer is supported.", offset);
            else if (color is null)
            {
                color = Color(value);
                colorOffset = offset;
            }
            else throw Invalid(offset);
        }
        if (afterSlash && size.Count == 0) throw Invalid(node.Span.Start);
        var at = node.Span.Start;
        return
        [
            new(CssProperty.BackgroundColor, "background", color ?? "transparent", colorOffset),
            new(CssProperty.BackgroundClip, "background-clip", "initial", at),
            new(CssProperty.BackgroundImage, "background-image", compiled is null ? "none" : image!, at, compiled),
            new(CssProperty.BackgroundSize, "background-size", size.Count == 0 ? "initial" : Terms(size), at),
            new(CssProperty.BackgroundPosition, "background-position", position.Count == 0 ? "initial" : Terms(position), at),
            new(CssProperty.BackgroundRepeat, "background-repeat", repeat.Count == 0 ? "initial" : Terms(repeat), at),
        ];
    }

    /// <summary>The normalised term of a colour component, validated: a keyword or a hex colour.</summary>
    internal static string Color(CssSyntaxComponent value)
    {
        if (CssSyntaxAdapter.CanonicalColor(value) is not CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident or CssSyntaxTokenKind.Hash } token })
            throw Invalid(value.Span.Start);
        var term = (token.Kind == CssSyntaxTokenKind.Hash ? "#" + token.Value : token.Value).ToLowerInvariant();
        _ = CssPaintValues.Background(term, value.Span.Start);
        return term;
    }

    // The terms as written, in lower case; a function (calc() that did not reduce) keeps its text.
    private static string Terms(List<CssSyntaxComponent> values) => string.Join(' ', values.ConvertAll(value => value switch
    {
        CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Percentage } token } => token.Value + "%",
        CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Dimension } token } => (token.Value + token.Unit).ToLowerInvariant(),
        CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Number } token } => CssBackgrounds.Number(token) == 0 ? "0" : token.Value,
        CssTokenComponent { Token: var token } => token.Value.ToLowerInvariant(),
        _ => CssVariables.Text([value]).Replace(" ", "").ToLowerInvariant()
    }));

    /// <summary>
    /// Whether a compiled background-size leaves an image without a size of its own as large as the box: every
    /// keyword does, and 100%.
    /// </summary>
    internal static bool SizeFillsBox(string value) =>
        Array.TrueForAll(value.Split(' '), term => term is "auto" or "cover" or "contain" || term[^1] == '%' && Leading(term) == 100);

    /// <summary>
    /// Whether a compiled background-position leaves an image as large as the box in place: a percentage or
    /// keyword divides the space it leaves, which is none.
    /// </summary>
    internal static bool PositionKeepsBox(string value) =>
        Array.TrueForAll(value.Split(' '), term => term is "left" or "right" or "top" or "bottom" or "center" || term[^1] == '%' || Leading(term) == 0);

    private static double Leading(string term)
    {
        var end = 0;
        while (end < term.Length && (char.IsAsciiDigit(term[end]) || term[end] is '+' or '-' or '.')) end++;
        return double.TryParse(term.AsSpan(0, end), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : double.NaN;
    }

    /// <summary>The tiling of each axis of a compiled background-repeat.</summary>
    internal static (BackgroundTiling X, BackgroundTiling Y) Tiling(string value)
    {
        if (value == "repeat-x") return (BackgroundTiling.Repeat, BackgroundTiling.None);
        if (value == "repeat-y") return (BackgroundTiling.None, BackgroundTiling.Repeat);
        static BackgroundTiling One(string term) => term switch
        {
            "no-repeat" => BackgroundTiling.None, "space" => BackgroundTiling.Space, "round" => BackgroundTiling.Round, _ => BackgroundTiling.Repeat
        };
        var terms = value.Split(' ');
        return (One(terms[0]), One(terms[^1]));
    }

    /// <summary>The computed background image of a url(), with the winning size, position and repetition (null when initial).</summary>
    internal static BackgroundImage Place(PdfImage image, string? size, string? position, string? repeat, int offset,
        double rootFontSize, double elementFontSize)
    {
        var fit = size switch { "cover" => BackgroundFit.Cover, "contain" => BackgroundFit.Contain, _ => BackgroundFit.Lengths };
        CssLength? Length(string term) => term == "auto" ? null
            : CssBoxValues.Length(term, offset, rootFontSize, allowRem: true, elementFontSize, allowEm: true);
        CssLength? width = null, height = null;
        if (fit == BackgroundFit.Lengths && size is not null)
        {
            var terms = size.Split(' ');
            width = Length(terms[0]);
            if (terms.Length > 1) height = Length(terms[1]);
        }
        var (x, y) = CssObjectValues.Position(position ?? "0 0", offset, rootFontSize, elementFontSize);
        var (tilingX, tilingY) = Tiling(repeat ?? "repeat");
        return new(image, fit, width, height, x, y, tilingX, tilingY);
    }

    internal static bool IsLength(CssSyntaxComponent value) => value is CssTokenComponent
    { Token.Kind: CssSyntaxTokenKind.Dimension or CssSyntaxTokenKind.Percentage or CssSyntaxTokenKind.Number };

    internal static double Number(CssSyntaxToken token) =>
        double.TryParse(token.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : double.NaN;

    internal static string? Ident(CssSyntaxComponent value) =>
        value is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } token } ? token.Value.ToLowerInvariant() : null;

    internal static bool IsSpace(CssSyntaxComponent value) => value is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace };

    private static object Image(CssSyntaxComponent value)
    {
        var url = value switch
        {
            CssTokenComponent { Token: var token } => token.Value,
            CssFunctionComponent { Values: var values } function when function.Name.Equals("url", StringComparison.OrdinalIgnoreCase) =>
                values.Where(v => !IsSpace(v)).ToList() is [CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.String } text }] ? text.Value : throw Invalid(value.Span.Start),
            _ => null
        };
        return url is null ? CssLinearGradient.Compile((CssFunctionComponent)value) : new CssImageUrl(url);
    }

    private static bool IsImage(CssSyntaxComponent value) =>
        value is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Url } || value is CssFunctionComponent function && IsImage(function);

    private static bool IsImage(CssFunctionComponent function) =>
        function.Name.EndsWith("gradient", StringComparison.OrdinalIgnoreCase)
        || function.Name.ToLowerInvariant() is "url" or "src" or "image-set" or "-webkit-image-set" or "cross-fade" or "-webkit-cross-fade" or "element" or "paint" or "image";

    private static FactsPdfException Invalid(int offset) => new(Unsupported,
        "background takes one colour, none, one url() or one linear-gradient(), a position and size, repeat keywords and scroll.", offset);
}

/// <summary>The address in a url() background image: the name of a supplied image or a data URL.</summary>
internal sealed record CssImageUrl(string Source);

/// <summary>A linear-gradient() as written: lengths and currentcolor are resolved for each element.</summary>
internal sealed class CssLinearGradient
{
    // Every box writes its own copy of the stops, so their number is bounded.
    private const int MaxStops = 64;
    private readonly record struct Stop(string Color, string? Position, int Offset);

    private double angle = 180;
    private int sideX, sideY;
    private readonly List<Stop> stops = [];

    internal bool UsesCurrentColor => stops.Exists(stop => stop.Color == "currentcolor");

    internal static CssLinearGradient Compile(CssFunctionComponent function)
    {
        var name = function.Name.ToLowerInvariant();
        // The prefixed form starts at a side and turns anticlockwise from the right.
        var prefixed = name == "-webkit-linear-gradient";
        if (name != "linear-gradient" && !prefixed)
            throw Fail($"{name}() is not supported as a background image; use url() or linear-gradient().", function.Span.Start);
        var gradient = new CssLinearGradient();
        var item = new List<CssSyntaxComponent>();
        var index = 0;
        foreach (var value in function.Values)
        {
            if (CssBackgrounds.IsSpace(value)) continue;
            if (value is not CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Comma }) { item.Add(value); continue; }
            gradient.Add(item, index++, prefixed, value.Span.Start);
            item.Clear();
        }
        gradient.Add(item, index, prefixed, function.Span.Start);
        if (gradient.stops.Count > MaxStops) throw Fail($"linear-gradient() supports at most {MaxStops} colour stops.", function.Span.Start);
        if (gradient.stops.Count < 2) throw Fail("linear-gradient() needs at least two colour stops.", function.Span.Start);
        return gradient;
    }

    private void Add(List<CssSyntaxComponent> item, int index, bool prefixed, int offset)
    {
        if (item.Count == 0) throw Fail("linear-gradient() has an empty argument.", offset);
        offset = item[0].Span.Start;
        if (index == 0 && Direction(item, prefixed)) return;
        if (item.Count == 1 && CssBackgrounds.IsLength(item[0]))
            throw Fail("A colour hint (a position between two colour stops) is not supported in linear-gradient().", offset);
        // The colour comes before or after its one or two positions.
        var at = CssBackgrounds.IsLength(item[0]) ? item.Count - 1 : 0;
        // CSS Color 4 mixes a gradient in Oklab when a stop is not a legacy sRGB colour.
        if (item[at] is CssFunctionComponent function && function.Name.ToLowerInvariant() is not ("rgb" or "rgba" or "hsl" or "hsla" or "hwb"))
            throw Fail($"{function.Name.ToLowerInvariant()}() is not supported in linear-gradient(); use rgb(), hsl(), hwb(), hex or a named colour.", offset);
        var color = CssBackgrounds.Color(item[at]);
        item.RemoveAt(at);
        if (item.Count > 2) throw Fail("A colour stop takes at most two positions.", offset);
        if (item.Count == 0) stops.Add(new(color, null, offset));
        foreach (var position in item)
        {
            if (position is not CssTokenComponent { Token: var token } || !CssBackgrounds.IsLength(position)
                || token.Kind == CssSyntaxTokenKind.Number && CssBackgrounds.Number(token) != 0)
                throw Fail("A colour stop takes a length or percentage position.", position.Span.Start);
            var term = token.Kind switch
            {
                CssSyntaxTokenKind.Number => "0",
                CssSyntaxTokenKind.Percentage => token.Value + "%",
                _ => (token.Value + token.Unit).ToLowerInvariant()
            };
            stops.Add(new(color, term, position.Span.Start));
            // Reports an unknown unit now; the used value waits for the element's font sizes.
            _ = Position(stops[^1], 12, 12);
        }
    }

    // The first argument when it is an angle or a side; false when it is a colour stop.
    private bool Direction(List<CssSyntaxComponent> item, bool prefixed)
    {
        var offset = item[0].Span.Start;
        if (item.Count == 1 && item[0] is CssTokenComponent { Token: var token }
            && (CssFontFace.Angle(item[0]) ?? (token.Kind == CssSyntaxTokenKind.Number && CssBackgrounds.Number(token) == 0 ? 0 : null)) is { } degrees)
        {
            if (!double.IsFinite(degrees)) throw Fail("Invalid linear-gradient() angle.", offset);
            angle = prefixed ? 90 - degrees : degrees;
            return true;
        }
        if (item.Exists(v => CssBackgrounds.Ident(v) == "in"))
            throw Fail("A colour space (in ...) is not supported in linear-gradient().", offset);
        var words = item.ConvertAll(CssBackgrounds.Ident);
        if (words[0] == "to" && !prefixed) words.RemoveAt(0);
        else if (!prefixed || words[0] is not ("left" or "right" or "top" or "bottom")) return false;
        foreach (var word in words)
        {
            var x = word switch { "left" => -1, "right" => 1, _ => 0 };
            var y = word switch { "top" => -1, "bottom" => 1, _ => 0 };
            if (x == 0 && y == 0 || x != 0 && sideX != 0 || y != 0 && sideY != 0)
                throw Fail("linear-gradient() takes an angle, or to and one or two sides.", offset);
            sideX += x; sideY += y;
        }
        if (sideX == 0 && sideY == 0) throw Fail("linear-gradient() takes an angle, or to and one or two sides.", offset);
        if (!prefixed) return true;
        if (sideX != 0 && sideY != 0) throw Fail("A corner is not supported in -webkit-linear-gradient(); use linear-gradient().", offset);
        (sideX, sideY) = (-sideX, -sideY);
        return true;
    }

    internal LinearGradient Resolve(double rootFontSize, double elementFontSize, Rgb elementColor, bool repeat) =>
        new(angle, sideX, sideY, [.. stops.Select(stop => new GradientStop(
            stop.Color == "currentcolor" ? elementColor : InlineCss.Color(stop.Color, stop.Offset), Position(stop, rootFontSize, elementFontSize)))], repeat);

    private static CssLength? Position(Stop stop, double rootFontSize, double elementFontSize)
    {
        if (stop.Position is not { } term) return null;
        if (term is [.. var percent, '%'] && double.TryParse(percent, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value))
            return new(value, IsPercent: true);
        return new(CssEffects.SignedLength(term, stop.Offset, rootFontSize, elementFontSize));
    }

    private static FactsPdfException Fail(string message, int offset) => new("FPDF1202", message, offset);
}
