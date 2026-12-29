namespace FactsPDF;

/// <summary>
/// The form controls FactsPDF prints the way Chrome prints them: <c>button</c>, the push-button
/// inputs (submit, reset, button), the text-field inputs (text, email, url, tel, password and an
/// unknown type), checkboxes and radio buttons, <c>input type=hidden</c>, a closed (drop-down)
/// <c>select</c>, <c>textarea</c>, <c>meter</c> and <c>progress</c>. A control is an atomic inline vector
/// box (its rounded background and border, Chrome's checkbox and radio shapes, the drop-down chevron, the
/// resize grip or the gauge bars) with its label, value or placeholder as ordinary text on top.
/// </summary>
/// <remarks>
/// Geometry measured against headless Chrome (all in CSS px, the control's border box at the origin):
/// <list type="bullet">
/// <item>A push button is the user-agent 2px border and <c>padding:1px 6px</c>; its text is centred and its
/// width is 16 plus the text advance. Painted as a rounded rectangle path inset 0.5px with radius 2: filled
/// #efefef, then stroked 1px #767676.</item>
/// <item>A text field is the 2px border and <c>padding:1px 2px</c> around a content box
/// <c>size * avg + (max - avg)</c> wide (size 20 by default), where max is the font's bounding box width and
/// avg its average character width; painted the same way with a white fill and a 1px #767676 stroke. Text
/// starts 4px in.</item>
/// <item>Both are 6px taller than one line of <c>line-height:normal</c>, and the text baseline lies 3px below
/// the top plus the line's ascent.</item>
/// <item>A placeholder is #757575; a password shows one U+2022 bullet per character.</item>
/// <item>A checkbox or radio button is Chrome's 13px native part inside the user-agent margins (checkbox
/// <c>3px 3px 3px 4px</c>, radio <c>3px 3px 0 5px</c>), its border-box bottom on the text baseline. The part
/// follows Chrome's native theme: a white background (inset 0.2px) under a 1px #767676 stroke (inset 0.5px),
/// with radius 2 for the checkbox and a circle for the radio. A checked checkbox fills the background with
/// the accent #0075ff, draws no border and strokes a white check mark (0.16 of the size wide); a checked
/// radio strokes its border in the accent and fills a centred accent dot inset 0.2 of the size.</item>
/// <item>A closed select (Chrome 158 reference pack, wave C18) is the 1px border with <c>padding:1px 4px</c>
/// and a 16px arrow box at the end: <c>ceil(widest option) + 22</c> wide and one line plus 4px tall. Painted as
/// a rounded rectangle inset 0.5px, radius 2, filled white and stroked 1px in #767676; the chevron is a 2px
/// stroke in the text colour from (W-13, y) through (W-9, y+4) to (W-5, y) with y = floor(H/2) - 2. The selected
/// option's label starts 5px in, its baseline 2px below the top plus the line's ascent.</item>
/// <item>A textarea is the 1px border and 2px padding around <c>cols * avg</c> (ceiled to whole px) plus the 15px
/// scrollbar gutter, by <c>rows</c> lines: painted like the select (white, 1px #767676) with
/// Chrome's resize grip, two black and two white 1px diagonals at 0.6 alpha in the bottom-right corner.
/// Text starts 3px in; each line's baseline is 3px plus the ascent plus whole lines below the top, and the box's
/// baseline is its bottom margin edge.</item>
/// <item>meter and progress (at the measured 16px font size) are 5em and 10em by 1em boxes aligned by the
/// user-agent <c>vertical-align:-0.2em</c>, with an 8px bar centred in them. meter: an #efefef track
/// rounded with radius 4, a 1px #767676 ring at 77/255 alpha around an inner track inset 1px (radius 3),
/// and a value bar <c>floor(ratio * (width - 2))</c> wide inside the inner track, green #107c10, amber #ffb900
/// or red #d83b01 by the gauge region of low, high and optimum. progress: the #efefef track (radius 4), the
/// accent #0075ff value <c>floor(ratio * width)</c> wide clipped to the track, and a 1px #767676 border at
/// 128/255 alpha inset 0.5px (radius 3.5); an indeterminate bar prints as Chrome's first frame, a 32px
/// accent pill 4px from the start.</item>
/// </list>
/// Everything else (other input types, author sizing, padding, borders or backgrounds, appearance,
/// accent-color on a checked control, a dark color-scheme, disabled states) fails explicitly rather than
/// printing something Chrome would not.
/// </remarks>
internal static class FormControls
{
    internal static bool Tag(string name) => name is "input" or "button" or "select" or "textarea" or "meter" or "progress";

    /// <summary>Computed ::placeholder text and box styles, when a ::placeholder rule exists.</summary>
    internal readonly record struct PlaceholderLook(TextStyle Style, BoxStyle Box);

    private const double PixelsPerPoint = 4d / 3;
    private const double PointsPerPixel = 0.75;
    // The user-agent border and padding of a control, in CSS px.
    private const double Border = 2, PushPaddingX = 6, TextPaddingX = 2, PaddingY = 1;
    private const int DefaultSize = 20;
    private const int MaxSize = 512;

    // Chrome's native part colours (light scheme): the control border, the accent of a checked control and
    // the background.
    private static readonly Rgb PartBorder = new(118 / 255d, 118 / 255d, 118 / 255d);
    private static readonly Rgb Accent = new(0, 117 / 255d, 1);
    private static readonly Rgb White = new(1, 1, 1);
    internal static readonly Rgb PlaceholderColor = new(117 / 255d, 117 / 255d, 117 / 255d);
    // Chrome's author-styled text field uses a flat background with a 2px beveled border, and a disabled
    // push button layers its face, border and label at reduced alpha.
    private static readonly Rgb StyledBorderDark = new(33 / 255d, 33 / 255d, 33 / 255d);
    private static readonly Rgb StyledBorderLight = new(202 / 255d, 202 / 255d, 202 / 255d);
    private static readonly Rgb DisabledBackdrop = new(169 / 255d, 169 / 255d, 169 / 255d, 0.2);
    private static readonly Rgb DisabledFace = new(239 / 255d, 239 / 255d, 239 / 255d, 0.302);
    private static readonly Rgb DisabledBorder = new(118 / 255d, 118 / 255d, 118 / 255d, 0.302);
    private static readonly Rgb DisabledText = new(16 / 255d, 16 / 255d, 16 / 255d, 0.302);
    private static readonly Rgb DisabledInputFace = new(1, 1, 1, 0.6);
    private static readonly Rgb DisabledInputText = new(84 / 255d, 84 / 255d, 84 / 255d);
    internal const double PartSize = 13;

    /// <summary>The attributes a control accepts: those that change nothing on paper, and those Build reads
    /// (<c>checked</c>, <c>size</c>, <c>multiple</c>, <c>rows</c>, <c>cols</c>, the meter and progress values).
    /// <c>readonly</c> paints a text field or textarea exactly like an editable one.</summary>
    internal static bool Attribute(string element, string attribute)
    {
        switch (element)
        {
            case "select":
                return attribute is "name" or "form" or "required" or "autocomplete" or "size" or "multiple";
            case "textarea":
                return attribute is "name" or "form" or "required" or "autocomplete" or "placeholder" or "rows" or "cols"
                    or "readonly" or "maxlength" or "minlength" or "wrap" or "dirname";
            case "meter":
                return attribute is "value" or "min" or "max" or "low" or "high" or "optimum";
            case "progress":
                return attribute is "value" or "max";
        }
        if (attribute is "name" or "form" or "autofocus" or "formaction" or "formenctype" or "formmethod"
            or "formnovalidate" or "formtarget" or "popovertarget" or "popovertargetaction" or "value")
            return true;
        return element == "input" && attribute is ("type" or "placeholder" or "size" or "required" or "autocomplete"
            or "maxlength" or "minlength" or "pattern" or "list" or "spellcheck" or "inputmode" or "autocapitalize"
            or "checked" or "readonly" or "disabled" or "min" or "max" or "step" or "accept")
            || element == "button" && attribute is "type" or "disabled";
    }

    /// <summary>
    /// A precise reason for a form-related or ruby element the reader does not accept yet, or null for any
    /// other element. Each still fails FPDF1102, naming what Chrome paints that FactsPDF does not.
    /// </summary>
    internal static string? UnsupportedReason(string name) => name switch
    {
        "selectedcontent" => "selectedcontent is not supported yet: it mirrors the selected option of a customizable select (appearance:base-select), which is not supported.",
        "option" or "optgroup" => $"{name} is supported only inside a select (option) or a datalist (not rendered); on its own Chrome paints it as a padded or bold block, which is not supported yet.",
        "legend" => "legend is not supported yet: Chrome places a fieldset's first legend across the top border (the border moves down to the legend's middle and is cut behind the legend's border box), which needs fieldset layout FactsPDF does not have yet.",
        "ruby" or "rt" or "rp" or "rb" or "rtc" => $"{name} is not supported yet: ruby annotations are laid out above their base text at half size, and rp is hidden inside ruby.",
        _ => null
    };

    /// <summary>One option of a select: the label it shows (the label attribute or its collapsed text) and
    /// whether it carries <c>selected</c> or <c>disabled</c>.</summary>
    internal readonly record struct SelectOption(string Label, bool Selected, bool Disabled);

    /// <summary>
    /// Builds the control's box, or null for <c>input type=hidden</c>, which has none. The label is a
    /// button's collapsed label or a textarea's text (its first newline already dropped); the select
    /// options are a select's options in tree order.
    /// </summary>
    internal static BlockChild? Build(string name, HtmlAttributes attributes, string? label, TextStyle style, BoxStyle box,
        int offset, PdfOptions options, SvgDocument svg, Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved,
        FormContext context, StyledControls.Look? look, StyledControls.Part? part, IReadOnlyList<SelectOption>? selectOptions = null,
        PlaceholderLook? placeholderLook = null)
    {
        var type = attributes.GetValueOrDefault("type")?.ToLowerInvariant();
        if (name == "input" && type == "hidden") return null;
        context.Check(offset);
        switch (name)
        {
            case "select": return Select(attributes, selectOptions ?? [], style, box, offset, options, svg, resolved, look);
            case "textarea": return Textarea(attributes, label ?? "", style, box, offset, options, svg, resolved, look);
            case "meter": return Meter(attributes, style, box, offset, svg);
            case "progress": return Progress(attributes, style, box, offset, svg, context);
        }
        bool push;
        if (name == "button")
        {
            push = type is null or "" or "submit" or "reset" or "button"
                ? true : throw new FactsPdfException("FPDF1103", "button type must be submit, reset or button.", offset);
        }
        else
        {
            switch (type)
            {
                case "checkbox": case "radio":
                    return Checkable(type == "radio", attributes, style, box, offset, svg, context, part!.Value);
                case "submit": case "reset": case "button": push = true; break;
                case null: case "": case "text": case "email": case "url": case "tel": case "password": case "number": push = false; break;
                default:
                    throw new FactsPdfException("FPDF1103",
                        $"input type '{type}' is not supported yet; supported types are text, email, url, tel, password, checkbox, radio, submit, reset, button and hidden.", offset);
            }
        }
        if (look is null) CheckUnstyled(box, offset, allowBackground: !push);
        else if (attributes.ContainsKey("disabled"))
            throw new FactsPdfException("FPDF1201", "Author styling on a disabled form control is not supported yet.", offset);
        var disabledPush = push && attributes.ContainsKey("disabled");
        var disabledInput = !push && attributes.ContainsKey("disabled");
        var (font, fontPixels, lineHeight, baselineFromContent) = ControlFont(style, options, offset, styled: look is not null);

        string text;
        var textStyle = style;
        if (push)
        {
            text = name == "button" ? label! : attributes.GetValueOrDefault("value") ?? type switch
            {
                "reset" => "Reset", "button" => "", _ => "Submit"
            };
            if (text.Length == 0)
                throw new FactsPdfException("FPDF1103", "A button without a label is not supported yet.", offset);
        }
        else
        {
            var value = attributes.GetValueOrDefault("value") ?? "";
            if (value.AsSpan().IndexOfAny('\r', '\n', '\t') >= 0)
                throw new FactsPdfException("FPDF1103", "A text field value cannot contain line breaks or tabs.", offset);
            if (type == "password") value = new string('•', value.EnumerateRunes().Count());
            var placeholderText = value.Length == 0 && attributes.GetValueOrDefault("placeholder") is { Length: > 0 } hint ? hint : null;
            if (placeholderText is not null)
            {
                if (placeholderText.AsSpan().IndexOfAny('\r', '\n', '\t') >= 0)
                    throw new FactsPdfException("FPDF1103", "A placeholder cannot contain line breaks or tabs.", offset);
                text = placeholderText;
                textStyle = placeholderLook?.Style ?? (style with { Color = PlaceholderColor });
            }
            else text = value;
        }
        if (disabledPush) textStyle = style with { Color = DisabledText };
        else if (disabledInput && style.Color == new Rgb(0, 0, 0)) textStyle = style with { Color = DisabledInputText };

        if (look is not null)
        {
            if (!push && text.Length > 0 && placeholderLook?.Box.BackgroundColor is not null && (attributes.GetValueOrDefault("value") ?? "").Length == 0)
                throw new FactsPdfException("FPDF1201", "A ::placeholder background on an author-styled text field is not supported.", offset);
            return StyledControls.Build(look, text, textStyle,
                push ? null : FieldContentPixels(type, attributes, font, fontPixels, options.ChromePlatform, offset) * PointsPerPixel, 1, options, offset);
        }
        var glyphs = TextLines.ShapeText(text, textStyle, offset, options, resolved);
        var textWidth = 0d;
        foreach (var glyph in glyphs) textWidth += glyph.Width;
        var textPixels = textWidth * PixelsPerPoint;
        double boxWidth, textX;
        var boxHeight = Border * 2 + PaddingY * 2 + lineHeight;
        if (push)
        {
            boxWidth = Math.Round(Border * 2 + PushPaddingX * 2 + textPixels, MidpointRounding.AwayFromZero);
            textX = (boxWidth - textPixels) / 2;
        }
        else
        {
            var content = FieldContentPixels(type, attributes, font, fontPixels, options.ChromePlatform, offset);
            boxWidth = Border * 2 + TextPaddingX * 2 + content;
            textX = Border + TextPaddingX;
            if (textPixels > content + 0.001)
                throw new FactsPdfException("FPDF1302",
                    "A text field value wider than the field is clipped and scrolled by a browser, which is not supported; widen it with size.", offset);
        }

        var path = RoundedRectangle(0.5, 0.5, boxWidth - 1, boxHeight - 1, 2);
        SvgShape[] shapes;
        if (push)
        {
            if (disabledPush)
            {
                shapes =
                [
                    new SvgShape { Path = path, Transform = SvgMatrix.Identity, Fill = DisabledBackdrop, SourceOffset = offset },
                    new SvgShape { Path = path, Transform = SvgMatrix.Identity, Fill = DisabledFace, SourceOffset = offset },
                    new SvgShape { Path = path, Transform = SvgMatrix.Identity, Stroke = DisabledBorder, StrokeWidth = 1, MiterLimit = 4, SourceOffset = offset },
                ];
            }
            else
            {
                shapes =
                [
                    new SvgShape { Path = path, Transform = SvgMatrix.Identity, Fill = new Rgb(239 / 255d, 239 / 255d, 239 / 255d), SourceOffset = offset },
                    new SvgShape { Path = path, Transform = SvgMatrix.Identity, Stroke = FieldBorder, StrokeWidth = 1, MiterLimit = 4, SourceOffset = offset },
                ];
            }
        }
        else if (box.BackgroundColor is { } authorFill)
        {
            shapes = StyledTextFieldShapes(boxWidth, boxHeight, authorFill, offset, disabledInput);
        }
        else if (disabledInput)
        {
            shapes =
            [
                new SvgShape { Path = path, Transform = SvgMatrix.Identity, Fill = DisabledBackdrop, SourceOffset = offset },
                new SvgShape { Path = path, Transform = SvgMatrix.Identity, Fill = DisabledInputFace, SourceOffset = offset },
                new SvgShape { Path = path, Transform = SvgMatrix.Identity, Stroke = DisabledBorder, StrokeWidth = 1, MiterLimit = 4, SourceOffset = offset },
            ];
        }
        else
        {
            shapes =
            [
                new SvgShape { Path = path, Transform = SvgMatrix.Identity, Fill = White, SourceOffset = offset },
                new SvgShape { Path = path, Transform = SvgMatrix.Identity, Stroke = FieldBorder, StrokeWidth = 1, MiterLimit = 4, SourceOffset = offset },
            ];
        }
        if (!push && placeholderLook?.Box.BackgroundColor is { } placeholderFill && text.Length > 0
            && (attributes.GetValueOrDefault("value") ?? "").Length == 0)
        {
            var inner = Rectangle(Border + TextPaddingX, Border + PaddingY,
                boxWidth - 2 * (Border + TextPaddingX), boxHeight - 2 * (Border + PaddingY));
            shapes = [.. shapes, new SvgShape { Path = inner, Transform = SvgMatrix.Identity, Fill = placeholderFill, SourceOffset = offset }];
        }
        var commands = 0;
        foreach (var shape in shapes) commands += shape.Path.Length + 1;
        var graphic = svg.Add(new SvgGraphic
        {
            ViewBox = (0, 0, boxWidth, boxHeight), Shapes = shapes, CommandCount = commands
        });
        var texts = text.Length == 0 ? null : new[]
        {
            new ControlText(glyphs, textWidth, textX * PointsPerPixel, (Border + PaddingY + baselineFromContent) * PointsPerPixel)
        };
        var sized = BoxStyle.Initial with
        {
            Width = new CssLength(boxWidth * PointsPerPixel), Height = new CssLength(boxHeight * PointsPerPixel),
            InlineAlign = box.InlineAlign
        };
        return new ImageNode(null, style, sized, offset, null, graphic, texts,
            (Border + PaddingY + baselineFromContent) * PointsPerPixel);
    }

    // The automatic content width of a text field: its size attribute in average characters, in CSS px.
    private static double FieldContentPixels(string? type, HtmlAttributes attributes, PdfFont font, double fontPixels,
        ChromePlatform platform, int offset)
    {
        var size = DefaultSize;
        // A number field with both limits is as wide as the longest number they and the step allow, beside the
        // 15px its spin buttons keep on screen.
        var digits = type == "number" ? NumberDigits(attributes, offset) : 0;
        if (digits > 0) size = digits;
        // size does not apply to a number field.
        if (type != "number" && attributes.GetValueOrDefault("size") is { } sizeValue)
        {
            // The size attribute is a positive integer; an invalid or zero value falls back to 20.
            if (sizeValue.Length is > 0 and <= 4 && sizeValue.All(char.IsAsciiDigit))
            {
                var parsed = int.Parse(sizeValue, System.Globalization.CultureInfo.InvariantCulture);
                if (parsed > 0) size = parsed;
            }
            if (size > MaxSize)
                throw new FactsPdfException("FPDF1103", $"A text field size above {MaxSize} is not supported.", offset);
        }
        var average = Math.Round(AverageCharacterWidth(font, fontPixels, platform), MidpointRounding.AwayFromZero);
        var maximum = Math.Round((font.XMax1000 - font.XMin1000) / 1000 * fontPixels, MidpointRounding.AwayFromZero);
        return Math.Ceiling(size * average + (maximum - average)) + (digits > 0 ? 15 : 0);
    }

    // The characters of the longest number a number field with min, max and a step can hold (Chrome's
    // NumberInputType::SizeShouldIncludeDecoration); zero when it has no such limit.
    private static int NumberDigits(HtmlAttributes attributes, int offset)
    {
        int before = 0, after = 0;
        foreach (var name in (ReadOnlySpan<string>)["min", "max", "step"])
        {
            var value = attributes.GetValueOrDefault(name) ?? "";
            if (name == "step" && value.Equals("any", StringComparison.OrdinalIgnoreCase)) return 0;
            if (value.Contains('e', StringComparison.OrdinalIgnoreCase) && double.TryParse(value, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out _))
                throw new FactsPdfException("FPDF1103", $"The {name} of a number field cannot use an exponent.", offset);
            var negative = value.StartsWith('-');
            var number = negative ? value.AsSpan(1) : value.AsSpan();
            var point = number.IndexOf('.');
            var whole = (point < 0 ? number : number[..point]).TrimStart('0');
            var fraction = point < 0 ? default : number[(point + 1)..];
            var valid = number.Length > 0 && !(point >= 0 && fraction.IsEmpty)
                && !whole.ContainsAnyExceptInRange('0', '9') && !fraction.ContainsAnyExceptInRange('0', '9');
            if (name == "step") valid = valid && !negative && (whole.Length > 0 || fraction.ContainsAnyExcept('0'));
            if (!valid)
            {
                if (name != "step") return 0;
                whole = "1"; // the default step
                fraction = default;
                negative = false;
            }
            before = Math.Max(before, Math.Max(whole.Length, 1) + (negative ? 1 : 0));
            after = Math.Max(after, fraction.Length);
        }
        var digits = before + (after > 0 ? after + 1 : 0);
        return digits <= MaxSize ? digits : throw new FactsPdfException("FPDF1103", $"A text field size above {MaxSize} is not supported.", offset);
    }

    // The supplied font a control's text prints in, its size in px, and Chrome's line-height:normal line (the
    // ascent, descent and line gap each rounded to whole px) with the baseline's place in it.
    internal static (PdfFont Font, double FontPixels, double LineHeight, double Baseline) ControlFont(TextStyle style,
        PdfOptions options, int offset, bool styled = false)
    {
        var fonts = FontRoles.Chain(options, FontRoles.Role(style), offset);
        if (fonts.Count == 0)
            throw new FactsPdfException("FPDF1301", "A form control prints in a supplied font; supply an explicit font chain.", offset);
        if (!styled && !style.HasNormalLineHeight)
            throw new FactsPdfException("FPDF1201", "line-height on a form control is not supported yet.", offset);
        var font = fonts[0];
        var fontPixels = style.FontSize * PixelsPerPoint;
        var (ascent, descent, gap) = font.VerticalMetrics(options.ChromePlatform, fontPixels).Rounded();
        return (font, fontPixels, ascent + descent + gap, ascent + Math.Floor(gap / 2));
    }

    private static double Advance(List<TextLines.Glyph> glyphs)
    {
        var width = 0d;
        foreach (var glyph in glyphs) width += glyph.Width;
        return width;
    }

    // The select's user-agent border, its padding (1px 4px, plus Chrome's 16px arrow box at the end) and the
    // chevron, 8px wide and 4px high, in CSS px.
    private const double SelectBorder = 1, SelectPaddingY = 1, SelectPaddingStart = 4, SelectArrowBox = 16;
    private const double ArrowWidth = 8, ArrowHeight = 4, ArrowStroke = 2;
    // A textarea's border and padding, the scrollbar gutter its width reserves, and its default cols and rows.
    private const double TextareaBorder = 1, TextareaPadding = 2, ScrollbarGutter = 15;
    private const int DefaultCols = 20, DefaultRows = 2, MaxColsOrRows = 1000;
    // The border of a button, text field, select or textarea: opaque #767676, stroked 1px wide.
    private static readonly Rgb FieldBorder = new(118 / 255d, 118 / 255d, 118 / 255d);
    private static readonly Rgb Placeholder = new(117 / 255d, 117 / 255d, 117 / 255d);
    // The gauge colours: the #efefef track, the meter's ring (#767676 at 77/255), the progress border (#767676 at
    // 128/255) and the meter's three gauge regions.
    private static readonly Rgb Track = new(239 / 255d, 239 / 255d, 239 / 255d);
    private static readonly Rgb MeterRing = new(118 / 255d, 118 / 255d, 118 / 255d, 77 / 255d);
    private static readonly Rgb ProgressBorder = new(118 / 255d, 118 / 255d, 118 / 255d, 128 / 255d);
    private static readonly Rgb MeterOptimum = new(16 / 255d, 124 / 255d, 16 / 255d);
    private static readonly Rgb MeterSuboptimum = new(1, 185 / 255d, 0);
    private static readonly Rgb MeterEvenLessGood = new(216 / 255d, 59 / 255d, 1 / 255d);
    // meter and progress: 5em and 10em by 1em at the measured 16px, with the 8px bar centred.
    private const double GaugeFontPoints = 12, GaugeHeight = 16, GaugeBarTop = 4, GaugeBarHeight = 8;
    private const double MeterWidth = 80, ProgressWidth = 160;

    // Chrome's closed (drop-down) select (LayoutMenuList and NativeThemeBase::PaintMenuList), measured in the
    // C18 reference pack: the content is as wide as the widest option, whole px; the shown option is the last one
    // marked selected, otherwise the first that is not disabled.
    private static BlockChild Select(HtmlAttributes attributes, IReadOnlyList<SelectOption> selectOptions, TextStyle style, BoxStyle box,
        int offset, PdfOptions options, SvgDocument svg, Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved,
        StyledControls.Look? look)
    {
        if (attributes.ContainsKey("multiple") || NonNegativeInteger(attributes.GetValueOrDefault("size")) > 1)
            throw new FactsPdfException("FPDF1103",
                "A list box (a select with multiple or a size above 1) prints its rows beside a scrollbar whose arrows Chrome draws with a system font, which is not supported; only the closed drop-down select is.", offset);
        if (look is null) CheckUnstyled(box, offset);
        var (_, _, lineHeight, baseline) = ControlFont(style, options, offset, styled: look is not null);
        var shown = -1;
        for (var i = 0; i < selectOptions.Count; i++) if (selectOptions[i].Selected) shown = i;
        for (var i = 0; shown < 0 && i < selectOptions.Count; i++) if (!selectOptions[i].Disabled) shown = i;
        if (shown < 0 && selectOptions.Count > 0)
            throw new FactsPdfException("FPDF1103", "A select whose options are all disabled, none selected, shows no option, which is not supported.", offset);
        List<TextLines.Glyph>? shownGlyphs = null;
        double widest = 0, shownWidth = 0;
        for (var i = 0; i < selectOptions.Count; i++)
        {
            var label = UnicodeCaseMapping.Transform(selectOptions[i].Label, style.Transform, style.CaseLanguage, offset);
            var glyphs = TextLines.ShapeText(label, style, offset, options, resolved);
            var width = Advance(glyphs);
            widest = Math.Max(widest, width * PixelsPerPoint);
            if (i == shown) { shownGlyphs = glyphs; shownWidth = width; }
        }
        if (look is not null)
            return StyledControls.Build(look, shown < 0 ? "" : selectOptions[shown].Label, style,
                Math.Ceiling(widest - 0.000001) * PointsPerPixel, 1, options, offset);
        var boxWidth = Math.Ceiling(widest - 0.000001) + 2 * SelectBorder + SelectPaddingStart + SelectArrowBox;
        var boxHeight = lineHeight + 2 * (SelectBorder + SelectPaddingY);
        // The arrow sits in the middle of the arrow box (left = right edge inside the border - (16 + 8) / 2) and its
        // top is floor(H / 2) - 2.
        var arrowLeft = boxWidth - SelectBorder - (SelectArrowBox + ArrowWidth) / 2;
        var arrowTop = Math.Floor(boxHeight / 2) - ArrowHeight / 2;
        var path = RoundedRectangle(0.5, 0.5, boxWidth - 1, boxHeight - 1, 2);
        SvgSegment[] chevron =
        [
            SvgSegment.Move(arrowLeft, arrowTop),
            SvgSegment.Line(arrowLeft + ArrowWidth / 2, arrowTop + ArrowHeight),
            SvgSegment.Line(arrowLeft + ArrowWidth, arrowTop),
        ];
        SvgShape[] shapes =
        [
            new SvgShape { Path = path, Transform = SvgMatrix.Identity, Fill = White, SourceOffset = offset },
            new SvgShape { Path = path, Transform = SvgMatrix.Identity, Stroke = FieldBorder, StrokeWidth = 1, MiterLimit = 4, SourceOffset = offset },
            new SvgShape { Path = chevron, Transform = SvgMatrix.Identity, Stroke = style.Color, StrokeWidth = ArrowStroke, MiterLimit = 4, SourceOffset = offset },
        ];
        var textBaseline = (SelectBorder + SelectPaddingY + baseline) * PointsPerPixel;
        var texts = shownGlyphs is not { Count: > 0 } ? null : new[]
        {
            new ControlText(shownGlyphs, shownWidth, (SelectBorder + SelectPaddingStart) * PointsPerPixel, textBaseline)
        };
        return Control(svg, shapes, boxWidth, boxHeight, style, box, offset, texts, textBaseline);
    }

    // Chrome's textarea: cols average characters (LayoutUnit::FromFloatCeil, 1/64px) plus the scrollbar gutter, by
    // rows lines of line-height:normal. The text keeps its spaces and line breaks (white-space:pre-wrap); a line that
    // would wrap, more lines than rows (a scrollbar) and tabs (tab stops) fail rather than print differently.
    private static BlockChild Textarea(HtmlAttributes attributes, string text, TextStyle style, BoxStyle box, int offset,
        PdfOptions options, SvgDocument svg, Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved,
        StyledControls.Look? look)
    {
        if (look is null) CheckUnstyled(box, offset);
        var (font, fontPixels, lineHeight, baseline) = ControlFont(style, options, offset, styled: look is not null);
        var cols = PositiveInteger(attributes.GetValueOrDefault("cols"), DefaultCols, "cols", offset);
        var rows = PositiveInteger(attributes.GetValueOrDefault("rows"), DefaultRows, "rows", offset);
        var columns = Math.Ceiling(cols * AverageCharacterWidth(font, fontPixels, options.ChromePlatform) - 0.000001);
        const double Inset = TextareaBorder + TextareaPadding;
        var boxWidth = 2 * Inset + columns + ScrollbarGutter;
        var boxHeight = 2 * Inset + rows * lineHeight;
        var textStyle = style;
        if (text.Length == 0 && attributes.GetValueOrDefault("placeholder") is { Length: > 0 } hint)
        {
            text = hint;
            textStyle = style with { Color = Placeholder };
        }
        text = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        if (text.Contains('\t', StringComparison.Ordinal))
            throw new FactsPdfException("FPDF1103", "A tab in a textarea advances to Chrome's tab stops, which is not supported yet.", offset);
        if (look is not null)
            return StyledControls.Build(look, text, textStyle, (columns + ScrollbarGutter) * PointsPerPixel, rows, options, offset);
        var lines = text.Split('\n');
        if (lines.Length > rows)
            throw new FactsPdfException("FPDF1302",
                "A textarea with more lines than rows scrolls and shows a scrollbar in Chrome, which is not supported; raise rows.", offset);
        var texts = new List<ControlText>(lines.Length);
        for (var i = 0; i < lines.Length; i++)
        {
            if (lines[i].Length == 0) continue;
            var glyphs = TextLines.ShapeText(lines[i], textStyle, offset, options, resolved);
            var width = Advance(glyphs);
            if (width * PixelsPerPoint > columns + 0.001)
                throw new FactsPdfException("FPDF1302",
                    "A textarea line wider than its cols wraps in Chrome, which is not supported yet; raise cols or break the line.", offset);
            texts.Add(new ControlText(glyphs, width, Inset * PointsPerPixel, (Inset + baseline + i * lineHeight) * PointsPerPixel));
        }
        var path = RoundedRectangle(0.5, 0.5, boxWidth - 1, boxHeight - 1, 2);
        // The resize grip (LayoutScrollbarTheme's resizer): two black 1px diagonals 7px and 3px long, each with a
        // white one 1px further in, at 0.6 alpha, 3px from the bottom-right corner.
        double right = boxWidth - 3, bottom = boxHeight - 3;
        SvgSegment[] dark =
        [
            SvgSegment.Move(right, bottom - 7), SvgSegment.Line(right - 7, bottom),
            SvgSegment.Move(right, bottom - 3), SvgSegment.Line(right - 3, bottom),
        ];
        SvgSegment[] light =
        [
            SvgSegment.Move(right, bottom - 6), SvgSegment.Line(right - 6, bottom),
            SvgSegment.Move(right, bottom - 2), SvgSegment.Line(right - 2, bottom),
        ];
        SvgShape[] shapes =
        [
            new SvgShape { Path = path, Transform = SvgMatrix.Identity, Fill = White, SourceOffset = offset },
            new SvgShape { Path = path, Transform = SvgMatrix.Identity, Stroke = FieldBorder, StrokeWidth = 1, MiterLimit = 4, SourceOffset = offset },
            new SvgShape { Path = dark, Transform = SvgMatrix.Identity, Stroke = new Rgb(0, 0, 0, 0.6), StrokeWidth = 1, MiterLimit = 4, SourceOffset = offset },
            new SvgShape { Path = light, Transform = SvgMatrix.Identity, Stroke = new Rgb(1, 1, 1, 0.6), StrokeWidth = 1, MiterLimit = 4, SourceOffset = offset },
        ];
        // Per CSS 2.1 section 10.8.1, an inline-block with non-visible overflow sits on its bottom margin edge.
        return Control(svg, shapes, boxWidth, boxHeight, style, box, offset, texts.Count == 0 ? null : texts.ToArray(),
            boxHeight * PointsPerPixel);
    }

    // Chrome's meter (NativeThemeBase meter parts as printed in the C18 reference pack): the track, the ring around
    // the inner track and the value bar clipped to the inner track, coloured by HTMLMeterElement::GetGaugeRegion.
    private static ImageNode Meter(HtmlAttributes attributes, TextStyle style, BoxStyle box, int offset, SvgDocument svg)
    {
        CheckUnstyled(box, offset);
        CheckGaugeSize(style, offset, "meter");
        double Number(string attribute, double fallback) => FloatingPoint(attributes.GetValueOrDefault(attribute)) ?? fallback;
        var min = Number("min", 0);
        var max = Math.Max(min, Number("max", 1));
        var value = Math.Clamp(Number("value", 0), min, max);
        var low = Math.Clamp(Number("low", min), min, max);
        var high = Math.Clamp(Number("high", max), low, max);
        var optimum = Math.Clamp(Number("optimum", (min + max) / 2), min, max);
        Rgb color;
        if (optimum < low) color = value <= low ? MeterOptimum : value <= high ? MeterSuboptimum : MeterEvenLessGood;
        else if (high < optimum) color = high <= value ? MeterOptimum : low <= value ? MeterSuboptimum : MeterEvenLessGood;
        else color = low <= value && value <= high ? MeterOptimum : MeterSuboptimum;
        var ratio = max <= min ? 0 : (value - min) / (max - min);
        var outer = RoundedRectangle(0, GaugeBarTop, MeterWidth, GaugeBarHeight, GaugeBarHeight / 2);
        var inner = RoundedRectangle(1, GaugeBarTop + 1, MeterWidth - 2, GaugeBarHeight - 2, GaugeBarHeight / 2 - 1);
        var shapes = new List<SvgShape>(3)
        {
            new() { Path = outer, Transform = SvgMatrix.Identity, Fill = Track, SourceOffset = offset },
            new() { Path = [.. outer, .. inner], Transform = SvgMatrix.Identity, Fill = MeterRing, FillRule = SvgFillRule.EvenOdd, SourceOffset = offset },
        };
        // Chrome snaps the bar's end to whole px; at the measured offsets that is the floor of the exact width.
        var bar = Math.Floor(ratio * (MeterWidth - 2) + 0.000001);
        if (bar > 0)
            shapes.Add(new SvgShape
            {
                Path = Rectangle(1, GaugeBarTop + 1, bar, GaugeBarHeight - 2), Transform = SvgMatrix.Identity, Fill = color,
                SourceOffset = offset, ResolvedClips = [(new SvgClip(inner, SvgFillRule.NonZero, SvgMatrix.Identity), SvgMatrix.Identity)]
            });
        return Control(svg, [.. shapes], MeterWidth, GaugeHeight, style, box, offset, null, GaugeHeight * PointsPerPixel);
    }

    // Chrome's progress bar as printed in the C18 reference pack: the track, the accent value clipped to it and the
    // translucent border; an indeterminate bar prints as its first animation frame.
    private static ImageNode Progress(HtmlAttributes attributes, TextStyle style, BoxStyle box, int offset, SvgDocument svg, FormContext context)
    {
        CheckUnstyled(box, offset);
        CheckGaugeSize(style, offset, "progress");
        context.Accent();
        var max = FloatingPoint(attributes.GetValueOrDefault("max")) is { } given && given > 0 ? given : 1;
        var value = FloatingPoint(attributes.GetValueOrDefault("value"));
        var track = RoundedRectangle(0, GaugeBarTop, ProgressWidth, GaugeBarHeight, GaugeBarHeight / 2);
        var shapes = new List<SvgShape>(3) { new() { Path = track, Transform = SvgMatrix.Identity, Fill = Track, SourceOffset = offset } };
        if (value is { } determinate)
        {
            var bar = Math.Floor(Math.Clamp(determinate, 0, max) / max * ProgressWidth + 0.000001);
            if (bar > 0)
                shapes.Add(new SvgShape
                {
                    Path = Rectangle(0, GaugeBarTop, bar, GaugeBarHeight), Transform = SvgMatrix.Identity, Fill = Accent,
                    SourceOffset = offset, ResolvedClips = [(new SvgClip(track, SvgFillRule.NonZero, SvgMatrix.Identity), SvgMatrix.Identity)]
                });
        }
        else
            shapes.Add(new SvgShape
            {
                Path = RoundedRectangle(4, GaugeBarTop, 32, GaugeBarHeight, GaugeBarHeight / 2), Transform = SvgMatrix.Identity,
                Fill = Accent, SourceOffset = offset
            });
        shapes.Add(new SvgShape
        {
            Path = RoundedRectangle(0.5, GaugeBarTop + 0.5, ProgressWidth - 1, GaugeBarHeight - 1, GaugeBarHeight / 2 - 0.5),
            Transform = SvgMatrix.Identity, Stroke = ProgressBorder, StrokeWidth = 1, MiterLimit = 4, SourceOffset = offset
        });
        return Control(svg, [.. shapes], ProgressWidth, GaugeHeight, style, box, offset, null, GaugeHeight * PointsPerPixel);
    }

    private static void CheckGaugeSize(TextStyle style, int offset, string name)
    {
        if (Math.Abs(style.FontSize - GaugeFontPoints) > 0.0001)
            throw new FactsPdfException("FPDF1201",
                $"A {name} is measured against Chrome at a 16px font size only; at other sizes its bar height is not measured yet.", offset);
    }

    // The vector box of a control: its graphic, sized in CSS px, aligned by the author's (or user-agent) vertical-align.
    private static ImageNode Control(SvgDocument svg, SvgShape[] shapes, double width, double height, TextStyle style, BoxStyle box,
        int offset, ControlText[]? texts, double baseline)
    {
        var commands = 0;
        foreach (var shape in shapes)
        {
            commands += shape.Path.Length + 1;
            foreach (var (clip, _) in shape.ResolvedClips) commands += clip.Path.Length;
        }
        var graphic = svg.Add(new SvgGraphic { ViewBox = (0, 0, width, height), Shapes = shapes, CommandCount = commands });
        var sized = BoxStyle.Initial with
        {
            Width = new CssLength(width * PointsPerPixel), Height = new CssLength(height * PointsPerPixel), InlineAlign = box.InlineAlign
        };
        return new ImageNode(null, style, sized, offset, null, graphic, texts, baseline);
    }

    private static SvgSegment[] Rectangle(double x, double y, double width, double height) =>
    [
        SvgSegment.Move(x, y), SvgSegment.Line(x + width, y), SvgSegment.Line(x + width, y + height),
        SvgSegment.Line(x, y + height), SvgSegment.Close,
    ];

    // The HTML rules for parsing non-negative integers: leading white space, an optional plus sign and digits, with
    // anything after them ignored; -1 when there are no digits (the attribute's default applies).
    private static long NonNegativeInteger(string? value)
    {
        if (value is null) return -1;
        var i = 0;
        while (i < value.Length && value[i] is ' ' or '\t' or '\n' or '\f' or '\r') i++;
        if (i < value.Length && value[i] == '+') i++;
        var start = i;
        long result = 0;
        while (i < value.Length && char.IsAsciiDigit(value[i]) && result < int.MaxValue) result = result * 10 + (value[i++] - '0');
        return i == start ? -1 : result;
    }

    // cols and rows: a valid integer above zero, otherwise the default.
    private static int PositiveInteger(string? value, int fallback, string name, int offset)
    {
        var parsed = NonNegativeInteger(value);
        if (parsed <= 0) return fallback;
        if (parsed > MaxColsOrRows)
            throw new FactsPdfException("FPDF1103", $"A textarea {name} above {MaxColsOrRows} is not supported.", offset);
        return (int)parsed;
    }

    // The HTML rules for parsing floating-point number values: leading white space, then an optional minus sign,
    // digits with an optional fraction and exponent, anything after them ignored; null when there is no number.
    private static double? FloatingPoint(string? value)
    {
        if (value is null) return null;
        var i = 0;
        while (i < value.Length && value[i] is ' ' or '\t' or '\n' or '\f' or '\r') i++;
        var start = i;
        if (i < value.Length && value[i] == '-') i++;
        var digits = i;
        while (i < value.Length && char.IsAsciiDigit(value[i])) i++;
        var integer = i > digits;
        if (i + 1 < value.Length && value[i] == '.' && char.IsAsciiDigit(value[i + 1]))
        {
            i++;
            while (i < value.Length && char.IsAsciiDigit(value[i])) i++;
        }
        else if (!integer) return null;
        if (i < value.Length && value[i] is 'e' or 'E')
        {
            var exponent = i + 1;
            if (exponent < value.Length && value[exponent] is '+' or '-') exponent++;
            if (exponent < value.Length && char.IsAsciiDigit(value[exponent]))
            {
                i = exponent;
                while (i < value.Length && char.IsAsciiDigit(value[i])) i++;
            }
        }
        var number = double.Parse(value.AsSpan(start, i - start), System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture);
        return double.IsFinite(number) ? number : null;
    }

    /// <summary>Whether a control's computed box leaves its native drawing alone (vertical-align only places it).</summary>
    internal static bool Unstyled(BoxStyle box, bool allowBackground)
    {
        var unstyled = BoxStyle.Initial with { InlineAlign = box.InlineAlign, MarkerKind = box.MarkerKind, MarkerString = box.MarkerString,
            MarkerInside = box.MarkerInside, Quotes = box.Quotes, BorderBoxSizing = box.BorderBoxSizing };
        if (allowBackground && box.BackgroundClip == BackgroundClip.BorderBox && !box.BackgroundUsesCurrentColor)
            unstyled.BackgroundColor = box.BackgroundColor;
        return box == unstyled;
    }

    private static void CheckUnstyled(BoxStyle box, int offset, bool allowBackground = false)
    {
        if (!Unstyled(box, allowBackground))
            throw new FactsPdfException("FPDF1201",
                "Author sizing, spacing, borders, backgrounds and display on a meter or progress bar replace its native look, which is not supported yet; only vertical-align is.", offset);
    }

    // Chrome's author-styled text field: a flat author background with a 2px beveled inset border
    // (top and left #212121, bottom and right #cacaca). The geometry is Chrome's printed path data.
    private static SvgShape[] StyledTextFieldShapes(double width, double height, Rgb fill, int offset, bool disabled = false)
    {
        var dark = disabled ? new Rgb(33 / 255d, 33 / 255d, 33 / 255d, 0.302) : StyledBorderDark;
        var light = disabled ? new Rgb(202 / 255d, 202 / 255d, 202 / 255d, 0.302) : StyledBorderLight;
        return
        [
            new SvgShape { Path = Rectangle(0, 0, width, height), Transform = SvgMatrix.Identity, Fill = fill, SourceOffset = offset },
            new SvgShape { Path = Rectangle(0, 0, width, 2), Transform = SvgMatrix.Identity, Fill = dark, SourceOffset = offset },
            new SvgShape { Path = Rectangle(0, height - 2, width, 2), Transform = SvgMatrix.Identity, Fill = light, SourceOffset = offset },
            new SvgShape
            {
                Path = [SvgSegment.Move(width - 2, 2), SvgSegment.Line(width - 2, height), SvgSegment.Line(width, height),
                    SvgSegment.Line(width, 0), SvgSegment.Close],
                Transform = SvgMatrix.Identity, Fill = light, SourceOffset = offset
            },
            new SvgShape
            {
                Path = [SvgSegment.Move(0, 0), SvgSegment.Line(0, height), SvgSegment.Line(2, height - 2),
                    SvgSegment.Line(2, 0), SvgSegment.Close],
                Transform = SvgMatrix.Identity, Fill = dark, SourceOffset = offset
            },
        ];
    }

    // A checkbox or radio button: Chrome's 13px native part (NativeThemeBase::PaintCheckbox and PaintRadio) inside
    // the user-agent margins, which the box carries so that the line height and vertical-align see the margin box.
    // Its baseline is the bottom of the part (the border box), so the checkbox's 3px bottom margin hangs below it.
    private static ImageNode Checkable(bool radio, HtmlAttributes attributes, TextStyle style, BoxStyle box, int offset,
        SvgDocument svg, FormContext context, StyledControls.Part part)
    {
        if (attributes.ContainsKey("disabled"))
            throw new FactsPdfException("FPDF1103", "A disabled checkbox or radio is not supported yet.", offset);
        var on = attributes.ContainsKey("checked");
        if (on) context.Checked(radio, attributes, offset);
        // The part is a square as large as the box's shorter side, in its middle.
        var size = Math.Min(part.Width, part.Height);
        if (size <= 1) throw new FactsPdfException("FPDF1201", "A checkbox or radio button smaller than its border is not supported.", offset);
        double left = part.Left + (part.Width - size) / 2, top = part.Top + (part.Height - size) / 2;
        double width = part.Left + part.Width + part.Right, height = part.Top + part.Height + part.Bottom;
        var radius = radio ? size / 2 : 2;
        var shapes = new List<SvgShape>(3);
        // The background is inset 0.2px so the antialiased border hides its edge; the border's centre line is
        // inset half its 1px width.
        var background = RoundedRectangle(left + 0.2, top + 0.2, size - 0.4, size - 0.4, radius);
        shapes.Add(new SvgShape { Path = background, Transform = SvgMatrix.Identity, Fill = on && !radio ? Accent : White, SourceOffset = offset });
        if (!on || radio)
            shapes.Add(new SvgShape
            {
                Path = RoundedRectangle(left + 0.5, top + 0.5, size - 1, size - 1, radius), Transform = SvgMatrix.Identity,
                Stroke = on ? Accent : PartBorder, StrokeWidth = 1, MiterLimit = 4, SourceOffset = offset
            });
        if (on && radio)
        {
            var inset = size * 0.2;
            shapes.Add(new SvgShape
            {
                Path = RoundedRectangle(left + inset, top + inset, size - 2 * inset, size - 2 * inset, radius),
                Transform = SvgMatrix.Identity, Fill = Accent, SourceOffset = offset
            });
        }
        else if (on)
        {
            // The check mark: from (0.2, 0.5) of the part down by (0.2, 0.2), then up to (0.8, 0.2); butt caps and
            // miter joins (Skia's defaults).
            SvgSegment[] check =
            [
                SvgSegment.Move(left + size * 0.2, top + size * 0.5),
                SvgSegment.Line(left + size * 0.4, top + size * 0.7),
                SvgSegment.Line(left + size * 0.8, top + size * 0.2),
            ];
            shapes.Add(new SvgShape
            {
                Path = check, Transform = SvgMatrix.Identity, Stroke = White, StrokeWidth = size * 0.16, MiterLimit = 4,
                SourceOffset = offset
            });
        }
        var commands = 0;
        foreach (var shape in shapes) commands += shape.Path.Length + 1;
        var graphic = svg.Add(new SvgGraphic { ViewBox = (0, 0, width, height), Shapes = [.. shapes], CommandCount = commands });
        var sized = BoxStyle.Initial with
        {
            Width = new CssLength(width * PointsPerPixel), Height = new CssLength(height * PointsPerPixel), InlineAlign = box.InlineAlign, Flex = part.Flex
        };
        return new ImageNode(null, style, sized, offset, null, graphic, null, (part.Top + part.Height) * PointsPerPixel);
    }

    // Blink's text-control character width: OS/2 xAvgCharWidth scaled to fontPixels, falling back to 0.6em when
    // the font has no OS/2 average width. Chrome on Windows takes the advance of x in whole px instead.
    private static double AverageCharacterWidth(PdfFont font, double fontPixels, ChromePlatform platform)
    {
        if (platform == ChromePlatform.Windows && font.GlyphFor('x') is var x and not 0)
            return Math.Round(font.Width1000(x) / 1000 * fontPixels, MidpointRounding.AwayFromZero);
        return font.AverageCharWidth1000 > 0
            ? font.AverageCharWidth1000 / 1000 * fontPixels : 0.6 * fontPixels;
    }

    // A rounded rectangle as four lines and four corner curves, clockwise from the left edge's top end.
    // A radius larger than half the shorter side is clamped to it (Skia's rounded rectangles), so a radius of
    // half the size or more draws a circle.
    private static SvgSegment[] RoundedRectangle(double x, double y, double width, double height, double radius)
    {
        const double Kappa = 0.5522847498;
        radius = Math.Min(radius, Math.Min(width, height) / 2);
        var k = radius * Kappa;
        double right = x + width, bottom = y + height;
        return
        [
            SvgSegment.Move(x, y + radius),
            SvgSegment.Cubic(x, y + radius - k, x + radius - k, y, x + radius, y),
            SvgSegment.Line(right - radius, y),
            SvgSegment.Cubic(right - radius + k, y, right, y + radius - k, right, y + radius),
            SvgSegment.Line(right, bottom - radius),
            SvgSegment.Cubic(right, bottom - radius + k, right - radius + k, bottom, right - radius, bottom),
            SvgSegment.Line(x + radius, bottom),
            SvgSegment.Cubic(x + radius - k, bottom, x, bottom - radius + k, x, bottom - radius),
            SvgSegment.Close,
        ];
    }
}

/// <summary>
/// What a form control needs from the rest of the document: the stylesheets (whether the page prints on the
/// dark scheme, where an <c>appearance</c> or <c>accent-color</c> declaration that could reach a control was
/// written), the ancestor path (for a disabled fieldset) and the radio groups already checked.
/// </summary>
internal sealed class FormContext(IReadOnlyList<CssElement> path, CssStylesheets sheets)
{
    private HashSet<string>? checkedRadios;

    /// <summary>Fails a control that Chrome would not paint with its light, enabled native look.</summary>
    internal void Check(int offset)
    {
        if (sheets.Dark)
            throw new FactsPdfException("FPDF1201",
                "A form control on a page with a dark color-scheme is painted in Chrome's dark control colours, which is not supported.", offset);
        if (sheets.AppearanceOffset >= 0)
            throw new FactsPdfException("FPDF1201",
                "appearance:base, or var() in appearance, is not supported on a form control; use appearance:none or leave it at auto.",
                sheets.AppearanceOffset);
        // The control itself is the last entry of the path.
        for (var i = 0; i < path.Count - 1; i++)
            if (path[i].Name == "fieldset" && path[i].Attributes.ContainsKey("disabled"))
                throw new FactsPdfException("FPDF1103",
                    "A form control inside a disabled fieldset is painted disabled, which is not supported.", offset);
    }

    /// <summary>Fails a progress bar on a page with an accent-color declaration, which recolours its value.</summary>
    internal void Accent()
    {
        if (sheets.AccentColorOffset >= 0)
            throw new FactsPdfException("FPDF1201",
                "accent-color recolours a progress bar's value, which is not supported; leave it at auto.", sheets.AccentColorOffset);
    }

    /// <summary>Checks a checked checkbox or radio button: accent-color recolours it, and of two checked radio
    /// buttons with one name the parser leaves only the later one checked.</summary>
    internal void Checked(bool radio, HtmlAttributes attributes, int offset)
    {
        if (sheets.AccentColorOffset >= 0)
            throw new FactsPdfException("FPDF1201",
                "accent-color recolours a checked checkbox or radio button, which is not supported; leave it at auto.", sheets.AccentColorOffset);
        if (!radio || attributes.GetValueOrDefault("name") is not { Length: > 0 } group) return;
        checkedRadios ??= new(StringComparer.OrdinalIgnoreCase);
        if (!checkedRadios.Add(group))
            throw new FactsPdfException("FPDF1103",
                $"Two checked radio buttons share the name '{group}': a browser unchecks the earlier one, which is not supported.", offset);
    }
}
