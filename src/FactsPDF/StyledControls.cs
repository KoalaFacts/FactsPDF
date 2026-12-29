namespace FactsPDF;

/// <summary>A text field's or textarea's text: a browser clips or scrolls what its box cannot hold, so a line wider
/// than the box, or a line past <paramref name="MaxLines"/>, fails instead of painting outside the control.
/// <paramref name="Scrolls"/>: the text scrolls inside the box, so it does not widen it.</summary>
internal sealed record FieldTextRun(string Text, TextStyle Style, int SourceOffset, int MaxLines, bool Scrolls)
    : TextRun(Text, Style, false, SourceOffset);

/// <summary>
/// Form controls that author CSS sizes, spaces or paints: they lay out as ordinary boxes that start from the
/// user-agent border, padding and background of the control, so margins, percentages, radii, shadows, wrapping
/// labels and flex or grid placement work as on any box. An unstyled control keeps the fixed vector drawing of
/// <see cref="FormControls"/>.
/// </summary>
/// <remarks>
/// Measured against headless Chrome 158 (CSS px):
/// <list type="bullet">
/// <item>An author background, border or border-radius drops the native look. The box then paints the user-agent
/// border under the author's declarations: 2px outset black on a button over #f0f0f0, 2px inset #767676 on a text
/// field and 1px solid #767676 on a select and a textarea, over white. Sizes, padding, margins, text-align,
/// line-height and shadows alone keep the native look at the new size: a 1px #767676 border of radius 2.5.</item>
/// <item>A button is border-box, <c>padding:1px 6px</c>, and shrinks to its label even as a block. Its label is
/// centred both ways. A text field is content-box, <c>padding:1px 2px</c>, with its line centred vertically; its
/// line is never lower than <c>line-height:normal</c>. A select is border-box, <c>padding:1px 0 1px 4px</c> plus
/// the 16px arrow box, whose chevron keeps its place at the border whatever the padding. A textarea is
/// content-box with 2px of padding, and its resize grip lies 2px inside the border.</item>
/// <item><c>appearance:none</c> drops the native look too. A select then loses its chevron, its arrow box and the space
/// around its text, and a checkbox or radio button is an empty box.</item>
/// <item>Otherwise a checkbox or radio button keeps its native look whatever the author paints: only its margins and its size count, and the
/// part is a square as large as the shorter side, in the middle of the box.</item>
/// </list>
/// </remarks>
internal static class StyledControls
{
    internal enum Kind { Button, Field, Select, Textarea }

    /// <summary>A control's box with the user-agent values under the author's, and its text style.</summary>
    /// <remarks>ClipsLabel: the label is one line that the box clips, as in a push-button input; a button element
    /// wraps its label and lets it overflow.</remarks>
    internal sealed record Look(Kind Kind, BoxStyle Box, TextStyle Style, bool ClipsLabel);

    /// <summary>The author margins and size of a checkbox or radio button, in CSS px, and its placement as a flex or grid item.</summary>
    internal readonly record struct Part(double Left, double Top, double Right, double Bottom, double Width, double Height, FlexStyle Flex);

    private const double Pixel = 0.75;
    private static readonly Rgb Gray = new(118 / 255d, 118 / 255d, 118 / 255d);
    private static readonly Rgb White = new(1, 1, 1);
    private static readonly Rgb NativeFace = new(239 / 255d, 239 / 255d, 239 / 255d);
    // Windows gives a button's face its system colour.
    private static readonly Rgb WindowsFace = new(240 / 255d, 240 / 255d, 240 / 255d);

    private static Kind? KindOf(string name, HtmlAttributes attributes) => name switch
    {
        "button" => Kind.Button,
        "select" => Kind.Select,
        "textarea" => Kind.Textarea,
        "input" => attributes.GetValueOrDefault("type")?.ToLowerInvariant() switch
        {
            "submit" or "reset" or "button" => Kind.Button,
            null or "" or "text" or "email" or "url" or "tel" or "password" or "number" => Kind.Field,
            _ => null
        },
        _ => null
    };

    /// <summary>
    /// The styled look of the control just computed by <paramref name="sheets"/>, or null for a control whose
    /// native drawing is unchanged (or whose type has no box to style). A flex or grid item is always a box.
    /// </summary>
    internal static Look? Read(string name, HtmlAttributes attributes, TextStyle style, BoxStyle box, CssStylesheets sheets, bool item,
        ChromePlatform platform, bool quirks, int offset)
    {
        var bare = sheets.LastAppearance == "none";
        if (bare && name is "meter" or "progress")
            throw new FactsPdfException("FPDF1201", "appearance:none on a meter or progress bar is not supported.", offset);
        if (KindOf(name, attributes) is not { } kind) return null;
        void Refuse(bool found, string what)
        {
            if (found) throw new FactsPdfException("FPDF1201", what + " on a form control is not supported.", offset);
        }
        Refuse(box.TextOverflowEllipsis, "text-overflow:ellipsis");
        Refuse(box.AspectRatioWidth > 0, "aspect-ratio");
        Refuse(!item && box.DisplayBlock && box.Flex.JustifySelf == FlexAlign.Stretch, "justify-self:stretch");
        bool Any(CssProperty first, CssProperty last)
        {
            for (var property = first; property <= last; property++) if (sheets.AuthorSets(property)) return true;
            return false;
        }
        var background = sheets.AuthorSets(CssProperty.BackgroundColor);
        var painted = bare || background || box.HasBackgroundImage
            || Any(CssProperty.BorderTopWidth, CssProperty.BorderLeftColor)
            || Any(CssProperty.BorderTopLeftRadius, CssProperty.BorderBottomLeftRadius);
        var aligned = sheets.AuthorSets(CssProperty.TextAlign);
        // Chrome draws this outline square around the rounded native look.
        Refuse(!painted && box.Outline.EffectiveWidth > 0, "An outline without a border or background");
        // A background colour alone on a text field has its own drawing in FormControls.
        var flat = kind == Kind.Field && box.BackgroundColor is not null;
        var plain = !item && !bare && (!painted || flat && !Any(CssProperty.BorderTopWidth, CssProperty.BorderLeftColor)
                && !Any(CssProperty.BorderTopLeftRadius, CssProperty.BorderBottomLeftRadius))
            && !Any(CssProperty.PaddingTop, CssProperty.PaddingLeft) && FormControls.Unstyled(box, flat)
            && style.HasNormalLineHeight && style.Transform == TextTransform.None
            && !(aligned && kind != Kind.Button && style.Alignment != TextAlignment.Left);
        var grip = kind == Kind.Textarea && sheets.LastResize != "none";
        if (plain && (kind != Kind.Textarea || grip)) return null;

        var ua = kind switch
        {
            Kind.Button => new BorderEdge(2 * Pixel, true, new Rgb(0, 0, 0)) { Pattern = BorderPattern.Outset },
            Kind.Field => new BorderEdge(2 * Pixel, true, Gray) { Pattern = BorderPattern.Inset },
            _ => new BorderEdge(Pixel, true, Gray)
        };
        double vertical = kind switch { Kind.Textarea => 2, Kind.Select when bare => 0, _ => 1 };
        double start = kind switch { Kind.Button => 6, Kind.Select => bare ? 0 : 4, _ => 2 };
        // The native look strokes 1px where the box still reserves its 2px border.
        var native = !painted;
        var inset = native ? ua.Width / Pixel - 1 : 0;
        // A select keeps its space around the text and its arrow box inside the author's padding.
        var select = kind == Kind.Select;
        CssLength Padding(CssProperty property, CssLength value, double own)
        {
            var extra = (select ? own + inset : inset) * Pixel;
            if (!sheets.AuthorSets(property)) return new CssLength((own + inset) * Pixel);
            return value.IsPercent ? value with { Fixed = value.Fixed + extra } : new CssLength(value.Value + extra);
        }
        BorderEdge Edge(BorderEdge edge, CssProperty width, CssProperty pattern, CssProperty color)
        {
            if (native) return new BorderEdge(Pixel, true, Gray);
            if (!sheets.AuthorSets(pattern)) edge = edge with { Solid = true, Hidden = false, Pattern = ua.Pattern };
            if (!sheets.AuthorSets(width)) edge = edge with { Width = ua.Width };
            if (!sheets.AuthorSets(color)) edge = edge with { Color = ua.Color, Transparent = false };
            return edge;
        }
        // Without its native look a select has a button's face on Linux and is white elsewhere.
        var face = native ? kind == Kind.Button ? NativeFace : White
            : kind == Kind.Button ? platform == ChromePlatform.Windows ? WindowsFace : NativeFace
            : select && platform == ChromePlatform.Linux ? NativeFace : White;
        var corner = new BoxCorner(new CssLength(2.5 * Pixel), new CssLength(2.5 * Pixel));
        var result = box with
        {
            PaddingTop = Padding(CssProperty.PaddingTop, box.PaddingTop, vertical),
            PaddingRight = Padding(CssProperty.PaddingRight, box.PaddingRight, select && !bare ? 16 : start),
            PaddingBottom = Padding(CssProperty.PaddingBottom, box.PaddingBottom, vertical),
            PaddingLeft = Padding(CssProperty.PaddingLeft, box.PaddingLeft, start),
            BorderTop = Edge(box.BorderTop, CssProperty.BorderTopWidth, CssProperty.BorderTopStyle, CssProperty.BorderTopColor),
            BorderRight = Edge(box.BorderRight, CssProperty.BorderRightWidth, CssProperty.BorderRightStyle, CssProperty.BorderRightColor),
            BorderBottom = Edge(box.BorderBottom, CssProperty.BorderBottomWidth, CssProperty.BorderBottomStyle, CssProperty.BorderBottomColor),
            BorderLeft = Edge(box.BorderLeft, CssProperty.BorderLeftWidth, CssProperty.BorderLeftStyle, CssProperty.BorderLeftColor),
            BackgroundColor = background ? box.BackgroundColor : face,
            BorderBoxSizing = sheets.AuthorSets(CssProperty.BoxSizing) ? box.BorderBoxSizing
                // Chrome's quirks sheet: input:not([type=image]), textarea{box-sizing:border-box}.
                : kind is Kind.Button or Kind.Select || quirks,
            ControlMark = kind == Kind.Select && !bare ? ControlMark.Chevron : grip ? ControlMark.Grip : ControlMark.None,
            Corners = native ? new BoxCorners(corner, corner, corner, corner) : box.Corners,
        };
        // Text decorations do not reach an atomic inline box, and a control starts its text afresh.
        style = style with
        {
            Alignment = aligned ? style.Alignment : kind == Kind.Button ? TextAlignment.Center : TextAlignment.Left
        };
        return new Look(kind, result, style, ClipsLabel: kind == Kind.Button && name == "input");
    }

    /// <summary>A checkbox or radio button with appearance:none: an empty box in the user-agent margins that paints only
    /// what the author gives it, and sits on its bottom margin edge.</summary>
    internal static BlockNode Bare(bool radio, TextStyle style, BoxStyle box, CssStylesheets sheets, int offset)
    {
        CssLength Margin(CssProperty property, CssLength value, double own) =>
            sheets.AuthorSets(property) ? value : new CssLength(own * Pixel);
        return new ControlNode("div", style, box with
        {
            MarginLeft = Margin(CssProperty.MarginLeft, box.MarginLeft, radio ? 5 : 4),
            MarginTop = Margin(CssProperty.MarginTop, box.MarginTop, 3),
            MarginRight = Margin(CssProperty.MarginRight, box.MarginRight, 3),
            MarginBottom = Margin(CssProperty.MarginBottom, box.MarginBottom, radio ? 0 : 3),
            BorderBoxSizing = !sheets.AuthorSets(CssProperty.BoxSizing) || box.BorderBoxSizing,
            SizeKeywords = box.Width is null && box.DisplayBlock && !box.SizeKeywords.Any
                ? new SizeKeywords(SizeKeyword.FitContent, SizeKeyword.None, SizeKeyword.None) : box.SizeKeywords,
            DisplayBlock = false
        }, offset, double.PositiveInfinity);
    }

    /// <summary>The margins and size of a checkbox or radio button: the author's over the user-agent ones.</summary>
    internal static Part ReadPart(bool radio, BoxStyle box, CssStylesheets sheets, FlexStyle? container, int offset)
    {
        const double Size = FormControls.PartSize;
        double Length(CssProperty property, CssLength? value, double fallback)
        {
            if (!sheets.AuthorSets(property) || value is not { } length) return fallback;
            if (length.IsPercent || length.Value < 0)
                throw new FactsPdfException("FPDF1201",
                    "Percentages and negative margins on a checkbox or radio button are not supported.", offset);
            return length.Value / Pixel;
        }
        if (box.MarginLeftAuto || box.MarginRightAuto || box.MinWidth is not null || box.MaxWidth is not null
            || box.MinHeight is not null || box.MaxHeight is not null || box.DisplayBlock || box.Effects != PaintEffects.None)
            throw new FactsPdfException("FPDF1201",
                "Automatic margins, minimum and maximum sizes, effects and display:block on a checkbox or radio button are not supported.", offset);
        // A grid item with no size of its own fills its cell, whose size is not known here.
        if (container is { Display: BoxDisplay.Grid } && (box.Width is null && (box.Flex.JustifySelf ?? container.JustifyItems) == FlexAlign.Stretch
                || box.Height is null && (box.Flex.AlignSelf ?? container.AlignItems) == FlexAlign.Stretch))
            throw new FactsPdfException("FPDF1201",
                "A checkbox or radio button that stretches as a grid item is not supported; give it a width and height, or align it with place-self.", offset);
        // A stretched item draws its part in the middle.
        var flex = container is not null && box.Height is null && (box.Flex.AlignSelf ?? container.AlignItems) == FlexAlign.Stretch
            ? box.Flex with { AlignSelf = FlexAlign.Center } : box.Flex;
        return new Part(
            Length(CssProperty.MarginLeft, box.MarginLeft, radio ? 5 : 4), Length(CssProperty.MarginTop, box.MarginTop, 3),
            Length(CssProperty.MarginRight, box.MarginRight, 3), Length(CssProperty.MarginBottom, box.MarginBottom, radio ? 0 : 3),
            Length(CssProperty.Width, box.Width, Size), Length(CssProperty.Height, box.Height, Size), flex);
    }

    /// <summary>The control as a block node: a flex box around its text.</summary>
    /// <remarks>contentWidth is the automatic content width in points (a button's is its label's), rows a textarea's
    /// rows and 1 for every other control.</remarks>
    internal static BlockNode Build(Look look, string text, TextStyle textStyle, double? contentWidth, int rows,
        PdfOptions options, int offset)
    {
        var style = look.Style;
        var kind = look.Kind;
        var fonts = FontRoles.Chain(options, FontRoles.Role(style), offset);
        if (fonts.Count == 0)
            throw new FactsPdfException("FPDF1301", "A form control prints in a supplied font; supply an explicit font chain.", offset);
        var (ascent, descent, gap) = fonts[0].VerticalMetrics(options.ChromePlatform, style.FontSize / Pixel).Rounded();
        var normal = (ascent + descent + gap) * Pixel;
        var line = style.HasNormalLineHeight ? normal : style.AbsoluteLineHeight ?? style.FontSize * style.LineHeight;
        if (kind == Kind.Field && line < normal)
        {
            line = normal;
            style = style with { AbsoluteLineHeight = null, LineHeight = TextStyle.NormalLineHeight };
        }
        var box = look.Box;
        var verticalEdges = box.PaddingTop.Value + box.PaddingBottom.Value + box.BorderTop.EffectiveWidth + box.BorderBottom.EffectiveWidth;
        if (box.PaddingTop.IsPercent || box.PaddingBottom.IsPercent || box.Height is { IsPercent: true })
            throw new FactsPdfException("FPDF1201", "Percentage heights and vertical padding on a form control are not supported.", offset);
        var contentHeight = box.Height is { } height ? Math.Max(0, height.Value - (box.BorderBoxSizing ? verticalEdges : 0)) : rows * line;
        if (box.MinHeight is { IsPercent: false } minimum)
            contentHeight = Math.Max(contentHeight, minimum.Value - (box.BorderBoxSizing ? verticalEdges : 0));

        var run = style with
        {
            Color = textStyle.Color, FontSize = textStyle.FontSize, Weight = textStyle.Weight, Slant = textStyle.Slant,
            Families = textStyle.Families, LetterSpacing = textStyle.LetterSpacing, Transform = textStyle.Transform,
            NoWrap = kind is Kind.Field or Kind.Select || look.ClipsLabel || style.NoWrap,
            PreserveSpaces = kind is Kind.Field or Kind.Textarea || look.ClipsLabel || style.PreserveSpaces,
            PreserveLineBreaks = kind is Kind.Field or Kind.Textarea || style.PreserveLineBreaks,
            BreakWords = kind == Kind.Textarea || style.BreakWords
        };
        var paragraph = new Paragraph(run, offset);
        if (text.Length == 0) paragraph.Runs.Add(new TextRun("", run, true, offset));
        else if (kind == Kind.Button && !look.ClipsLabel) paragraph.Runs.Add(new TextRun(text, run, false, offset));
        else paragraph.Runs.Add(new FieldTextRun(text, run, offset,
            kind == Kind.Textarea ? (int)Math.Floor(contentHeight / line + 0.001) : 1, kind != Kind.Button));
        paragraph.IsAnonymous = true;

        var inner = new BlockNode("div", style, BoxStyle.Initial with
        {
            MinWidth = box.Width is null && contentWidth is { } content ? new CssLength(content) : new CssLength(0),
            MinHeight = kind == Kind.Textarea && box.Height is null ? new CssLength(rows * line) : null
        }, offset);
        inner.Add(paragraph);

        var width = box.Width;
        var outer = box with
        {
            Width = width,
            // A control shrinks to its content as a block too.
            SizeKeywords = width is null && box.DisplayBlock && !box.SizeKeywords.Any
                ? new SizeKeywords(SizeKeyword.FitContent, SizeKeyword.None, SizeKeyword.None) : box.SizeKeywords,
            DisplayBlock = false,
            Flex = box.Flex with
            {
                Display = BoxDisplay.Flex,
                Direction = FlexFlowDirection.Column,
                JustifyContent = kind == Kind.Textarea ? FlexJustify.FlexStart : FlexJustify.Center,
                AlignItems = FlexAlign.Stretch
            }
        };
        // A textarea scrolls its content, so it sits on its bottom edge; an empty field sits as if it had text.
        var node = kind == Kind.Textarea ? new ControlNode("div", style, outer, offset, double.PositiveInfinity)
            : text.Length > 0 ? new BlockNode("div", style, outer, offset)
            : new ControlNode("div", style, outer, offset,
                box.MarginTop.Value + box.BorderTop.EffectiveWidth + box.PaddingTop.Value + (contentHeight - line) / 2
                    + (line == normal ? Math.Floor(gap / 2) * Pixel : (line - (ascent + descent) * Pixel) / 2) + ascent * Pixel);
        node.Add(inner);
        return node;
    }
}
