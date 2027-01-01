using System.Collections.Frozen;
using FactsPDF.CssSyntax;

namespace FactsPDF;

/// <summary>
/// Declarations a CSS specification defines and Google Chrome does not read, so Chrome drops them like
/// any declaration it cannot parse: the properties of <see cref="CssKnownProperties"/> for which
/// CSS.supports(name, "inherit") is false in the reference Chrome (156), and three values of properties
/// it does read (a leader(), string() or element() function in content, float:footnote, float:bottom and other page floats, and
/// position:running()). Non-strict mode drops them with a warning; strict mode refuses them as
/// before, because a page that relies on them is not the page its author meant.
/// </summary>
internal static class CssChromeSupport
{
    internal const string Note = "Chrome does not read this declaration (--strict false drops it with a warning)";

    internal static bool Unread(string writtenName, IReadOnlyList<CssSyntaxComponent> values)
    {
        var name = writtenName.ToLowerInvariant();
        if (Properties.Contains(name)) return true;
        foreach (var value in values)
        {
            if (value is CssFunctionComponent function)
            {
                var called = function.Name.ToLowerInvariant();
                if (name == "content" && called is "leader" or "string" or "element") return true;
                if (name == "position" && called == "running") return true;
            }
            else if (name == "float" && value is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } ident }
                && ident.Value.ToLowerInvariant() is "footnote" or "top" or "bottom" or "block-start" or "block-end" or "snap-block" or "snap-inline")
                return true;
        }
        return false;
    }

    private static readonly FrozenSet<string> Properties = new[]
    {
        "block-ellipsis", "block-step", "block-step-align", "block-step-insert", "block-step-round",
        "block-step-size", "bookmark-label", "bookmark-level", "bookmark-state", "border-bottom-clip",
        "border-clip", "border-left-clip", "border-limit", "border-right-clip", "border-top-clip",
        "box-shadow-blur", "box-shadow-color", "box-shadow-offset", "box-shadow-position", "box-shadow-spread",
        "box-snap", "color-adjust", "continue", "copy-into", "cue", "cue-after", "cue-before", "fill-break",
        "fill-color", "fill-image", "fill-origin", "fill-position", "fill-repeat", "fill-size", "float-defer",
        "float-offset", "float-reference", "flow-from", "flow-into", "font-max-size", "font-min-size",
        "font-synthesis-position", "footnote-display", "footnote-policy", "hanging-punctuation",
        "hyphenate-limit-last", "hyphenate-limit-lines", "hyphenate-limit-zone", "image-resolution",
        "initial-letter-align", "initial-letter-wrap", "inline-sizing", "line-clamp", "line-fit-edge",
        "line-grid", "line-padding", "line-snap", "margin-break", "marker-side", "max-lines", "nav-down",
        "nav-left", "nav-right", "nav-up", "overflow-clip-margin-block", "overflow-clip-margin-inline",
        "pause", "pause-after", "pause-before", "presentation-level", "region-fragment", "rest", "rest-after",
        "rest-before", "running", "scroll-start", "scroll-start-target", "shape-inside", "shape-padding",
        "speak-as", "string-set", "stroke-align", "stroke-break", "stroke-color", "stroke-dash-corner",
        "stroke-dash-justify", "stroke-image", "stroke-origin", "stroke-position", "stroke-repeat",
        "stroke-size", "text-align-all", "text-decoration-inset", "text-decoration-skip",
        "text-decoration-skip-box", "text-decoration-skip-self", "text-decoration-trim", "text-edge",
        "text-emphasis-skip", "text-group-align", "text-spacing", "voice-balance", "voice-duration",
        "voice-family", "voice-pitch", "voice-range", "voice-rate", "voice-stress", "voice-volume",
        "white-space-trim", "word-space-transform", "wrap-after", "wrap-before", "wrap-flow", "wrap-inside",
        "wrap-through",
    }.ToFrozenSet(StringComparer.Ordinal);
}
