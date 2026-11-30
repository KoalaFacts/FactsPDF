using System.Globalization;

namespace FactsPDF;

/// <summary>
/// The flexbox values the report renderer lays out: every flex-direction and flex-wrap value, the
/// container's justify-content, align-items, align-content and gaps, and the flex item properties.
/// Multi-keyword alignment values (first and last baseline, safe and unsafe positions) arrive as
/// one space-joined value. Every other value fails with FPDF1202 instead of being approximated.
/// </summary>
internal static class CssFlexValues
{
    internal static bool IsFlexOrGridProperty(CssProperty property) =>
        property is >= CssProperty.FlexDirection and <= CssProperty.Order
            or >= CssProperty.GridTemplateColumns and <= CssProperty.ColumnFill;

    // Validates one keyword or number of a flex longhand, as written (CSS-wide keywords excluded).
    internal static void Validate(string name, string value, int offset)
    {
        switch (name)
        {
            case "flex-direction": _ = Direction(value, offset); break;
            case "flex-wrap": _ = Wrap(value, offset); break;
            case "align-content": _ = Lines(value, offset); break;
            case "justify-content": _ = Justify(value, offset); break;
            case "align-items": _ = Align(value, offset, self: false); break;
            case "align-self": _ = Align(value, offset, self: true); break;
            case "flex-grow" or "flex-shrink": _ = Factor(value, offset); break;
            case "flex-basis": _ = Basis(value, offset, null, null); break;
            case "column-gap" or "row-gap": _ = Gap(value, offset, null, null); break;
            case "order": _ = Order(value, offset); break;
            case "grid-template-columns" or "grid-template-rows": _ = CssGridValues.Template(value, offset, name); break;
            case "grid-template-areas": _ = CssGridValues.Areas(value, offset); break;
            case "grid-auto-rows" or "grid-auto-columns": _ = CssGridValues.AutoTracks(value, offset, name); break;
            case "grid-auto-flow": _ = CssGridValues.AutoFlow(value, offset); break;
            case "grid-row-start" or "grid-row-end" or "grid-column-start" or "grid-column-end": _ = CssGridValues.Line(value, offset); break;
            case "justify-items": _ = CssGridValues.Justify(value, offset, self: false); break;
            case "justify-self": _ = CssGridValues.Justify(value, offset, self: true); break;
            default: throw new InvalidOperationException("Not a flex longhand.");
        }
    }

    internal static FlexFlowDirection Direction(string value, int offset) => value switch
    {
        "row" => FlexFlowDirection.Row,
        "row-reverse" => FlexFlowDirection.RowReverse,
        "column" => FlexFlowDirection.Column,
        "column-reverse" => FlexFlowDirection.ColumnReverse,
        _ => throw new FactsPdfException("FPDF1202", "flex-direction supports row, row-reverse, column and column-reverse.", offset)
    };

    internal static FlexWrapMode Wrap(string value, int offset) => value switch
    {
        "nowrap" => FlexWrapMode.NoWrap,
        "wrap" => FlexWrapMode.Wrap,
        "wrap-reverse" => FlexWrapMode.WrapReverse,
        _ => throw new FactsPdfException("FPDF1202", "flex-wrap supports nowrap, wrap and wrap-reverse.", offset)
    };

    // safe and unsafe change nothing laid out for align-content: lines that overflow a fixed-height
    // container fail (FPDF1302) instead of being placed. Baseline content alignment is not implemented.
    internal static FlexLineAlign Lines(string value, int offset) => StripOverflow(value, out _) switch
    {
        "normal" or "stretch" when !value.Contains(' ', StringComparison.Ordinal) => FlexLineAlign.Stretch,
        "flex-start" => FlexLineAlign.FlexStart,
        "flex-end" => FlexLineAlign.FlexEnd,
        "start" => FlexLineAlign.Start,
        "end" => FlexLineAlign.End,
        "center" => FlexLineAlign.Center,
        "space-between" when !value.Contains(' ', StringComparison.Ordinal) => FlexLineAlign.SpaceBetween,
        "space-around" when !value.Contains(' ', StringComparison.Ordinal) => FlexLineAlign.SpaceAround,
        "space-evenly" when !value.Contains(' ', StringComparison.Ordinal) => FlexLineAlign.SpaceEvenly,
        _ => throw new FactsPdfException("FPDF1202",
            "align-content supports normal, stretch, flex-start, start, flex-end, end, center, space-between, space-around and space-evenly, with an optional safe or unsafe before a position; baseline values are not supported.", offset)
    };

    // Strips a leading safe or unsafe overflow keyword; the remainder is one position keyword.
    private static string StripOverflow(string value, out bool safe)
    {
        safe = value.StartsWith("safe ", StringComparison.Ordinal);
        if (safe) return value[5..];
        return value.StartsWith("unsafe ", StringComparison.Ordinal) ? value[7..] : value;
    }

    internal static FlexJustify Justify(string value, int offset)
    {
        var position = StripOverflow(value, out _);
        var prefixed = !ReferenceEquals(position, value);
        return position switch
        {
            // normal and stretch behave as flex-start in a flex container and stretch auto grid tracks.
            "normal" or "stretch" when !prefixed => FlexJustify.Normal,
            "flex-start" => FlexJustify.FlexStart,
            "start" => FlexJustify.Start,
            "left" => FlexJustify.Left,
            "flex-end" => FlexJustify.FlexEnd,
            "end" => FlexJustify.End,
            "right" => FlexJustify.Right,
            "center" => FlexJustify.Center,
            "space-between" when !prefixed => FlexJustify.SpaceBetween,
            "space-around" when !prefixed => FlexJustify.SpaceAround,
            "space-evenly" when !prefixed => FlexJustify.SpaceEvenly,
            _ => throw new FactsPdfException("FPDF1202",
                "justify-content supports normal, flex-start, start, left, flex-end, end, right, center, stretch, space-between, space-around and space-evenly, with an optional safe or unsafe before a position.", offset)
        };
    }

    // null is align-self:auto. anchor-center behaves as center on a box that is not absolutely
    // positioned, and self-start and self-end are start and end for a left-to-right horizontal item.
    internal static FlexAlign? Align(string value, int offset, bool self)
    {
        var position = StripOverflow(value, out var safe);
        var prefixed = !ReferenceEquals(position, value);
        return position switch
        {
            "auto" when self && !prefixed => null,
            "normal" or "stretch" when !prefixed => FlexAlign.Stretch,
            "baseline" or "first baseline" when !prefixed => FlexAlign.Baseline,
            "last baseline" when !prefixed => FlexAlign.LastBaseline,
            "anchor-center" when !prefixed => FlexAlign.Center,
            "start" or "self-start" => FlexAlign.Start,
            "end" or "self-end" => safe ? FlexAlign.SafeEnd : FlexAlign.End,
            "flex-start" => safe ? FlexAlign.SafeFlexStart : FlexAlign.FlexStart,
            "flex-end" => safe ? FlexAlign.SafeFlexEnd : FlexAlign.FlexEnd,
            "center" => safe ? FlexAlign.SafeCenter : FlexAlign.Center,
            _ => throw new FactsPdfException("FPDF1202", (self ? "align-self supports auto, " : "align-items supports ")
                + "normal, stretch, baseline, first baseline, last baseline, anchor-center and flex-start, start, self-start, flex-end, end, self-end or center with an optional safe or unsafe.", offset)
        };
    }

    internal static double Factor(string value, int offset)
    {
        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var factor)
            || !double.IsFinite(factor) || factor < 0 || factor > 1_000_000)
            throw new FactsPdfException("FPDF1202",
                "flex-grow and flex-shrink require a nonnegative number.", offset);
        return factor;
    }

    // (null, false) is auto, (null, true) is content.
    internal static (CssLength? Basis, bool Content) Basis(string value, int offset, double? rootFontSize, double? elementFontSize)
    {
        if (value == "auto") return (null, false);
        if (value == "content") return (null, true);
        return (CssBoxValues.Length(value, offset, rootFontSize, allowRem: true,
            elementFontSize: elementFontSize, allowEm: true), false);
    }

    // null is normal.
    internal static CssLength? Gap(string value, int offset, double? rootFontSize, double? elementFontSize)
        => value == "normal" ? null : CssBoxValues.Length(value, offset, rootFontSize, allowRem: true,
            elementFontSize: elementFontSize, allowEm: true);

    internal static int Order(string value, int offset)
    {
        if (!int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var order)
            || order is < -1_000_000 or > 1_000_000)
            throw new FactsPdfException("FPDF1202", "order requires an integer from -1000000 to 1000000.", offset);
        return order;
    }

    // Assigns one computed flex declaration into current, the caller's private box copy.
    internal static void Apply(BoxStyle current, BoxStyle parent, CssDeclaration declaration,
        double rootFontSize, double elementFontSize)
    {
        var value = declaration.Value;
        var wide = value is "inherit" or "initial" or "unset";
        var from = (value == "inherit" ? parent : BoxStyle.Initial).Flex;
        var flex = current.Flex with { };
        switch (declaration.Property)
        {
            case CssProperty.FlexDirection:
                flex.Direction = wide ? from.Direction : Direction(value, declaration.Offset); break;
            case CssProperty.FlexWrap:
                flex.Wrap = wide ? from.Wrap : Wrap(value, declaration.Offset); break;
            case CssProperty.AlignContent:
                flex.AlignContent = wide ? from.AlignContent : Lines(value, declaration.Offset); break;
            case CssProperty.JustifyContent:
                flex.JustifyContent = wide ? from.JustifyContent : Justify(value, declaration.Offset);
                flex.JustifySafe = wide ? from.JustifySafe : value.StartsWith("safe ", StringComparison.Ordinal);
                break;
            case CssProperty.AlignItems:
                flex.AlignItems = wide ? from.AlignItems : Align(value, declaration.Offset, self: false)!.Value; break;
            case CssProperty.AlignSelf:
                flex.AlignSelf = wide ? from.AlignSelf : Align(value, declaration.Offset, self: true); break;
            case CssProperty.FlexGrow:
                flex.Grow = wide ? from.Grow : Factor(value, declaration.Offset); break;
            case CssProperty.FlexShrink:
                flex.Shrink = wide ? from.Shrink : Factor(value, declaration.Offset); break;
            case CssProperty.FlexBasis:
                (flex.Basis, flex.BasisContent) = wide ? (from.Basis, from.BasisContent)
                    : Basis(value, declaration.Offset, rootFontSize, elementFontSize);
                break;
            case CssProperty.ColumnGap:
                flex.ColumnGap = wide ? from.ColumnGap : Gap(value, declaration.Offset, rootFontSize, elementFontSize); break;
            case CssProperty.RowGap:
                flex.RowGap = wide ? from.RowGap : Gap(value, declaration.Offset, rootFontSize, elementFontSize); break;
            case CssProperty.Order:
                flex.Order = wide ? from.Order : Order(value, declaration.Offset); break;
            case CssProperty.GridTemplateColumns:
                flex.GridColumns = wide ? from.GridColumns
                    : CssGridValues.Template(value, declaration.Offset, "grid-template-columns", rootFontSize, elementFontSize);
                break;
            case CssProperty.GridTemplateRows:
                flex.GridRows = wide ? from.GridRows
                    : CssGridValues.Template(value, declaration.Offset, "grid-template-rows", rootFontSize, elementFontSize);
                break;
            case CssProperty.GridTemplateAreas:
                flex.GridAreas = wide ? from.GridAreas : CssGridValues.Areas(value, declaration.Offset);
                break;
            case CssProperty.GridAutoColumns:
                flex.GridAutoColumns = wide ? from.GridAutoColumns
                    : CssGridValues.AutoTracks(value, declaration.Offset, "grid-auto-columns", rootFontSize, elementFontSize);
                break;
            case CssProperty.GridAutoRows:
                flex.GridAutoRows = wide ? from.GridAutoRows
                    : CssGridValues.AutoTracks(value, declaration.Offset, "grid-auto-rows", rootFontSize, elementFontSize);
                break;
            case CssProperty.GridAutoFlow:
                (flex.GridFlowColumn, flex.GridFlowDense) = wide ? (from.GridFlowColumn, from.GridFlowDense)
                    : CssGridValues.AutoFlow(value, declaration.Offset);
                break;
            case >= CssProperty.ColumnCount and <= CssProperty.ColumnFill:
                CssMultiColumnValues.Apply(flex, from, declaration, wide, rootFontSize, elementFontSize);
                break;
            case CssProperty.GridRowStart:
                flex.RowStart = wide ? from.RowStart : CssGridValues.Line(value, declaration.Offset); break;
            case CssProperty.GridRowEnd:
                flex.RowEnd = wide ? from.RowEnd : CssGridValues.Line(value, declaration.Offset); break;
            case CssProperty.GridColumnStart:
                flex.ColumnStart = wide ? from.ColumnStart : CssGridValues.Line(value, declaration.Offset); break;
            case CssProperty.GridColumnEnd:
                flex.ColumnEnd = wide ? from.ColumnEnd : CssGridValues.Line(value, declaration.Offset); break;
            case CssProperty.JustifyItems:
                flex.JustifyItems = wide ? from.JustifyItems : CssGridValues.Justify(value, declaration.Offset, self: false)!.Value;
                break;
            case CssProperty.JustifySelf:
                flex.JustifySelf = wide ? from.JustifySelf : CssGridValues.Justify(value, declaration.Offset, self: true);
                break;
            default: throw new InvalidOperationException("Expected a flex property.");
        }
        if (flex != current.Flex) current.Flex = flex;
    }
}
