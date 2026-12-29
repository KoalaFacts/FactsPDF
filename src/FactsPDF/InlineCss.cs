using System.Globalization;

namespace FactsPDF;

internal static class InlineCss
{
    // Assigns into style, which must be the caller's private copy (see TextStyle), and returns it.
    public static TextStyle Apply(TextStyle style, string css, bool paragraph, bool inline, int offset)
    {
        foreach (var declaration in css.Split(';'))
        {
            if (string.IsNullOrWhiteSpace(declaration)) continue;
            var colon = declaration.IndexOf(':');
            if (colon <= 0) throw Invalid("Expected property: value.", offset);
            ApplyTrimmed(style, declaration[..colon].Trim().ToLowerInvariant(),
                declaration[(colon + 1)..].Trim().ToLowerInvariant(), paragraph, inline, offset);
        }
        return style;
    }

    // Applies one already-separated declaration as Apply(style, name + ":" + value, ...) would,
    // without building, splitting and re-slicing that string. The value keeps its outer spaces,
    // which in a parsed value can only be escaped ones (color:\20 red is not red). ToLowerInvariant
    // returns the same instance when nothing changes, so the usual lower-case value costs no allocation.
    public static TextStyle Apply(TextStyle style, string name, string value, bool paragraph, bool inline, int offset)
    {
        // A ';' in either part, or a ':' in the name, splits differently in the joined form.
        if (name.Contains(';') || value.Contains(';') || name.Contains(':'))
            return Apply(style, name + ":" + value, paragraph, inline, offset);
        if (name.Length == 0) throw Invalid("Expected property: value.", offset);
        ApplyTrimmed(style, name.Trim().ToLowerInvariant(), value.ToLowerInvariant(), paragraph, inline, offset);
        return style;
    }

    private static void ApplyTrimmed(TextStyle style, string name, string value, bool paragraph, bool inline, int offset)
    {
        if (value.Length == 0 || value.Contains('!')) throw Invalid("Empty values and !important are not supported.", offset);
        switch (name)
        {
            case "font-weight":
                // A computed weight from 1 to 1000 (CSS Fonts 4). Font matching picks the face
                // (FontMatcher); for the explicit default chains that is bold above 500. bolder and
                // lighter here are relative to the weight the style already holds, which the cascade
                // passes in as the inherited one (CssDeclarations applies them from the parent).
                if (value is "bolder" or "lighter")
                {
                    style.Weight = RelativeWeight(style.Weight, value == "bolder");
                    break;
                }
                var weight = value switch { "normal" => 400, "bold" => 700, _ => Number(value, offset) };
                if (weight is < 1 or > 1000)
                    throw Invalid("font-weight requires normal, bold, bolder, lighter or a number from 1 to 1000.", offset);
                style.Weight = (float)weight;
                break;
            case "font-style":
                style.Slant = value switch
                {
                    "normal" => FontSlant.Normal, "italic" => FontSlant.Italic, "oblique" => FontSlant.Oblique,
                    _ => throw Invalid("font-style requires normal, italic or oblique with an optional angle from 0deg to 90deg.", offset)
                };
                break;
            case "font-synthesis-weight" or "font-synthesis-style":
                var bit = name == "font-synthesis-weight" ? 1 : 2;
                style.FontSynthesis = value switch
                {
                    "auto" => (byte)(style.FontSynthesis & ~bit),
                    "none" => (byte)(style.FontSynthesis | bit),
                    _ => throw Invalid($"{name} requires auto or none.", offset)
                };
                break;
            case "font-kerning":
                // Chrome kerns print text under auto and normal alike; none turns the font's kern pairs off.
                style.Shaping = value switch
                {
                    "auto" or "normal" => (byte)(style.Shaping & ~TextShaping.NoKerning),
                    "none" => (byte)(style.Shaping | TextShaping.NoKerning),
                    _ => throw Invalid("font-kerning requires auto, normal or none.", offset)
                };
                break;
            case "text-rendering":
                // optimizeSpeed turns Chrome's default ligatures (liga, clig, calt) off and keeps kerning; the
                // other keywords change nothing in print.
                style.Shaping = value switch
                {
                    "auto" or "optimizelegibility" or "geometricprecision" => (byte)(style.Shaping & ~TextShaping.OptimizeSpeed),
                    "optimizespeed" => (byte)(style.Shaping | TextShaping.OptimizeSpeed),
                    _ => throw Invalid("text-rendering requires auto, optimizeSpeed, optimizeLegibility or geometricPrecision.", offset)
                };
                break;
            case "font-stretch":
                if (!value.EndsWith('%')) throw Invalid("font-stretch requires a keyword or a non-negative percentage.", offset);
                var stretch = Number(value[..^1], offset);
                if (stretch is < 0 or > 1000) throw Invalid("font-stretch requires a keyword or a non-negative percentage.", offset);
                style.Stretch = (float)stretch;
                break;
            case "font-size":
                var keywordSize = KeywordFontSize(value, style.FontSize);
                var size = keywordSize ?? Length(value, offset);
                style.FontSize = ComputedFontSize(size, offset);
                // An absolute length marks the size absolute (Blink's FontDescription::IsAbsoluteSize);
                // an absolute-size keyword clears it; smaller and larger keep the inherited kind.
                if (keywordSize is null) style.FontSizeAbsolute = true;
                else if (value is not ("smaller" or "larger")) style.FontSizeAbsolute = false;
                style.SizeKeyword = FontSizeKeywordOf(value);
                break;
            case "color":
                // The computed colour of currentColor is the inherited text
                // colour, not a previous losing declaration or a PDF alpha.
                // CSS winner selection leaves style.Color at the parent ink.
                style.Color = value == "currentcolor" ? style.Color : Color(value, offset);
                break;
            case "-webkit-text-fill-color":
                // Only glyphs use this fill; decorations and borders keep color. Null is currentColor,
                // resolved at paint time so a later color declaration still reaches the glyphs.
                style.TextFillColor = value == "currentcolor" ? null : Color(value, offset);
                break;
            case "text-decoration" or "text-decoration-line":
                style.Decoration = ParseDecorationLines(value, offset);
                break;
            case "text-decoration-color":
                // Nullable means CSS currentColor, resolved at paint time
                // so an inline colour can still affect the line naturally.
                style.DecorationColor = value == "currentcolor" ? null : Color(value, offset);
                break;
            case "text-decoration-style":
                style.DecorationPattern = value switch
                {
                    "solid" => TextDecorationPattern.Solid,
                    "dashed" => TextDecorationPattern.Dashed,
                    "dotted" => TextDecorationPattern.Dotted,
                    _ => throw Invalid("Only solid, dashed and dotted decoration strokes are supported.", offset)
                };
                break;
            case "line-height":
                // Unitless leading remains inherited as a multiplier. A
                // percentage, em or fixed length instead computes to points
                // on this element and inherits that absolute value.
                if (value == "normal")
                {
                    style.LineHeight = TextStyle.NormalLineHeight;
                    style.AbsoluteLineHeight = null;
                    break;
                }
                var relativeScale = RelativeLineHeightScale(value, offset);
                var physical = value.EndsWith("pt", StringComparison.Ordinal)
                    || value.EndsWith("px", StringComparison.Ordinal)
                    || value.EndsWith("mm", StringComparison.Ordinal)
                    || value.EndsWith("cm", StringComparison.Ordinal)
                    || value.EndsWith("in", StringComparison.Ordinal)
                    || value.EndsWith("pc", StringComparison.Ordinal)
                    || value.EndsWith('q');
                if (relativeScale.HasValue || physical)
                {
                    var computed = physical ? Length(value, offset) : style.FontSize * relativeScale!.Value;
                    // Any non-negative length, zero included, as in Chrome; a line box taller than the
                    // page fails at layout (FPDF1302).
                    if (!double.IsFinite(computed) || computed < 0)
                        throw Invalid("line-height must not be negative.", offset);
                    style.AbsoluteLineHeight = computed;
                    break;
                }
                var factor = Number(value, offset);
                if (factor < 0) throw Invalid("A unitless line-height must not be negative.", offset);
                style.LineHeight = factor;
                style.AbsoluteLineHeight = null;
                break;
            case "letter-spacing":
                // A deliberately bounded fixed advance; percentages resolve against this element's font size
                // and negative values tighten glyph spacing, as in Chrome.
                var tracking = SpacingLength(style, value, offset);
                if (!double.IsFinite(tracking) || tracking is < -1000 or > 1000)
                    throw Invalid("letter-spacing must be from -1000pt to 1000pt.", offset);
                style.LetterSpacing = tracking;
                break;
            case "word-spacing":
                // Only collapsed U+0020 space glyphs receive a fixed extra advance. Percentages resolve against
                // the element's font size; any negative length narrows the words it separates.
                var wordGap = SpacingLength(style, value, offset);
                if (!double.IsFinite(wordGap))
                    throw Invalid("word-spacing must be a finite length.", offset);
                style.WordSpacing = wordGap;
                break;
            case "text-transform":
                style.Transform = value switch
                {
                    "none" => TextTransform.None,
                    "uppercase" => TextTransform.Uppercase,
                    "lowercase" => TextTransform.Lowercase,
                    "capitalize" => TextTransform.Capitalize,
                    _ => throw Invalid("text-transform supports only none, uppercase, lowercase and capitalize for ASCII letters.", offset)
                };
                break;
            case "white-space-collapse":
                // CSS Text 4: collapse, preserve (spaces and newlines), preserve-breaks (newlines only) or
                // break-spaces (preserve, and the spaces never hang).
                (style.PreserveLineBreaks, style.PreserveSpaces, style.BreakSpaces) = value switch
                {
                    "collapse" => (false, false, false), "preserve" => (true, true, false),
                    "preserve-breaks" => (true, false, false), "break-spaces" => (true, true, true),
                    _ => throw Invalid("white-space-collapse supports collapse, preserve, preserve-breaks and break-spaces.", offset)
                };
                break;
            case "text-wrap-mode":
                style.NoWrap = value switch
                {
                    "wrap" => false, "nowrap" => true,
                    _ => throw Invalid("text-wrap-mode supports wrap and nowrap.", offset)
                };
                break;
            case "overflow-wrap":
                // CSS Text 3: anywhere breaks exactly like break-word and differs
                // only in min-content sizing (automatic table column widths).
                (style.BreakWords, style.BreakAnywhere) = value switch
                {
                    "normal" => (false, false), "break-word" => (true, false), "anywhere" => (true, true),
                    _ => throw Invalid("overflow-wrap supports only normal, break-word and anywhere.", offset)
                };
                break;
            case "word-break":
                // CSS Text 3: the legacy break-word value is word-break:normal
                // plus overflow-wrap:anywhere whatever overflow-wrap says, so it
                // gets its own flag instead of overwriting BreakWords.
                (style.BreakAll, style.KeepAll, style.BreakWordsByWordBreak) = value switch
                {
                    "normal" => (false, false, false), "break-all" => (true, false, false), "keep-all" => (false, true, false),
                    "break-word" => (false, false, true),
                    _ => throw Invalid("word-break supports only normal, break-all, keep-all and break-word.", offset)
                };
                break;
            case "line-break":
                style.LineBreak = value switch
                {
                    "auto" or "normal" => LineBreakStrictness.Normal, "strict" => LineBreakStrictness.Strict,
                    "loose" => LineBreakStrictness.Loose, "anywhere" => LineBreakStrictness.Anywhere,
                    _ => throw Invalid("line-break supports auto, normal, strict, loose and anywhere.", offset)
                };
                break;
            case "tab-size":
                // A non-negative number of space advances, or a non-negative length.
                if (double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var tabs)
                    && double.IsFinite(tabs) && tabs >= 0 && tabs <= 1000 && !value.StartsWith('+'))
                    style.TabSize = (float)tabs;
                else
                {
                    double tabLength;
                    if (CssBoxValues.TryLength(value, out var metricLength, out _, allowRem: true,
                            elementFontSize: style.FontSize, allowEm: true) && !metricLength.IsPercent)
                        tabLength = metricLength.Value;
                    else try { tabLength = Length(value, offset); }
                    catch (FactsPdfException) { throw Invalid("tab-size supports only a non-negative number or length.", offset); }
                    if (!double.IsFinite(tabLength) || tabLength < 0 || tabLength > 14_400) throw Invalid("tab-size supports only a non-negative number or length.", offset);
                    style.TabSize = -(float)tabLength; // a length is stored negated (a zero length is the number zero, which is the same)
                }
                break;
            case "hyphens":
                style.NoHyphens = value switch
                {
                    "manual" => false, "none" => true,
                    "auto" => throw Invalid("hyphens:auto needs a hyphenation dictionary, which is not available; use manual or none.", offset),
                    _ => throw Invalid("hyphens supports manual and none.", offset)
                };
                break;
            case "visibility":
                style.Visibility = value switch
                {
                    "visible" => TextVisibility.Visible, "hidden" => TextVisibility.Hidden, "collapse" => TextVisibility.Collapse,
                    _ => throw Invalid("visibility supports visible, hidden and collapse.", offset)
                };
                break;
            case "text-indent" when paragraph && !inline:
                // Resolve percentages against this paragraph's actual text
                // content width at layout time, after margins/padding.
                style.FirstLineIndent = CssBoxValues.Length(value, offset, allowNegative: true);
                break;
            case "text-align-last" when !inline:
                style.LastLineAlignment = value switch
                {
                    "auto" => null,
                    "left" or "start" => TextAlignment.Left,
                    "center" => TextAlignment.Center,
                    "right" or "end" => TextAlignment.Right,
                    "justify" => TextAlignment.Justify,
                    _ => throw Invalid("text-align-last supports auto, left, center, right, LTR start/end and justify.", offset)
                };
                break;
            case "border-collapse" when !inline:
                // The separated model (zero spacing) or the collapsing border model; see TableBorderCollapse.
                style.CollapseBorders = value switch
                {
                    "separate" => false,
                    "collapse" => true,
                    _ => throw Invalid("border-collapse supports only separate and collapse.", offset)
                };
                break;
            case "text-align" when !inline:
                style.Direction = (byte)(style.Direction & ~TextDirection.AlignMask | TextDirection.Align(value));
                style.Alignment = value switch
                {
                    "left" or "start" or "-webkit-left" => TextAlignment.Left, "center" or "-webkit-center" => TextAlignment.Center,
                    "right" or "end" or "-webkit-right" => TextAlignment.Right,
                    "justify" => TextAlignment.Justify,
                    _ => throw Invalid("Only left, center, right, LTR start/end and word-space justify alignment are supported.", offset)
                };
                break;
            case "text-justify" when !inline:
                style.TextJustify = value switch
                {
                    "auto" => TextJustifyKind.Auto, "none" => TextJustifyKind.None, "inter-word" => TextJustifyKind.InterWord,
                    "inter-character" or "distribute" => TextJustifyKind.InterCharacter,
                    _ => throw Invalid("text-justify supports auto, none, inter-word, inter-character and distribute.", offset)
                };
                break;
            case "orphans": style.Orphans = LineCount(value, offset); break;
            case "widows": style.Widows = LineCount(value, offset); break;
            case "margin-top" when paragraph: style.MarginBefore = Margin(value, offset); break;
            case "margin-bottom" when paragraph: style.MarginAfter = Margin(value, offset); break;
            // avoid forces nothing: the cascade records it on the box (BoxStyle.AvoidBreakBefore).
            case "break-before" when paragraph: style.BreakBefore = value != "avoid" && PageBreak(value, offset); break;
            case "break-after" when paragraph: style.BreakAfter = value != "avoid" && PageBreak(value, offset); style.KeepWithNext = value == "avoid"; break;
            default: throw new FactsPdfException("FPDF1201", $"CSS property '{name}' is not supported on this element.", offset);
        }
    }

    // Bounded, deterministic source-only keyword sizes for controlled report text.
    // Absolute keywords use the documented 12pt medium reference; relative
    // keywords use the *computed parent* size during stylesheet resolution.
    // Lines are an unordered CSS set. Keep deterministic flags, reject duplicates,
    // and never interpret 'none' combined with a visible line as an empty paint.
    internal static TextDecoration ParseDecorationLines(string value, int offset)
    {
        if (value == "none") return TextDecoration.None;
        var decoration = TextDecoration.None;
        var terms = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (terms.Length is < 1 or > 4)
            throw Invalid("Text decoration accepts one to four distinct line kinds.", offset);
        foreach (var term in terms)
        {
            if (term == "blink") continue; // deprecated and never animated in print
            var line = term switch
            {
                "underline" => TextDecoration.Underline,
                "line-through" => TextDecoration.LineThrough,
                "overline" => TextDecoration.Overline,
                "grammar-error" => TextDecoration.GrammarError,
                "spelling-error" => TextDecoration.SpellingError,
                _ => throw Invalid("Text decoration lines support underline, overline, line-through, blink, spelling-error or grammar-error.", offset)
            };
            if ((decoration & line) != TextDecoration.None)
                throw Invalid("Duplicate text decoration line.", offset);
            decoration |= line;
        }
        return decoration;
    }

    /// <summary>CSS Fonts 4 §2.2 relative weights: bolder and lighter of the inherited weight.</summary>
    internal static float RelativeWeight(float inherited, bool bolder) => bolder
        ? inherited < 350 ? 400 : inherited < 550 ? 700 : inherited < 900 ? 900 : inherited
        : inherited < 100 ? inherited : inherited < 550 ? 100 : inherited < 750 ? 400 : 700;

    internal static double? KeywordFontSize(string value, double parentFontSize) => value switch
    {
        // Chrome's table for a 16px medium (Blink's font size table), in points.
        "xx-small" => 6.75,
        "x-small" => 7.5,
        "small" => 9.75,
        "medium" => 12,
        "large" => 13.5,
        "x-large" => 18,
        "xx-large" => 24,
        "xxx-large" or "-webkit-xxx-large" => 36,
        "smaller" => parentFontSize * (5d / 6d),
        "larger" => parentFontSize * (6d / 5d),
        _ => null
    };

    /// <summary>The largest computed font size: Chrome clamps every computed size to 10000px
    /// (Blink's maximum allowed font size), which is 7500pt.</summary>
    internal const double MaxFontSize = 7500;

    /// <summary>
    /// A computed font size as Chrome computes it: any positive size, clamped to <see cref="MaxFontSize"/>.
    /// A negative size is invalid CSS. Zero (text laid out with no size and no painted glyphs) is not
    /// modelled and fails FPDF1202. Chrome applies no minimum font size when it prints: 0.1em of 10pt
    /// prints at 1pt.
    /// </summary>
    internal static double ComputedFontSize(double size, int offset)
    {
        if (double.IsNaN(size) || size < 0) throw Invalid("font-size must not be negative.", offset);
        if (size == 0)
            throw Invalid("font-size:0 is not supported (text laid out with no size and no painted glyphs is not modelled).", offset);
        return Math.Min(size, MaxFontSize);
    }

    /// <summary>The absolute-size keyword a font-size value names, or <see cref="FontSizeKeyword.None"/> (lengths, smaller, larger).</summary>
    internal static FontSizeKeyword FontSizeKeywordOf(string value) => value switch
    {
        "xx-small" => FontSizeKeyword.XxSmall,
        "x-small" => FontSizeKeyword.XSmall,
        "small" => FontSizeKeyword.Small,
        "medium" => FontSizeKeyword.Medium,
        "large" => FontSizeKeyword.Large,
        "x-large" => FontSizeKeyword.XLarge,
        "xx-large" => FontSizeKeyword.XxLarge,
        "xxx-large" or "-webkit-xxx-large" => FontSizeKeyword.XxxLarge,
        _ => FontSizeKeyword.None
    };

    /// <summary>
    /// Chrome's size in points for an absolute-size keyword, from Blink's strict-mode font size table:
    /// the 16px row for proportional text and the 13px row (its default fixed font size) for text whose
    /// family is exactly the generic monospace. xxx-large is 1.5 times xx-large in both rows.
    /// </summary>
    internal static double KeywordPoints(FontSizeKeyword keyword, bool monospace) => (keyword, monospace) switch
    {
        (FontSizeKeyword.XxSmall, _) => 6.75,
        (FontSizeKeyword.XSmall, _) => 7.5,
        (FontSizeKeyword.Small, false) => 9.75,
        (FontSizeKeyword.Small, true) => 9,
        (FontSizeKeyword.Medium, false) => 12,
        (FontSizeKeyword.Medium, true) => 9.75,
        (FontSizeKeyword.Large, false) => 13.5,
        (FontSizeKeyword.Large, true) => 10.5,
        (FontSizeKeyword.XLarge, false) => 18,
        (FontSizeKeyword.XLarge, true) => 13.5,
        (FontSizeKeyword.XxLarge, false) => 24,
        (FontSizeKeyword.XxLarge, true) => 18,
        (FontSizeKeyword.XxxLarge, false) => 36,
        (FontSizeKeyword.XxxLarge, true) => 27,
        _ => throw new ArgumentOutOfRangeException(nameof(keyword), keyword, "Not an absolute-size keyword.")
    };

    // Unmatched rules are validated without assuming a synthetic computed root.
    internal static double? RootRelativeScale(string value, int offset, double maxFactor, bool allowZero = false)
    {
        if (!value.EndsWith("rem", StringComparison.Ordinal)) return null;
        var factor = Number(value[..^3], offset);
        if (factor < 0 || factor == 0 && !allowZero || factor > maxFactor)
            throw Invalid("Root-relative rem requires a bounded positive finite multiplier.", offset);
        return factor;
    }

    // CSS relative font sizing is resolved only after the full cascade chooses
    // a declaration. Syntax validation here intentionally does not assume a
    // particular element or inherited font size.
    internal static double? RelativeFontSizeScale(string value, int offset)
    {
        var percent = value.EndsWith('%');
        var em = !percent && value.EndsWith("em", StringComparison.Ordinal);
        if (!percent && !em) return null;

        var numberText = percent ? value[..^1] : value[..^2];
        if (!double.TryParse(numberText,
                NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var number) ||
            !double.IsFinite(number) || number <= 0)
            throw Invalid("Relative font-size requires a positive finite percentage or em length.", offset);
        var scale = percent ? number / 100 : number;
        if (!double.IsFinite(scale))
            throw Invalid("Relative font-size requires a positive finite percentage or em length.", offset);
        return scale;
    }

    // Validate percentage/em syntax without assuming a 12pt parent. Unmatched
    // rules are checked here, but only the winning declaration has an actual
    // computed font size from which a bounded absolute height can be derived.
    internal static double? RelativeLineHeightScale(string value, int offset)
    {
        var percent = value.EndsWith('%');
        var em = !percent && value.EndsWith("em", StringComparison.Ordinal);
        if (!percent && !em) return null;
        var number = Number(percent ? value[..^1] : value[..^2], offset);
        var multiple = percent ? number / 100 : number;
        if (multiple < 0)
            throw Invalid("A percentage or em line-height must not be negative.", offset);
        return multiple;
    }

    private static double SpacingLength(TextStyle style, string value, int offset)
    {
        if (value == "normal") return 0;
        if (value.EndsWith('%')) return style.FontSize * Number(value[..^1], offset) / 100;
        return Length(value, offset);
    }

    private static double Length(string value, int offset)
    {
        if (value == "0") return 0;
        if (value.EndsWith("pt", StringComparison.Ordinal)) return Number(value[..^2], offset);
        if (value.EndsWith("px", StringComparison.Ordinal)) return Number(value[..^2], offset) * 0.75;
        if (value.EndsWith("mm", StringComparison.Ordinal)) return Number(value[..^2], offset) * (72d / 25.4d);
        if (value.EndsWith("cm", StringComparison.Ordinal)) return Number(value[..^2], offset) * (72d / 2.54d);
        if (value.EndsWith("in", StringComparison.Ordinal)) return Number(value[..^2], offset) * 72d;
        if (value.EndsWith("pc", StringComparison.Ordinal)) return Number(value[..^2], offset) * 12d;
        if (value.EndsWith('q')) return Number(value[..^1], offset) * ((72d / 25.4d) / 4d);
        throw Invalid("This length requires pt, px, mm, cm, in, pc, or q units.", offset);
    }

    private static double Margin(string value, int offset)
    {
        var result = Length(value, offset);
        if (result is < 0 or > 14_400) throw Invalid("Margins must be between 0 and 14400pt.", offset);
        return result;
    }

    private static double Number(string value, int offset)
    {
        if (!double.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out var result) || !double.IsFinite(result))
            throw Invalid("Expected a finite decimal number.", offset);
        return result;
    }

    // CSS orphans/widows: a positive <integer> (an optional '+', decimal digits). Chrome keeps the
    // computed value in a 16-bit short, so anything larger computes to 32767, as it does there.
    private static ushort LineCount(string value, int offset)
    {
        var number = value.AsSpan(value.StartsWith('+') ? 1 : 0);
        var count = 0;
        foreach (var digit in number)
        {
            if (digit is < '0' or > '9') throw Invalid("orphans and widows require a positive integer.", offset);
            count = Math.Min(short.MaxValue, count * 10 + (digit - '0'));
        }
        if (count == 0) throw Invalid("orphans and widows require a positive integer.", offset);
        return (ushort)count;
    }

    private static bool PageBreak(string value, int offset) => value switch
    {
        "page" => true, "auto" or "column" or "avoid-column" => false, _ => throw Invalid("Only auto/page breaks are supported.", offset)
    };

    internal static Rgb Color(string value, int offset)
    {
        // transparent is transparent black: it keeps its place in the cascade and paints nothing.
        if (value == "transparent") return new(0, 0, 0, 0);
        value = CssNamedColors.Hex(value) ?? value;
        // #rgb doubles each digit in place (0xabc -> 0xaabbcc) instead of building a #rrggbb string,
        // whose interpolation boxed six chars per declaration.
        if (value.Length is < 4 or > 9 || value.Length == 6 || value.Length == 8 || value[0] != '#'
            || !uint.TryParse(value.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var rgb))
            throw Invalid("Use #rgb, #rgba, #rrggbb, #rrggbbaa or a standard CSS named color.", offset);
        // #rgba and #rrggbbaa carry a byte of alpha. A fully opaque alpha (f or ff) is exactly
        // the #rgb / #rrggbb colour, so it keeps the opaque PDF bytes.
        var alpha = 255u;
        if (value.Length is 5 or 9)
        {
            alpha = value.Length == 5 ? (rgb & 15) * 0x11 : rgb & 255;
            rgb >>= value.Length == 5 ? 4 : 8;
        }
        if (value.Length is 4 or 5)
            rgb = ((rgb >> 8) & 15) * 0x110000 + ((rgb >> 4) & 15) * 0x1100 + (rgb & 15) * 0x11;
        return new(((rgb >> 16) & 255) / 255d, ((rgb >> 8) & 255) / 255d, (rgb & 255) / 255d, alpha / 255d);
    }

    private static FactsPdfException Invalid(string text, int offset) => new("FPDF1202", text, offset);
}
