using System.Globalization;
namespace FactsPDF;

internal enum CssProperty
{
    FontSize, FontWeight, FontStyle, Color, TextFillColor, TextShadow, LineHeight, TextAlign, MarginTop, MarginBottom, BreakBefore, BreakAfter, TextDecoration,
    WhiteSpaceCollapse, TextWrapMode, OverflowWrap, TextIndent, LetterSpacing, WordSpacing, TextTransform, Width, PaddingTop, PaddingRight, PaddingBottom, PaddingLeft, BackgroundColor,
    BorderTopWidth, BorderRightWidth, BorderBottomWidth, BorderLeftWidth,
    BorderTopStyle, BorderRightStyle, BorderBottomStyle, BorderLeftStyle,
    BorderTopColor, BorderRightColor, BorderBottomColor, BorderLeftColor,
    MarginRight, MarginLeft, BoxSizing, MinWidth, MaxWidth, Display, ListStyleType, VerticalAlign,
    TextDecorationColor, TextDecorationStyle, BorderRadius, MinHeight, Height, AspectRatio, ClipPath,
    BorderTopLeftRadius, BorderTopRightRadius, BorderBottomRightRadius, BorderBottomLeftRadius,
    WordBreak, MaxHeight, BreakInside, TextDecorationThickness, TextUnderlineOffset, ListStylePosition, TextJustify, Page,
    OutlineWidth, OutlineStyle, OutlineColor, OutlineOffset, TextAlignLast, BorderCollapse, Orphans, Widows,
    FlexDirection, FlexWrap, JustifyContent, AlignItems, AlignSelf, AlignContent, FlexGrow, FlexShrink, FlexBasis,
    ColumnGap, RowGap, Order, Content, GridTemplateColumns, JustifyItems, JustifySelf,
    GridTemplateRows, GridTemplateAreas, GridAutoRows, GridAutoColumns, GridAutoFlow,
    GridRowStart, GridRowEnd, GridColumnStart, GridColumnEnd,
    ColumnCount, ColumnWidth, ColumnRuleWidth, ColumnRuleStyle, ColumnRuleColor, ColumnSpan, ColumnFill,
    BackgroundClip, TableLayout, Float, Clear, Hyphens, ObjectFit, ObjectPosition, CounterReset, CounterIncrement, CounterSet,
    TabSize, LineBreak, Visibility, OverflowX, OverflowY, TextOverflow, OverflowClipMargin,
    Opacity, Transform, TransformOrigin, BoxShadow, Translate, Rotate, Scale,
    // The font matching inputs besides weight and style (inherited text properties, see FontRoles).
    FontStretch, FontVariantCaps, FontFamily, FontSynthesisWeight, FontSynthesisStyle,
    // The shaping switches (inherited text properties, see TextShaping).
    FontKerning, TextRendering, WebkitTextStrokeWidth, WebkitTextStrokeColor, TextEmphasisStyle, TextEmphasisColor,
    // The inherited table properties, packed into TextStyle.TableBits (see TableSpacing).
    BorderSpacing, CaptionSide, EmptyCells,
    // direction: a bit of TextStyle.Direction (see TextDirection).
    Direction,
    // quotes (inherited): the marks q elements and open-quote/close-quote content insert.
    Quotes,
    // The background image and what places it (CssBackgrounds).
    BackgroundImage, BackgroundSize, BackgroundPosition, BackgroundRepeat,
    // position, the four physical box offsets (inset and the logical insets expand into them) and z-index.
    Position, InsetTop, InsetRight, InsetBottom, InsetLeft, ZIndex,
    // resize shows only on paper as a textarea's grip: it cascades (CssStylesheets.LastResize) but computes to nothing.
    Resize,
    // appearance shows only on a form control (CssStylesheets.LastAppearance) and computes to nothing either.
    Appearance,
    // The animation longhands the cascade carries (CssAnimations): lists of layers, applied as a
    // keyframe state rather than to a style, so they stay the last cascade slots.
    AnimationName, AnimationDuration, AnimationDelay, AnimationIterationCount, AnimationDirection,
    AnimationFillMode, AnimationTimingFunction,
    // Never a cascade slot: a custom property declaration (--name, Payload CssCustomValue) and a
    // supported property whose value holds var() (Payload CssPendingValue), which the cascade
    // compiles for each element after substitution.
    Custom, Pending
}
/// <summary>
/// One compiled declaration: what it says (property, name, value, importance) plus its cascade
/// order and source offset. A repeated style attribute is not compiled again: its element reuses
/// the first compile's declarations, and the cascade views each one at the element's own order and
/// offset through a <see cref="Slot"/> it retargets for every element (see
/// <c>CssStylesheets.CompileStyleAttribute</c> and <c>CssStylesheets.Compute</c>), so replaying a
/// style allocates nothing per declaration.
/// </summary>
internal abstract class CssDeclaration
{
    private CssDeclaration(int order, int offset) { Order = order; Offset = offset; }
    internal abstract CssProperty Property { get; }
    internal abstract string Name { get; }
    internal abstract string Value { get; }
    internal abstract bool Important { get; }
    internal int Order { get; private set; }
    internal int Offset { get; private set; }
    internal static CssDeclaration Create(CssProperty property, string name, string value, bool important, int order, int offset) =>
        new Compiled(property, name, value, important, order, offset);
    internal static CssDeclaration Create(CssProperty property, string name, string value, bool important, int order, int offset, object payload) =>
        new Deferred(property, name, value, important, order, offset, payload);
    /// <summary>The <see cref="CssCustomValue"/> or <see cref="CssPendingValue"/> of a
    /// <see cref="CssProperty.Custom"/> or <see cref="CssProperty.Pending"/> declaration.</summary>
    internal object? Payload => (Source as Deferred)?.Carried;
    /// <summary>The compiled declaration this one says the same as; never a <see cref="Slot"/>.</summary>
    internal CssDeclaration Shared => Source;
    private protected abstract Compiled Source { get; }

    private protected class Compiled(CssProperty property, string name, string value, bool important, int order, int offset)
        : CssDeclaration(order, offset)
    {
        internal override CssProperty Property { get; } = property;
        internal override string Name { get; } = name;
        internal override string Value { get; } = value;
        internal override bool Important { get; } = important;
        private protected override Compiled Source => this;
    }

    /// <summary>Whether the declaration was lowered from an inline-start or inline-end side, taken as left or right.</summary>
    internal bool LeftToRightSide => Payload is LeftToRight;
    /// <summary>The <see cref="Payload"/> of such a declaration.</summary>
    internal sealed class LeftToRight { internal static readonly LeftToRight Mark = new(); }

    // A custom property or var() declaration; a separate type so ordinary declarations stay as small.
    private sealed class Deferred(CssProperty property, string name, string value, bool important, int order, int offset, object payload)
        : Compiled(property, name, value, important, order, offset)
    {
        internal object Carried { get; } = payload;
    }

    /// <summary>
    /// A reusable view of a compiled declaration at another cascade order and source offset. The
    /// cascade owns its slots and retargets them for each element, so a slot is only valid until
    /// the next element is computed; anything kept longer keeps <see cref="Shared"/> instead.
    /// </summary>
    internal sealed class Slot() : CssDeclaration(0, 0)
    {
        private Compiled source = null!;
        internal Slot Retarget(CssDeclaration declaration, int order, int offset)
        {
            source = declaration.Source; Order = order; Offset = offset;
            return this;
        }
        internal override CssProperty Property => source.Property;
        internal override string Name => source.Name;
        internal override string Value => source.Value;
        internal override bool Important => source.Important;
        private protected override Compiled Source => source;
    }
}

internal static class CssDeclarations
{
    // Assigns into style, which must be the caller's private copy (see TextStyle), and returns it.
    internal static TextStyle Apply(TextStyle style, TextStyle parent, TextStyle initial, CssDeclaration declaration, bool paragraph, double rootFontSize)
    {
        var property = declaration.Property;
        if (!paragraph && property is CssProperty.MarginTop or CssProperty.MarginBottom or CssProperty.MarginLeft or CssProperty.MarginRight or CssProperty.BreakBefore or CssProperty.BreakAfter or CssProperty.TextIndent)
            throw new FactsPdfException("FPDF1201", $"CSS property '{declaration.Name}' is only supported on paragraphs/headings.", declaration.Offset);
        if (declaration.Value is not ("inherit" or "initial" or "unset"))
        {
            // A font-family list resolves against the conversion's fonts, which only the cascade
            // (CssStylesheets.Compute) holds; page-margin boxes check theirs in CssPageRules.
            if (property == CssProperty.FontFamily) return style;
            // The inherited table properties: border-spacing (em from this element's final font-size,
            // rem from the root, kept as whole pixels), caption-side and empty-cells.
            if (property == CssProperty.BorderSpacing)
            {
                style.TableBits = (style.TableBits & ~TableSpacing.SpacingMask)
                    | TableSpacing.Parse(declaration.Value, declaration.Offset, rootFontSize, style.FontSize);
                return style;
            }
            if (property == CssProperty.Direction)
            {
                style.Direction = (byte)(style.Direction & ~TextDirection.RightToLeft
                    | (declaration.Value == "rtl" ? TextDirection.RightToLeft : 0));
                return style;
            }
            if (property == CssProperty.CaptionSide)
            {
                style.TableBits = declaration.Value == "bottom"
                    ? style.TableBits | TableSpacing.CaptionBottomBit : style.TableBits & ~TableSpacing.CaptionBottomBit;
                return style;
            }
            if (property == CssProperty.EmptyCells)
            {
                style.TableBits = declaration.Value == "hide"
                    ? style.TableBits | TableSpacing.HideEmptyCellsBit : style.TableBits & ~TableSpacing.HideEmptyCellsBit;
                return style;
            }
            // bolder and lighter (CSS Fonts 4 §2.2) are relative to the inherited weight.
            if (property == CssProperty.FontWeight && declaration.Value is "bolder" or "lighter")
            {
                style.Weight = InlineCss.RelativeWeight(parent.Weight, declaration.Value == "bolder");
                return style;
            }
            if (property == CssProperty.FontSize)
            {
                var keyword = InlineCss.KeywordFontSize(declaration.Value, parent.FontSize);
                if (keyword.HasValue)
                {
                    // smaller and larger scale the parent's size and keep its kind; the absolute
                    // keywords (medium ...) are keyword sizes.
                    style.FontSizeAbsolute = declaration.Value is "smaller" or "larger" && parent.FontSizeAbsolute;
                    style.FontSize = InlineCss.ComputedFontSize(keyword.Value, declaration.Offset);
                    style.SizeKeyword = InlineCss.FontSizeKeywordOf(declaration.Value);
                    return style;
                }
                var rem = InlineCss.RootRelativeScale(declaration.Value, declaration.Offset, double.MaxValue);
                if (rem.HasValue)
                {
                    style.FontSizeAbsolute = parent.FontSizeAbsolute;
                    style.FontSize = InlineCss.ComputedFontSize(rootFontSize * rem.Value, declaration.Offset);
                    style.SizeKeyword = FontSizeKeyword.None;
                    return style;
                }
                var relative = InlineCss.RelativeFontSizeScale(declaration.Value, declaration.Offset);
                if (relative.HasValue)
                {
                    // Relative to the actual computed parent, never the UA
                    // heading size multiplier or a previous losing declaration.
                    style.FontSizeAbsolute = parent.FontSizeAbsolute;
                    style.FontSize = InlineCss.ComputedFontSize(parent.FontSize * relative.Value, declaration.Offset);
                    style.SizeKeyword = FontSizeKeyword.None;
                    return style;
                }
            }
            if (property == CssProperty.LineHeight)
            {
                var rem = InlineCss.RootRelativeScale(declaration.Value, declaration.Offset, double.MaxValue);
                if (rem.HasValue)
                {
                    var computed = rootFontSize * rem.Value;
                    if (!double.IsFinite(computed))
                        throw new FactsPdfException("FPDF1202", "Computed root-relative line-height must be finite.", declaration.Offset);
                    style.AbsoluteLineHeight = computed;
                    return style;
                }
                // ex and ch of the element's own first font, lh of the parent's line height and rlh of the
                // root's (CssBoxValues.Metrics, set by the cascade), computed to points and inherited as such.
                if (CssBoxValues.UsesFontMetricUnit(declaration.Value))
                {
                    style.AbsoluteLineHeight = CssBoxValues.Length(declaration.Value, declaration.Offset,
                        rootFontSize, allowRem: true, elementFontSize: style.FontSize, allowEm: true).Value;
                    return style;
                }
            }
            if (property is CssProperty.LetterSpacing or CssProperty.WordSpacing or CssProperty.TextIndent
                && (declaration.Value.EndsWith("em", StringComparison.Ordinal) || CssBoxValues.UsesFontMetricUnit(declaration.Value)))
            {
                // Compute the winner after font-size; inherit fixed-point metrics. word-spacing may be
                // negative (CssBoxValues lengths are not), so its sign is applied to the magnitude.
                var negative = property == CssProperty.WordSpacing && declaration.Value.StartsWith('-');
                var value = CssBoxValues.Length(negative ? declaration.Value[1..] : declaration.Value, declaration.Offset,
                    rootFontSize, allowRem: true, elementFontSize: style.FontSize, allowEm: true).Value;
                if (negative) value = -value;
                if (property == CssProperty.LetterSpacing && value > 1000)
                    throw new FactsPdfException("FPDF1202",
                        "Computed letter spacing must be from 0pt to 1000pt.", declaration.Offset);
                switch (property)
                {
                    case CssProperty.LetterSpacing: style.LetterSpacing = value; break;
                    case CssProperty.WordSpacing: style.WordSpacing = value; break;
                    case CssProperty.TextIndent: style.FirstLineIndent = new CssLength(value); break;
                    default: throw new InvalidOperationException();
                }
                return style;
            }
            if ((property is CssProperty.MarginTop or CssProperty.MarginBottom)
                && (declaration.Value.EndsWith("em", StringComparison.Ordinal) || CssBoxValues.UsesFontMetricUnit(declaration.Value)))
            {
                // Compute only the winning margin: rem from the root,
                // em from this element's final font-size, both as points.
                var margin = CssBoxValues.Length(declaration.Value, declaration.Offset,
                    rootFontSize, allowRem: true, elementFontSize: style.FontSize, allowEm: true).Value;
                if (property == CssProperty.MarginTop) { style.MarginBefore = margin; style.PercentMarginBefore = null; }
                else { style.MarginAfter = margin; style.PercentMarginAfter = null; }
                return style;
            }
            if ((property is CssProperty.MarginTop or CssProperty.MarginBottom)
                && declaration.Value.EndsWith('%'))
            {
                // CSS vertical percentage margins resolve against containing content width.
                var length = CssBoxValues.Length(declaration.Value, declaration.Offset);
                if (property == CssProperty.MarginTop) { style.MarginBefore = 0; style.PercentMarginBefore = length; }
                else { style.MarginAfter = 0; style.PercentMarginAfter = length; }
                return style;
            }
            if (property == CssProperty.TextDecorationThickness)
            {
                // Compute the winning length after font-size, just as for other
                // relative text metrics; 1em uses this element, 1rem the root.
                if (declaration.Value == "auto")
                {
                    style.DecorationThickness = null;
                    return style;
                }
                var width = CssBoxValues.Length(declaration.Value, declaration.Offset,
                    rootFontSize, allowRem: true, elementFontSize: style.FontSize, allowEm: true);
                if (width.IsPercent || width.Value is < 0.2 or > 12)
                    throw new FactsPdfException("FPDF1202",
                        "Computed text-decoration-thickness must be 0.2pt to 12pt; percentages are unsupported.",
                        declaration.Offset);
                style.DecorationThickness = width.Value;
                return style;
            }
            if (property == CssProperty.TextUnderlineOffset)
            {
                // Positive CSS offset is the distance below the alphabetic baseline.
                // Compute after the final font-size winner, never from a UA/default
                // size or from an overridden declaration.
                if (declaration.Value == "auto")
                {
                    style.UnderlineOffset = null;
                    return style;
                }
                var offset = CssBoxValues.Length(declaration.Value, declaration.Offset,
                    rootFontSize, allowRem: true, elementFontSize: style.FontSize, allowEm: true);
                if (offset.IsPercent || offset.Value > 24)
                    throw new FactsPdfException("FPDF1202",
                        "Computed text-underline-offset must be from 0pt to 24pt; percentages are unsupported.",
                        declaration.Offset);
                style.UnderlineOffset = offset.Value;
                return style;
            }
            // color: currentcolor computes as inherit: the parent's colour, not the element's own
            // user-agent colour (an a element's link blue) that the style holds before the cascade.
            if (property == CssProperty.Color && declaration.Value == "currentcolor")
            {
                style.Color = parent.Color;
                return style;
            }
            if (property == CssProperty.WebkitTextStrokeWidth)
            {
                // Chrome's keywords follow the element's font size: 1/48, 3/48 and 5/48 of an em.
                if (declaration.Value is "thin" or "medium" or "thick")
                {
                    style.TextStrokeWidth = style.FontSize * (declaration.Value == "thin" ? 1 : declaration.Value == "medium" ? 3 : 5) / 48;
                    return style;
                }
                if (!CssBoxValues.TryLength(declaration.Value, out var strokeWidth, out _, rootFontSize,
                        allowRem: true, elementFontSize: style.FontSize, allowEm: true)
                    || strokeWidth.IsPercent || !double.IsFinite(strokeWidth.Value) || strokeWidth.Value < 0 || strokeWidth.Value > 14_400)
                    throw new FactsPdfException("FPDF1202", "-webkit-text-stroke-width needs a non-negative length.", declaration.Offset);
                style.TextStrokeWidth = strokeWidth.Value;
                return style;
            }
            if (property == CssProperty.WebkitTextStrokeColor)
            {
                style.TextStrokeColor = declaration.Value == "currentcolor" ? null : InlineCss.Color(declaration.Value, declaration.Offset);
                return style;
            }
            if (property == CssProperty.TextEmphasisStyle)
            {
                var mark = declaration.Value == "none" ? null : declaration.Value;
                var paint = style.Emphasis ?? new TextEmphasisPaint(null, null);
                paint = paint with { Mark = mark };
                style.Emphasis = paint.Mark is null && paint.Color is null ? null : paint;
                return style;
            }
            if (property == CssProperty.TextEmphasisColor)
            {
                var colour = declaration.Value == "currentcolor" ? (Rgb?)null : InlineCss.Color(declaration.Value, declaration.Offset);
                var paint = style.Emphasis ?? new TextEmphasisPaint(null, null);
                paint = paint with { Color = colour };
                style.Emphasis = paint.Mark is null && paint.Color is null ? null : paint;
                return style;
            }
            if (property == CssProperty.FontVariantCaps)
            {
                style.FontVariantCaps = declaration.Value switch
                {
                    "small-caps" => FontVariantCaps.SmallCaps,
                    "all-small-caps" => FontVariantCaps.AllSmallCaps,
                    "petite-caps" => FontVariantCaps.PetiteCaps,
                    "all-petite-caps" => FontVariantCaps.AllPetiteCaps,
                    "unicase" => FontVariantCaps.Unicase,
                    "titling-caps" => FontVariantCaps.TitlingCaps,
                    _ => FontVariantCaps.Normal
                };
                return style;
            }
            if (property == CssProperty.TabSize)
            {
                if (double.TryParse(declaration.Value, System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out var tabs)
                    && double.IsFinite(tabs) && tabs >= 0 && tabs <= 1000 && !declaration.Value.StartsWith('+'))
                {
                    style.TabSize = (float)tabs;
                    return style;
                }
                if (!CssBoxValues.TryLength(declaration.Value, out var tabLength, out _, rootFontSize,
                        allowRem: true, elementFontSize: style.FontSize, allowEm: true)
                    || tabLength.IsPercent || !double.IsFinite(tabLength.Value)
                    || tabLength.Value < 0 || tabLength.Value > 14_400)
                    throw new FactsPdfException("FPDF1202", "tab-size supports only a non-negative number or length.", declaration.Offset);
                style.TabSize = -(float)tabLength.Value; // a length is stored negated
                return style;
            }
            if (property == CssProperty.TextShadow)
            {
                style.TextShadows = CssEffects.ParseTextShadows(declaration.Value, declaration.Offset,
                    rootFontSize, style.FontSize, style.Color);
                return style;
            }
            // -webkit-match-parent is the parent's alignment with start and end resolved for the parent's direction.
            if (property == CssProperty.TextAlign && declaration.Value == "-webkit-match-parent")
            {
                style.Alignment = parent.Alignment;
                style.Direction = (byte)(style.Direction & ~TextDirection.AlignMask | TextDirection.PhysicalAlign | parent.Direction & TextDirection.BlockAlign);
                return style;
            }
            InlineCss.Apply(style, declaration.Name, declaration.Value, paragraph, inline: false, declaration.Offset);
            // A decoration propagates: a descendant's value adds to the ancestors' lines and never removes them.
            if (property == CssProperty.TextDecoration) style.Decoration |= parent.Decoration;
            return style;
        }
        var inherited = property is CssProperty.FontSize or CssProperty.FontWeight or CssProperty.FontStyle or CssProperty.FontStretch or CssProperty.FontFamily or CssProperty.FontSynthesisWeight or CssProperty.FontSynthesisStyle or CssProperty.FontVariantCaps or CssProperty.FontKerning or CssProperty.TextRendering or CssProperty.WebkitTextStrokeWidth or CssProperty.WebkitTextStrokeColor or CssProperty.TextEmphasisStyle or CssProperty.TextEmphasisColor or CssProperty.Color or CssProperty.LineHeight or CssProperty.TextAlign or CssProperty.WhiteSpaceCollapse or CssProperty.TextWrapMode or CssProperty.OverflowWrap or CssProperty.WordBreak or CssProperty.TabSize or CssProperty.LineBreak or CssProperty.Visibility or CssProperty.Hyphens or CssProperty.TextIndent or CssProperty.LetterSpacing or CssProperty.WordSpacing or CssProperty.Color or CssProperty.TextFillColor or CssProperty.TextShadow or CssProperty.TextTransform or CssProperty.TextUnderlineOffset or CssProperty.TextAlignLast or CssProperty.TextJustify or CssProperty.BorderCollapse
            or CssProperty.Orphans or CssProperty.Widows or CssProperty.BorderSpacing or CssProperty.CaptionSide or CssProperty.EmptyCells or CssProperty.Direction;
        var source = declaration.Value == "inherit" || declaration.Value == "unset" && inherited ? parent : initial;
        switch (property)
        {
            case CssProperty.FontSize: style.FontSize = source.FontSize; style.FontSizeAbsolute = source.FontSizeAbsolute; style.SizeKeyword = source.SizeKeyword; break;
            case CssProperty.FontWeight: style.Weight = source.Weight; break;
            case CssProperty.FontStyle: style.Slant = source.Slant; break;
            case CssProperty.FontStretch: style.Stretch = source.Stretch; break;
            case CssProperty.FontVariantCaps: style.FontVariantCaps = source.FontVariantCaps; break;
            case CssProperty.WebkitTextStrokeWidth: style.TextStrokeWidth = source.TextStrokeWidth; break;
            case CssProperty.WebkitTextStrokeColor: style.TextStrokeColor = source.TextStrokeColor; break;
            case CssProperty.TextEmphasisStyle:
            {
                var paint = style.Emphasis ?? new TextEmphasisPaint(null, null);
                paint = paint with { Mark = source.Emphasis?.Mark };
                style.Emphasis = paint.Mark is null && paint.Color is null ? null : paint;
                break;
            }
            case CssProperty.TextEmphasisColor:
            {
                var paint = style.Emphasis ?? new TextEmphasisPaint(null, null);
                paint = paint with { Color = source.Emphasis?.Color };
                style.Emphasis = paint.Mark is null && paint.Color is null ? null : paint;
                break;
            }
            case CssProperty.FontFamily: style.Families = source.Families; break;
            case CssProperty.FontSynthesisWeight: style.FontSynthesis = (byte)((style.FontSynthesis & ~1) | (source.FontSynthesis & 1)); break;
            case CssProperty.FontSynthesisStyle: style.FontSynthesis = (byte)((style.FontSynthesis & ~2) | (source.FontSynthesis & 2)); break;
            case CssProperty.FontKerning: style.Shaping = (byte)((style.Shaping & ~TextShaping.NoKerning) | (source.Shaping & TextShaping.NoKerning)); break;
            case CssProperty.TextRendering: style.Shaping = (byte)((style.Shaping & ~TextShaping.OptimizeSpeed) | (source.Shaping & TextShaping.OptimizeSpeed)); break;
            case CssProperty.Color: style.Color = source.Color; break;
            case CssProperty.TextFillColor: style.TextFillColor = source.TextFillColor; break;
            case CssProperty.TextShadow: style.TextShadows = source.TextShadows; break;
            case CssProperty.LineHeight: style.LineHeight = source.LineHeight; style.AbsoluteLineHeight = source.AbsoluteLineHeight; break;
            case CssProperty.TextAlign:
                style.Alignment = source.Alignment;
                style.Direction = (byte)(style.Direction & ~TextDirection.AlignMask | source.Direction & TextDirection.AlignMask);
                break;
            case CssProperty.Direction:
                style.Direction = (byte)(style.Direction & ~TextDirection.RightToLeft | source.Direction & TextDirection.RightToLeft);
                break;
            case CssProperty.TextAlignLast: style.LastLineAlignment = source.LastLineAlignment; break;
            case CssProperty.TextJustify: style.TextJustify = source.TextJustify; break;
            case CssProperty.BorderCollapse: style.CollapseBorders = source.CollapseBorders; break;
            case CssProperty.BorderSpacing: style.TableBits = (style.TableBits & ~TableSpacing.SpacingMask) | (source.TableBits & TableSpacing.SpacingMask); break;
            case CssProperty.CaptionSide: style.TableBits = (style.TableBits & ~TableSpacing.CaptionBottomBit) | (source.TableBits & TableSpacing.CaptionBottomBit); break;
            case CssProperty.EmptyCells: style.TableBits = (style.TableBits & ~TableSpacing.HideEmptyCellsBit) | (source.TableBits & TableSpacing.HideEmptyCellsBit); break;
            case CssProperty.Orphans: style.Orphans = source.Orphans; break;
            case CssProperty.Widows: style.Widows = source.Widows; break;
            case CssProperty.TextDecoration: style.Decoration = source.Decoration | parent.Decoration; break;
            case CssProperty.TextDecorationColor: style.DecorationColor = source.DecorationColor; break;
            case CssProperty.TextDecorationStyle: style.DecorationPattern = source.DecorationPattern; break;
            case CssProperty.TextDecorationThickness: style.DecorationThickness = source.DecorationThickness; break;
            case CssProperty.TextUnderlineOffset: style.UnderlineOffset = source.UnderlineOffset; break;
            case CssProperty.WhiteSpaceCollapse: style.PreserveLineBreaks = source.PreserveLineBreaks; style.PreserveSpaces = source.PreserveSpaces; style.BreakSpaces = source.BreakSpaces; break;
            case CssProperty.TextWrapMode: style.NoWrap = source.NoWrap; break;
            case CssProperty.OverflowWrap: style.BreakWords = source.BreakWords; style.BreakAnywhere = source.BreakAnywhere; break;
            case CssProperty.WordBreak: style.BreakAll = source.BreakAll; style.KeepAll = source.KeepAll; style.BreakWordsByWordBreak = source.BreakWordsByWordBreak; break;
            case CssProperty.TabSize: style.TabSize = source.TabSize; break;
            case CssProperty.LineBreak: style.LineBreak = source.LineBreak; break;
            case CssProperty.Visibility: style.Visibility = source.Visibility; break;
            case CssProperty.Hyphens: style.NoHyphens = source.NoHyphens; break;
            case CssProperty.TextIndent: style.FirstLineIndent = source.FirstLineIndent; break;
            case CssProperty.LetterSpacing: style.LetterSpacing = source.LetterSpacing; break;
            case CssProperty.WordSpacing: style.WordSpacing = source.WordSpacing; break;
            case CssProperty.TextTransform: style.Transform = source.Transform; break;
            case CssProperty.MarginTop: style.MarginBefore = source.MarginBefore; style.PercentMarginBefore = source.PercentMarginBefore; break;
            case CssProperty.MarginBottom: style.MarginAfter = source.MarginAfter; style.PercentMarginAfter = source.PercentMarginAfter; break;
            case CssProperty.BreakBefore: style.BreakBefore = source.BreakBefore; break;
            case CssProperty.BreakAfter: style.BreakAfter = source.BreakAfter; style.KeepWithNext = source.KeepWithNext; break;
            default: throw new InvalidOperationException("Unrecognized CSS property.");
        }
        return style;
    }
    internal static bool IsBoxProperty(CssProperty property) => property >= CssProperty.Width && property <= CssProperty.MaxWidth || property is CssProperty.BorderRadius or CssProperty.MinHeight or CssProperty.Height or CssProperty.MaxHeight
        or CssProperty.BorderTopLeftRadius or CssProperty.BorderTopRightRadius
        or CssProperty.BorderBottomRightRadius or CssProperty.BorderBottomLeftRadius
        or CssProperty.OverflowX or CssProperty.OverflowY or CssProperty.TextOverflow or CssProperty.OverflowClipMargin
        or CssProperty.OutlineWidth or CssProperty.OutlineStyle or CssProperty.OutlineColor or CssProperty.OutlineOffset
        or CssProperty.AspectRatio or CssProperty.ClipPath or CssProperty.Page or CssProperty.BackgroundClip or CssProperty.TableLayout or CssProperty.ObjectFit or CssProperty.ObjectPosition
        or CssProperty.Float or CssProperty.Clear
        or CssProperty.CounterReset or CssProperty.CounterIncrement or CssProperty.CounterSet or CssProperty.Quotes
        or CssProperty.Opacity or CssProperty.Transform or CssProperty.TransformOrigin or CssProperty.BoxShadow or CssProperty.Translate or CssProperty.Rotate or CssProperty.Scale
        || property is >= CssProperty.BackgroundImage and <= CssProperty.BackgroundRepeat
        || IsPositionProperty(property)
        || CssFlexValues.IsFlexOrGridProperty(property);

    /// <summary>The box lengths whose bare numbers the syntax pass keeps for quirks mode to read as pixels.</summary>
    private static bool AcceptsQuirkyLength(CssProperty property) => property is CssProperty.Width or CssProperty.MinWidth or CssProperty.MaxWidth
        or CssProperty.Height or CssProperty.MinHeight or CssProperty.MaxHeight
        or CssProperty.MarginLeft or CssProperty.MarginRight
        or CssProperty.PaddingTop or CssProperty.PaddingRight or CssProperty.PaddingBottom or CssProperty.PaddingLeft;

    /// <summary>position, top, right, bottom, left (the offsets every inset form expands into) and z-index.</summary>
    internal static bool IsPositionProperty(CssProperty property) => property is >= CssProperty.Position and <= CssProperty.ZIndex;

    /// <summary>
    /// A box offset as computed: auto (null), or a signed length or percentage. The percentage of a calc()
    /// sum (P%+Npt) keeps its fixed part's sign; a negative percentage is written with a leading minus.
    /// </summary>
    internal static CssLength? Offset(string value, int offset, double rootFontSize, double elementFontSize)
    {
        if (value == "auto") return null;
        var negative = value.StartsWith('-');
        var mixed = value.IndexOf('%') is var percentAt and > 0 && percentAt < value.Length - 1;
        var magnitude = !mixed && (negative || value.StartsWith('+')) ? value[1..] : value;
        if (magnitude.Length == 0 || magnitude[0] is '-' or '+' && !mixed
            || !CssBoxValues.TryLength(magnitude, out var length, out _, rootFontSize, allowRem: true, elementFontSize, allowEm: true))
            throw new FactsPdfException("FPDF1202", "Box offsets (top, right, bottom, left, inset) take auto, a length or a percentage.", offset);
        return negative && !mixed ? length with { Value = -length.Value } : length;
    }

    /// <summary>z-index as computed: auto (null) or a CSS integer.</summary>
    internal static int? ZIndex(string value, int offset) =>
        value == "auto" ? null
        : int.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var z)
            ? z : throw new FactsPdfException("FPDF1202", "z-index takes auto or an integer.", offset);

    // Vertical panel margins have a distinct box-level meaning: they sit
    // outside decorations. Paragraphs/headings retain TextStyle margins.
    // Assigns into current, which must be the caller's private copy (see BoxStyle), and returns it.
    internal static BoxStyle ApplyPanelVerticalMargin(BoxStyle current, BoxStyle parent,
        CssDeclaration declaration, double rootFontSize, double elementFontSize, bool allowNegative = false)
    {
        var wide = declaration.Value is "inherit" or "initial" or "unset";
        // Vertical auto margins compute to zero in normal block flow.
        var auto = declaration.Value == "auto";
        var inherited = declaration.Value == "inherit" ? parent : BoxStyle.Initial;
        var length = wide || auto ? default : CssBoxValues.Length(declaration.Value, declaration.Offset,
            rootFontSize, allowRem: true, elementFontSize: elementFontSize, allowEm: true, allowNegative: allowNegative);
        // Preserve percentage units until the box layout knows the actual
        // containing content width; rem/em have already resolved to points.
        switch (declaration.Property)
        {
            case CssProperty.MarginTop: current.MarginTop = wide ? inherited.MarginTop : length; break;
            case CssProperty.MarginBottom: current.MarginBottom = wide ? inherited.MarginBottom : length; break;
            default: throw new InvalidOperationException("Expected vertical panel margin.");
        }
        return current;
    }

    // Assigns into current, which must be the caller's private copy (see BoxStyle), and returns it.
    internal static BoxStyle ApplyBox(BoxStyle current, BoxStyle parent, CssDeclaration declaration,
        double rootFontSize, double elementFontSize, Rgb elementColor, bool quirksMode = false)
    {
        var property = declaration.Property;
        if (!IsBoxProperty(property)) throw new InvalidOperationException("Expected a box property.");
        var value = declaration.Value;
        // CSS quirks mode accepts a bare nonzero number for a box length as CSS pixels
        // (real Workiva exhibits use e.g. width:1365 on a legacy panel). Numbers such as opacity,
        // z-index or flex-grow stay numbers.
        if (quirksMode && AcceptsQuirkyLength(property) && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var bare)
            && double.IsFinite(bare) && bare != 0) value += "px";
        var wide = value is "inherit" or "initial" or "unset";
        var from = value == "inherit" ? parent : BoxStyle.Initial;

        if (property == CssProperty.ClipPath)
        {
            if (value is "inherit" or "initial" or "unset")
            {
                var clipSource = value == "inherit" ? parent : BoxStyle.Initial;
                current.ClipPath = clipSource.ClipPath;
                return current;
            }
            if (value == "none")
            {
                current.ClipPath = null;
                return current;
            }
            if (declaration.Payload is not ClipPathSource clipSpec)
                throw new FactsPdfException("FPDF1202", "clip-path needs a basic shape or geometry box.", declaration.Offset);
            current.ClipPath = CssClipPath.Resolve(clipSpec, declaration.Offset, rootFontSize, elementFontSize);
            return current;
        }
        if (property == CssProperty.Page)
        {
            if (wide)
            {
                current.PageName = value == "inherit" ? parent.PageName : null;
                return current;
            }
            if (value == "auto")
            {
                current.PageName = null;
                return current;
            }
            if (value.Length == 0 || !(char.IsAsciiLetter(value[0]) || value[0] is '_' or '-'))
                throw new FactsPdfException("FPDF1202", "page supports auto or a custom identifier.", declaration.Offset);
            current.PageName = value;
            return current;
        }
        if (property == CssProperty.AspectRatio)
        {
            if (wide)
            {
                var source = value == "inherit" ? parent : BoxStyle.Initial;
                current.AspectRatioWidth = source.AspectRatioWidth;
                current.AspectRatioHeight = source.AspectRatioHeight;
                return current;
            }
            if (value == "auto")
            {
                current.AspectRatioWidth = 0;
                current.AspectRatioHeight = 0;
                return current;
            }
            var ratio = value;
            if (ratio.StartsWith("auto ", StringComparison.Ordinal)) ratio = ratio[5..].TrimStart();
            var slash = ratio.IndexOf('/');
            if (slash <= 0 || slash == ratio.Length - 1
                || !double.TryParse(ratio[..slash].Trim(), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var rw)
                || !double.TryParse(ratio[(slash + 1)..].Trim(), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var rh)
                || !double.IsFinite(rw) || !double.IsFinite(rh) || rw <= 0 || rh <= 0)
                throw new FactsPdfException("FPDF1202", "aspect-ratio supports auto, a positive ratio w / h, or auto w / h.", declaration.Offset);
            current.AspectRatioWidth = rw;
            current.AspectRatioHeight = rh;
            return current;
        }
        if (CssFlexValues.IsFlexOrGridProperty(property))
        {
            CssFlexValues.Apply(current, parent, declaration, rootFontSize, elementFontSize);
            return current;
        }
        if (property == CssProperty.Position)
        {
            // sticky fails when parsed. The reader takes absolute and fixed boxes out of the flow (AbsoluteBox).
            current.AbsolutePosition = value switch
            {
                "absolute" or "fixed" => true, "relative" or "static" => false,
                _ when wide => from.AbsolutePosition,
                _ => throw new FactsPdfException("FPDF1202", "position supports static, relative, absolute and fixed.", declaration.Offset)
            };
            current.FixedPosition = value == "fixed" || wide && from.FixedPosition;
            current.RelativePosition = value == "relative" || wide && from.RelativePosition;
            return current;
        }
        if (property is CssProperty.InsetTop or CssProperty.InsetRight or CssProperty.InsetBottom or CssProperty.InsetLeft)
        {
            var inset = wide ? property switch
            {
                CssProperty.InsetTop => from.InsetTop, CssProperty.InsetRight => from.InsetRight,
                CssProperty.InsetBottom => from.InsetBottom, _ => from.InsetLeft
            } : Offset(value, declaration.Offset, rootFontSize, elementFontSize);
            switch (property)
            {
                case CssProperty.InsetTop: current.InsetTop = inset; break;
                case CssProperty.InsetRight: current.InsetRight = inset; break;
                case CssProperty.InsetBottom: current.InsetBottom = inset; break;
                default: current.InsetLeft = inset; break;
            }
            return current;
        }
        if (property == CssProperty.ZIndex)
        {
            current.ZIndex = wide ? from.ZIndex : ZIndex(value, declaration.Offset);
            return current;
        }
        if (property is CssProperty.OverflowX or CssProperty.OverflowY)
        {
            var kind = value switch
            {
                "visible" => OverflowKind.Visible, "hidden" => OverflowKind.Hidden, "clip" => OverflowKind.Clip,
                "scroll" => OverflowKind.Scroll, "auto" => OverflowKind.Auto,
                _ when wide => property == CssProperty.OverflowX ? from.OverflowX : from.OverflowY,
                _ => throw new FactsPdfException("FPDF1202", "overflow supports visible, hidden, clip, scroll and auto.", declaration.Offset)
            };
            if (property == CssProperty.OverflowX) current.OverflowX = kind; else current.OverflowY = kind;
            return current;
        }
        if (property == CssProperty.TextOverflow)
        {
            current.TextOverflowEllipsis = value switch
            {
                "clip" => false, "ellipsis" => true,
                _ when wide => from.TextOverflowEllipsis,
                _ => throw new FactsPdfException("FPDF1202", "text-overflow supports clip and ellipsis.", declaration.Offset)
            };
            return current;
        }
        if (property is CssProperty.BorderTopLeftRadius or CssProperty.BorderTopRightRadius
            or CssProperty.BorderBottomRightRadius or CssProperty.BorderBottomLeftRadius)
        {
            current.Corners = BoxCorners.With(current.Corners, property, wide ? BoxCorners.Get(from.Corners, property)
                : CssPaintValues.BorderCorner(value, declaration.Offset, rootFontSize, elementFontSize));
            return current;
        }
        // Percentage heights refer to the containing block's height; BlockLayout resolves them, and
        // they act as auto (height), 0 (min-height) or none (max-height) when that height is not definite.
        if (property == CssProperty.MinHeight)
        {
            CssLength? length = wide || value == "auto" ? null : CssBoxValues.Length(value, declaration.Offset,
                rootFontSize, allowRem: true, elementFontSize: elementFontSize, allowEm: true);
            current.MinHeight = wide ? from.MinHeight : length;
            return current;
        }
        if (property == CssProperty.Height)
        {
            CssLength? length = wide || value == "auto" ? null
                : CssBoxValues.Length(value, declaration.Offset, rootFontSize, allowRem: true,
                    elementFontSize: elementFontSize, allowEm: true);
            current.Height = wide ? from.Height : length;
            return current;
        }
        if (property == CssProperty.MaxHeight)
        {
            CssLength? length = wide || value == "none" ? null
                : CssBoxValues.Length(value, declaration.Offset, rootFontSize,
                    allowRem: true, elementFontSize: elementFontSize, allowEm: true);
            current.MaxHeight = wide ? from.MaxHeight : length;
            return current;
        }
        if (property == CssProperty.OverflowClipMargin)
        {
            current.OverflowClipMargin = wide ? from.OverflowClipMargin
                : CssBoxValues.ClipMargin(value, declaration.Offset, rootFontSize, elementFontSize);
            return current;
        }
        if (property == CssProperty.BoxSizing)
        {
            current.BorderBoxSizing = wide ? from.BorderBoxSizing : value == "border-box";
            return current;
        }
        // width, min-width and max-width take a length (or auto/none) or a sizing keyword, which
        // BlockLayout resolves from the box's content (min-content, max-content, fit-content) or its
        // containing block (stretch). A keyword leaves the length null.
        if (property is CssProperty.Width or CssProperty.MinWidth or CssProperty.MaxWidth)
        {
            var keywords = wide ? from.SizeKeywords : current.SizeKeywords;
            var keyword = wide ? SizeKeyword.None : CssBoxValues.SizeKeyword(value);
            CssLength? length = wide || keyword != SizeKeyword.None || value is "auto" or "none" ? null
                : CssBoxValues.Length(value, declaration.Offset, rootFontSize, allowRem: true,
                    elementFontSize: elementFontSize, allowEm: true);
            switch (property)
            {
                case CssProperty.Width:
                    if (value == "none" && !wide)
                        throw new FactsPdfException("FPDF1202", "width does not take none.", declaration.Offset);
                    current.Width = wide ? from.Width : length;
                    keywords = keywords with { Width = wide ? from.SizeKeywords.Width : keyword };
                    break;
                case CssProperty.MinWidth:
                    if (value == "none" && !wide)
                        throw new FactsPdfException("FPDF1202", "min-width does not take none.", declaration.Offset);
                    current.MinWidth = wide ? from.MinWidth : length;
                    keywords = keywords with { MinWidth = wide ? from.SizeKeywords.MinWidth : keyword };
                    break;
                default:
                    if (value == "auto" && !wide)
                        throw new FactsPdfException("FPDF1202", "max-width does not take auto.", declaration.Offset);
                    current.MaxWidth = wide ? from.MaxWidth : length;
                    keywords = keywords with { MaxWidth = wide ? from.SizeKeywords.MaxWidth : keyword };
                    break;
            }
            // Only a box that has or had a keyword writes the rarely set slot.
            var merged = new SizeKeywords(
                property == CssProperty.Width ? keywords.Width : current.SizeKeywords.Width,
                property == CssProperty.MinWidth ? keywords.MinWidth : current.SizeKeywords.MinWidth,
                property == CssProperty.MaxWidth ? keywords.MaxWidth : current.SizeKeywords.MaxWidth);
            if (merged != current.SizeKeywords) current.SizeKeywords = merged;
            return current;
        }
        if (property >= CssProperty.PaddingTop && property <= CssProperty.PaddingLeft)
        {
            var length = wide ? default : CssBoxValues.Length(value, declaration.Offset, rootFontSize, allowRem: true,
                elementFontSize: elementFontSize, allowEm: true);
            switch (property)
            {
                case CssProperty.PaddingTop: current.PaddingTop = wide ? from.PaddingTop : length; break;
                case CssProperty.PaddingRight: current.PaddingRight = wide ? from.PaddingRight : length; break;
                case CssProperty.PaddingBottom: current.PaddingBottom = wide ? from.PaddingBottom : length; break;
                case CssProperty.PaddingLeft: current.PaddingLeft = wide ? from.PaddingLeft : length; break;
                default: throw new InvalidOperationException();
            }
            return current;
        }
        if (property is CssProperty.MarginLeft or CssProperty.MarginRight)
        {
            var auto = !wide && value == "auto";
            var length = wide || auto ? default : CssBoxValues.Length(value, declaration.Offset,
                rootFontSize, allowRem: true, elementFontSize: elementFontSize, allowEm: true, allowNegative: true);
            if (property == CssProperty.MarginLeft)
            {
                current.MarginLeft = wide ? from.MarginLeft : length;
                current.MarginLeftAuto = wide ? from.MarginLeftAuto : auto;
            }
            else
            {
                current.MarginRight = wide ? from.MarginRight : length;
                current.MarginRightAuto = wide ? from.MarginRightAuto : auto;
            }
            return current;
        }
        if (property is CssProperty.CounterReset or CssProperty.CounterIncrement or CssProperty.CounterSet)
        {
            var source = value == "inherit" ? parent.Counters : wide ? CounterOps.None : null;
            var list = source is null ? CounterOps.Parse(value) : null;
            current.Counters = property switch
            {
                CssProperty.CounterReset => current.Counters with { Reset = source is null ? list : source.Reset },
                CssProperty.CounterIncrement => current.Counters with { Increment = source is null ? list : source.Increment },
                _ => current.Counters with { Set = source is null ? list : source.Set }
            };
            return current;
        }
        if (property == CssProperty.Quotes)
        {
            // An inherited property: auto (the English marks) is null, none the empty string, pairs of strings
            // their text joined by NUL after the leading quote the compiled value keeps.
            current.Quotes = value switch
            {
                "inherit" or "unset" or "match-parent" => parent.Quotes,
                "initial" or "auto" => null,
                "none" => "",
                _ => value[1..]
            };
            return current;
        }
        // float and clear, neither inherited. The logical sides are the physical ones: text runs left to right.
        if (property == CssProperty.Float)
        {
            current.Float = value switch
            {
                "left" or "inline-start" => BoxFloat.Left, "right" or "inline-end" => BoxFloat.Right,
                "inherit" => parent.Float, _ => BoxFloat.None
            };
            return current;
        }
        if (property == CssProperty.Clear)
        {
            current.Clear = value switch
            {
                "left" or "inline-start" => BoxClear.Left, "right" or "inline-end" => BoxClear.Right, "both" => BoxClear.Both,
                "inherit" => parent.Clear, _ => BoxClear.None
            };
            return current;
        }
        if (property == CssProperty.TableLayout)
        {
            current.FixedTableLayout = value == "inherit" ? parent.FixedTableLayout : !wide && value == "fixed";
            return current;
        }
        if (property == CssProperty.ObjectFit)
        {
            current.ObjectPlacement = current.ObjectPlacement with
            {
                Fit = value == "inherit" ? parent.ObjectPlacement.Fit : wide ? ObjectFit.Fill : CssObjectValues.Fit(value, declaration.Offset)
            };
            return current;
        }
        if (property == CssProperty.ObjectPosition)
        {
            if (value == "inherit")
                current.ObjectPlacement = current.ObjectPlacement with { X = parent.ObjectPlacement.X, Y = parent.ObjectPlacement.Y };
            else if (wide)
                current.ObjectPlacement = current.ObjectPlacement with { X = ObjectAxis.Centre, Y = ObjectAxis.Centre };
            else
            {
                var (x, y) = CssObjectValues.Position(value, declaration.Offset, rootFontSize, elementFontSize);
                current.ObjectPlacement = current.ObjectPlacement with { X = x, Y = y };
            }
            return current;
        }
        // opacity, transform, transform-origin, individual transforms and box-shadow: paint effects, none inherited.
        if (property is CssProperty.Opacity or CssProperty.Transform or CssProperty.TransformOrigin or CssProperty.BoxShadow
            or CssProperty.Translate or CssProperty.Rotate or CssProperty.Scale)
        {
            var effects = current.Effects;
            var source = from.Effects;
            effects = property switch
            {
                CssProperty.Opacity => effects with { Opacity = wide ? source.Opacity : CssEffects.Opacity(value) },
                CssProperty.Transform => effects with
                {
                    Transform = wide ? source.Transform : CssEffects.Transform(value, declaration.Offset, rootFontSize, elementFontSize)
                },
                CssProperty.Translate => effects with
                {
                    Translate = wide ? source.Translate : CssEffects.IndividualTransform(value, declaration.Offset, rootFontSize, elementFontSize)
                },
                CssProperty.Rotate => effects with
                {
                    Rotate = wide ? source.Rotate : CssEffects.IndividualTransform(value, declaration.Offset, rootFontSize, elementFontSize)
                },
                CssProperty.Scale => effects with
                {
                    Scale = wide ? source.Scale : CssEffects.IndividualTransform(value, declaration.Offset, rootFontSize, elementFontSize)
                },
                CssProperty.TransformOrigin => effects with
                {
                    Origin = wide ? source.Origin : CssEffects.Origin(value, declaration.Offset, rootFontSize, elementFontSize)
                },
                _ => WithShadows(effects, wide ? source.ShadowLayers
                    : CssEffects.ShadowLayers(value, declaration.Offset, rootFontSize, elementFontSize, elementColor), elementColor),
            };
            // An inherited currentcolor layer takes this element's colour, not its parent's.
            static PaintEffects WithShadows(PaintEffects effects, BoxShadow[]? layers, Rgb elementColor) =>
                effects with { ShadowLayers = layers, Shadows = CssEffects.VisibleShadows(layers, elementColor) };
            if (effects != current.Effects) current.Effects = effects;
            return current;
        }
        if (property == CssProperty.BackgroundClip)
        {
            current.BackgroundClip = value switch
            {
                "inherit" => parent.BackgroundClip,
                "padding-box" => BackgroundClip.PaddingBox,
                "content-box" => BackgroundClip.ContentBox,
                _ => BackgroundClip.BorderBox
            };
            return current;
        }
        if (property == CssProperty.BackgroundColor)
        {
            // CSS Color: an inherited currentColor background is a retained
            // token, not the parent's already-painted RGB. The child resolves
            // it against its own computed text ink. A literal inherited RGB
            // remains literal, and initial/unset/transparent clear the marker.
            var usesCurrent = wide ? from.BackgroundUsesCurrentColor : value == "currentcolor";
            {
                current.BackgroundUsesCurrentColor = usesCurrent;
                current.BackgroundColor = usesCurrent ? elementColor : wide ? from.BackgroundColor : CssPaintValues.Background(value, declaration.Offset, elementColor);
                return current;
            }
        }

        // Outline is a separate painted box decoration, not a layout edge.
        if (property is CssProperty.OutlineWidth or CssProperty.OutlineStyle
            or CssProperty.OutlineColor or CssProperty.OutlineOffset)
        {
            if (property == CssProperty.OutlineOffset)
            {
                current.OutlineOffset = wide ? from.OutlineOffset : CssPaintValues.OutlineOffset(value, declaration.Offset);
                return current;
            }
            var edge = current.Outline;
            var outlineInherited = from.Outline;
            var outlineChanged = property switch
            {
                CssProperty.OutlineWidth => edge with { Width = wide ? outlineInherited.Width
                    : CssPaintValues.OutlineWidth(value, declaration.Offset) },
                CssProperty.OutlineStyle => edge with
                {
                    Solid = wide ? outlineInherited.Solid : value != "none",
                    Pattern = wide ? outlineInherited.Pattern : CssPaintValues.OutlineStyle(value, declaration.Offset)
                },
                CssProperty.OutlineColor => edge with { Color = wide ? outlineInherited.Color
                    : CssPaintValues.BorderColor(value, declaration.Offset) },
                _ => throw new InvalidOperationException()
            };
            {
                current.Outline = outlineChanged;
                return current;
            }
        }

        var index = (int)property - (int)CssProperty.BorderTopWidth;
        var side = index % 4;
        var component = index / 4;
        BorderEdge old = side switch
        {
            0 => current.BorderTop, 1 => current.BorderRight, 2 => current.BorderBottom,
            3 => current.BorderLeft, _ => throw new InvalidOperationException()
        };
        BorderEdge inherited = side switch
        {
            0 => from.BorderTop, 1 => from.BorderRight, 2 => from.BorderBottom,
            3 => from.BorderLeft, _ => throw new InvalidOperationException()
        };
        var changed = component switch
        {
            0 => old with { Width = wide ? inherited.Width : CssPaintValues.BorderWidth(value,
                declaration.Offset, allowRelative: true, rootFontSize: rootFontSize, elementFontSize: elementFontSize) },
            1 => old with
            {
                Solid = wide ? inherited.Solid : value is not ("none" or "hidden"),
                Hidden = wide ? inherited.Hidden : value == "hidden",
                Pattern = wide ? inherited.Pattern : CssPaintValues.EdgeStyle(value, declaration.Offset)
            },
            2 => old with
            {
                Color = wide ? inherited.Color : CssPaintValues.EdgeColor(value, declaration.Offset),
                Transparent = wide ? inherited.Transparent : value == "transparent"
            },
            _ => throw new InvalidOperationException("Unrecognized border property.")
        };
        switch (side)
        {
            case 0: current.BorderTop = changed; break;
            case 1: current.BorderRight = changed; break;
            case 2: current.BorderBottom = changed; break;
            case 3: current.BorderLeft = changed; break;
            default: throw new InvalidOperationException();
        }
        return current;
    }
}
