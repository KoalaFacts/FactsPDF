using System.Text;
using FactsPDF.CssSyntax;

namespace FactsPDF;

/// <summary>
/// The CSS of an SVG file: rules with element, class and id selectors and style attributes, as drawing programs
/// write them. The cascade's winners replace the presentation attributes of the same name; a selector, at-rule or
/// property that could change the picture otherwise fails FPDF1602.
/// </summary>
internal sealed class SvgFileStyles
{
    private const int MaxMatches = 2_000_000;

    // The characters that matching rules give to elements: each element parses its values again, so a long
    // value costs its length on every element it applies to.
    private const int MaxValueCharacters = 16_000_000;

    private readonly record struct Declaration(string Name, string Value, bool Important);
    // Key: the selector part that finds the rule; Classes and Id: what else must match.
    private sealed record Rule(string? Type, string? Id, string[] Classes, int Specificity, int Order, Declaration[] Declarations);

    private readonly Dictionary<string, List<Rule>> rules = new(StringComparer.Ordinal);
    private readonly CssSyntaxLimits limits;
    private readonly CancellationToken cancellation;
    private long matches, valueCharacters;

    private SvgFileStyles(CancellationToken cancellation)
    {
        this.cancellation = cancellation;
        limits = new(Cancellation: cancellation);
    }

    internal static SvgFileStyles Parse(string css, CancellationToken cancellation)
    {
        var styles = new SvgFileStyles(cancellation);
        if (css.Length == 0) return styles;
        var order = 0;
        foreach (var node in styles.Source(css, declarations: false).Rules)
        {
            if (node is CssAtRuleNode at)
            {
                // Fonts matter to text only, which is refused itself.
                if (at.Name.ToLowerInvariant() is "charset" or "font-face" or "namespace") continue;
                throw JpegErrors.Unsupported($"@{at.Name} in an SVG image is not supported.");
            }
            var rule = (CssQualifiedRuleNode)node;
            var declarations = Declarations(rule.Contents);
            foreach (var selector in Selectors(rule.Prelude))
            {
                var (type, id, classes) = Compound(selector);
                var key = id is not null ? "#" + id : classes.Length > 0 ? "." + classes[0] : type ?? "*";
                if (!styles.rules.TryGetValue(key, out var list)) styles.rules.Add(key, list = []);
                list.Add(new(type, id, classes, (id is null ? 0 : 10_000) + Math.Min(classes.Length, 99) * 100 + (type is null ? 0 : 1),
                    order++, declarations));
            }
        }
        return styles;
    }

    /// <summary>The element's attributes with its CSS applied; class and style are used up.</summary>
    internal List<KeyValuePair<string, string>> Apply(string element, List<KeyValuePair<string, string>> attributes)
    {
        string? id = null, style = null;
        HashSet<string>? classes = null;
        foreach (var (name, value) in attributes)
        {
            if (name == "id") id = value;
            else if (name == "class") classes = new(value.Split([' ', '\t', '\r', '\n', '\f'], StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal);
            else if (name == "style") style = value;
        }
        if (rules.Count == 0 && style is null) return attributes;
        var winners = new Dictionary<string, (string Value, (bool Important, int Specificity, int Order) Rank)>(StringComparer.Ordinal);
        void Offer(Declaration declaration, int specificity, int order)
        {
            var rank = (declaration.Important, specificity, order);
            if (!winners.TryGetValue(declaration.Name, out var known) || rank.CompareTo(known.Rank) >= 0)
                winners[declaration.Name] = (declaration.Value, rank);
        }
        void Match(string key)
        {
            if (!rules.TryGetValue(key, out var list)) return;
            foreach (var rule in list)
            {
                cancellation.ThrowIfCancellationRequested();
                if ((matches += 1L + rule.Classes.Length + rule.Declarations.Length) > MaxMatches)
                    throw JpegErrors.Limit("The CSS of an SVG image exceeds the matching limit.");
                if (rule.Type is not null && rule.Type != element || rule.Id is not null && rule.Id != id
                    || !Array.TrueForAll(rule.Classes, name => classes?.Contains(name) == true)) continue;
                foreach (var declaration in rule.Declarations)
                {
                    if ((valueCharacters += declaration.Value.Length) > MaxValueCharacters)
                        throw JpegErrors.Limit("The CSS of an SVG image exceeds the matching limit.");
                    Offer(declaration, rule.Specificity, rule.Order);
                }
            }
        }
        if (rules.Count > 0)
        {
            Match("*");
            Match(element);
            foreach (var name in classes ?? []) Match("." + name);
            if (id is not null) Match("#" + id);
        }
        if (style is not null)
            foreach (var declaration in Declarations(Source(style, declarations: true).Declarations)) Offer(declaration, int.MaxValue, 0);
        var result = attributes.FindAll(a => a.Key is not ("class" or "style") && !winners.ContainsKey(a.Key));
        foreach (var (name, (value, _)) in winners) result.Add(new(name, value));
        return result;
    }

    /// <summary>
    /// Whether an attribute or CSS property changes nothing in the shapes an SVG image may hold: text and font
    /// properties, hints for interpolation and pointer events, and the obsolete enable-background.
    /// </summary>
    internal static bool WithoutEffect(string name) => name is "enable-background" or "baseprofile" or "line-height" or "letter-spacing"
        or "word-spacing" or "word-wrap" or "white-space" or "writing-mode" or "direction" or "unicode-bidi" or "baseline-shift"
        or "alignment-baseline" or "dominant-baseline" or "kerning" or "color-rendering" or "image-rendering" or "text-rendering"
        or "color-interpolation-filters" or "pointer-events" or "cursor" or "overflow" or "isolation" or "solid-color" or "solid-opacity"
        or "stop-color" or "stop-opacity" or "flood-color" or "flood-opacity" or "lighting-color" or "text-anchor" or "text-align"
        or "text-indent" or "text-transform" or "text-decoration" or "user-select" or "-webkit-user-select"
        || name == "font" || name.StartsWith("font-", StringComparison.Ordinal) || name.StartsWith("text-decoration-", StringComparison.Ordinal)
        || name.StartsWith("-inkscape-", StringComparison.Ordinal);

    // The properties SvgReader reads as presentation attributes with the same value syntax.
    private static bool Drawn(string name) => name is "fill" or "fill-rule" or "fill-opacity" or "stroke" or "stroke-width"
        or "stroke-linecap" or "stroke-linejoin" or "stroke-miterlimit" or "stroke-opacity" or "stroke-dasharray" or "stroke-dashoffset"
        or "opacity" or "color" or "clip-path" or "clip-rule" or "visibility" or "shape-rendering" or "display";

    // Values that keep a property's initial state, as editors write them out.
    private static bool Initial(string name, string value) => name switch
    {
        "filter" or "mask" or "marker" or "marker-start" or "marker-mid" or "marker-end" or "transform" or "vector-effect" => value == "none",
        "mix-blend-mode" or "paint-order" => value == "normal",
        "color-interpolation" => value is "srgb" or "auto",
        _ => false,
    };

    private static Declaration[] Declarations(IReadOnlyList<CssSyntaxContent> contents)
    {
        var result = new List<Declaration>();
        foreach (var content in contents)
        {
            if (content is not CssDeclarationNode node) throw JpegErrors.Unsupported("Nested CSS rules in an SVG image are not supported.");
            var name = node.Name.ToLowerInvariant();
            var text = new StringBuilder();
            Write(text, node.Values);
            var value = text.ToString().Trim();
            if (name.StartsWith("--", StringComparison.Ordinal) || value.Contains("var(", StringComparison.OrdinalIgnoreCase))
                throw JpegErrors.Unsupported("CSS custom properties in an SVG image are not supported.");
            if (WithoutEffect(name) || Initial(name, value.ToLowerInvariant()) || !CssKnownProperties.Contains(name)) continue;
            if (!Drawn(name)) throw JpegErrors.Unsupported($"CSS property '{name}' in an SVG image is not supported.");
            result.Add(new(name, value, node.Important));
        }
        return [.. result];
    }

    private static void Write(StringBuilder output, IReadOnlyList<CssSyntaxComponent> values)
    {
        foreach (var value in values)
            switch (value)
            {
                case CssTokenComponent token: output.Append(token.Token.Raw); break;
                case CssFunctionComponent function:
                    output.Append(function.Name).Append('(');
                    Write(output, function.Values);
                    output.Append(')');
                    break;
                default: throw JpegErrors.Unsupported("A CSS value of an SVG image is not supported.");
            }
    }

    private static IEnumerable<List<CssSyntaxToken>> Selectors(IReadOnlyList<CssSyntaxComponent> prelude)
    {
        var selector = new List<CssSyntaxToken>();
        foreach (var component in prelude)
        {
            if (component is not CssTokenComponent { Token: var token }) throw UnsupportedSelector();
            if (token.Kind != CssSyntaxTokenKind.Comma) { selector.Add(token); continue; }
            yield return selector;
            selector = [];
        }
        yield return selector;
    }

    private static (string? Type, string? Id, string[] Classes) Compound(List<CssSyntaxToken> tokens)
    {
        var start = 0;
        var end = tokens.Count;
        while (start < end && tokens[start].Kind == CssSyntaxTokenKind.Whitespace) start++;
        while (end > start && tokens[end - 1].Kind == CssSyntaxTokenKind.Whitespace) end--;
        if (start == end) throw UnsupportedSelector();
        string? type = null, id = null;
        var classes = new List<string>();
        for (var i = start; i < end; i++)
        {
            var token = tokens[i];
            if (token.Kind == CssSyntaxTokenKind.Ident && i == start) type = token.Value;
            else if (token is { Kind: CssSyntaxTokenKind.Delim, Value: "*" } && i == start) { }
            else if (token is { Kind: CssSyntaxTokenKind.Hash, HashIsId: true } && id is null) id = token.Value;
            else if (token is { Kind: CssSyntaxTokenKind.Delim, Value: "." } && i + 1 < end && tokens[i + 1].Kind == CssSyntaxTokenKind.Ident)
                classes.Add(tokens[++i].Value);
            else throw UnsupportedSelector();
        }
        return (type, id, [.. classes]);
    }

    private static FactsPdfException UnsupportedSelector() =>
        JpegErrors.Unsupported("The CSS of an SVG image supports only element, class and id selectors without combinators.");

    private CssSyntaxResult Source(string css, bool declarations)
    {
        try
        {
            var source = CssSourceText.Create(css, 0, limits);
            var result = declarations ? CssSyntaxParser.ParseDeclarations(source, limits) : CssSyntaxParser.ParseStylesheet(source, limits);
            if (result.Diagnostics.Count > 0) throw JpegErrors.Unsupported($"The CSS of an SVG image has an error: {result.Diagnostics[0].Message}");
            return result;
        }
        catch (CssSyntaxLimitException error) { throw JpegErrors.Limit($"SVG image: {error.Message}"); }
    }
}
