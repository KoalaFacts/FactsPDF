namespace FactsPDF;

/// <summary>
/// The rendered legend of a fieldset: its first legend child. Chrome takes it out of the fieldset's content
/// and lays it across the top border: the legend is as wide as its content, stands at the start of the
/// fieldset's content box, the border box of the fieldset starts at the legend's middle (the top border is
/// centred on the legend), the border is not painted behind the legend, and the content follows below the
/// legend's bottom margin and the fieldset's top padding. The legend's top margin does nothing.
/// </summary>
/// <remarks>
/// The reader turns such a fieldset into a column of two boxes: the legend, and a body that carries the
/// fieldset's border, padding, background and other content. <see cref="FlexLayout"/> lays both out as the
/// items of a column and then moves the body up under the legend (FlexLayout.PlaceLegend).
/// </remarks>
internal static class FieldsetLegend
{
    /// <summary>
    /// Replaces the fieldset <paramref name="children"/> ends with (its own children follow from
    /// <paramref name="start"/>) by the column of its legend and body. Returns false, changing nothing,
    /// when the fieldset has no legend child.
    /// </summary>
    internal static bool Split(BlockNode fieldset, List<BlockChild> children, int start)
    {
        var at = -1;
        for (var i = start; i < children.Count && at < 0; i++)
            if (children[i] is BlockNode { Name: "legend" }) at = i;
        if (at < 0) return false;
        var legend = (BlockNode)children[at];
        var box = fieldset.BoxStyle;
        var own = legend.BoxStyle;
        if (box.HasItems || box.Flex.IsMultiColumn || box.Width is not null || box.MinWidth is not null || box.MaxWidth is not null
            || box.Float != BoxFloat.None || box.RelativePosition || box.ClipsX || box.ClipsY
            || box.PaddingLeft.IsPercent || box.PaddingRight.IsPercent || box.PaddingTop.IsPercent || box.PaddingBottom.IsPercent)
            throw new FactsPdfException("FPDF1201",
                "A fieldset with a legend supports margins, lengths of padding, borders and a background; not a width, a float, position, overflow, columns, percentage padding, or a flex or grid display.",
                fieldset.SourceOffset);
        if (own.HasItems || own.Float != BoxFloat.None || own.RelativePosition || own.MarginBottom.IsPercent || own.MarginBottom.Value < 0
            || own.Height is not null || own.MinHeight is not null || own.MaxHeight is not null)
            throw new FactsPdfException("FPDF1201",
                "The legend of a fieldset supports text, a width, margins (no negative or percentage bottom margin), padding, borders and a background; not a height, a float, position, or a flex or grid display.",
                legend.SourceOffset);
        // The dashes of a border cut by the legend are drawn thinner than Chrome's where they fall between pixels.
        if (box.BorderTop.EffectiveWidth > 0 && box.BorderTop.Pattern is BorderPattern.Dashed or BorderPattern.Dotted)
            throw new FactsPdfException("FPDF1201",
                "A dashed or dotted top border on a fieldset with a legend is not supported.", fieldset.SourceOffset);
        var left = box.BorderLeft.EffectiveWidth + box.PaddingLeft.Value;
        var right = box.BorderRight.EffectiveWidth + box.PaddingRight.Value;

        // The legend keeps its own width or takes that of its content, between the edges of the content box.
        var first = new BlockNode(legend.Name, legend.Style, own with
        {
            MarginTop = default, MarginBottom = default,
            Flex = own.Flex with { AlignSelf = FlexAlign.FlexStart },
        }, legend.SourceOffset);
        foreach (var child in legend.Children) first.Add(child);

        // The body has the borders and the padding, so what refers to the fieldset's padding box refers to it.
        var bodyBox = box with
        {
            MarginTop = default, MarginBottom = default, MarginLeft = default, MarginRight = default,
            MarginLeftAuto = false, MarginRightAuto = false,
            BreakBefore = false, BreakAfter = false, AvoidBreakBefore = false, AvoidBreakAfter = false, PageName = null,
            Clear = BoxClear.None, Flex = FlexStyle.Initial,
        };
        var body = fieldset is ContainingBlock host
            ? new ContainingBlock("div", fieldset.Style, bodyBox, fieldset.SourceOffset) { Absolutes = host.Absolutes, Layers = host.Layers }
            : new BlockNode("div", fieldset.Style, bodyBox, fieldset.SourceOffset);
        for (var i = start; i < children.Count; i++)
            if (i != at) body.Add(children[i]);
        children.RemoveRange(start, children.Count - start);

        var column = new BlockNode("div", fieldset.Style, BoxStyle.Initial with
        {
            MarginTop = box.MarginTop, MarginBottom = box.MarginBottom, MarginLeft = box.MarginLeft, MarginRight = box.MarginRight,
            PaddingLeft = new CssLength(left), PaddingRight = new CssLength(right),
            BreakBefore = box.BreakBefore, BreakAfter = box.BreakAfter, AvoidBreakBefore = box.AvoidBreakBefore,
            AvoidBreakAfter = box.AvoidBreakAfter, AvoidBreakInside = box.AvoidBreakInside, PageName = box.PageName, Clear = box.Clear,
            // As a flex or grid item the column is the fieldset: it keeps how the fieldset grows and where it lies.
            Flex = box.Flex with
            {
                Display = BoxDisplay.Flex, Direction = FlexFlowDirection.Column, LegendFirst = true,
                // The legend's bottom margin lies between the legend and the content.
                RowGap = own.MarginBottom.Value > 0 ? own.MarginBottom : null,
            },
        }, fieldset.SourceOffset);
        column.Add(first);
        column.Add(body);
        children[start - 1] = column;
        return true;
    }
}
