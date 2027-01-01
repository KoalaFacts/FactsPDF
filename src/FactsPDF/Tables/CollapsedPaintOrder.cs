namespace FactsPDF;

/// <summary>
/// The paint order of a border-collapse table on one page, as in Chrome: the cells and the blocks in them,
/// then the grid lines, then the flex and grid items in the cells (images and text follow all boxes anyway).
/// It shows where the content of a cell overflows onto the lines around it.
/// </summary>
internal static class CollapsedPaintOrder
{
    /// <summary>Orders the boxes the table placed on the page from <paramref name="start"/> on, among their own order numbers.</summary>
    internal static void Apply(List<PaintedBox> boxes, int start, TableNode table)
    {
        bool lines = false, content = false;
        for (var i = start; i < boxes.Count; i++)
        {
            lines |= boxes[i].IsGridLine;
            content |= boxes[i].InCell;
        }
        // Without content the order is right as it is. A positioned box paints above the lines with
        // everything in it, which the boxes do not tell apart: then the order stays too.
        if (!lines || !content || table.IgnoresPositions || FlexLayout.HasPositioned(table)) return;
        var placed = boxes.GetRange(start, boxes.Count - start);
        var next = 0;
        // OrderBy is stable, so each group keeps its own order.
        foreach (var index in Enumerable.Range(0, placed.Count).OrderBy(index => placed[index].IsGridLine ? 1 : placed[index].InItem ? 2 : 0))
            boxes[start + index] = placed[index] with { Order = placed[next++].Order };
    }
}
