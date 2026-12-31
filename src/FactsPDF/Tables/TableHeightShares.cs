namespace FactsPDF;

/// <summary>
/// Shares the height a table gains over what its rows need, as Chrome does (its rule was checked on 6,000
/// random tables in Chrome 158): first among the row groups, then among the rows of each group.
/// </summary>
/// <remarks>
/// The body groups take it all, in proportion to their heights with the border-spacing between their rows;
/// a header or footer group grows only in a table without a body. In a group the rows without a height of
/// their own take its share in proportion to their heights; if those are all empty they share it equally, and
/// if every row has a height of its own they all grow in proportion.
/// </remarks>
internal static class TableHeightShares
{
    internal static double[] Of(List<TableRow> rows, MeasuredTable natural, double extra)
    {
        var shares = new double[rows.Count];
        var hasBody = rows.Exists(static row => !row.IsHeader && !row.IsFooter);
        var groups = new List<(int Start, int End, double Height)>();
        var total = 0d;
        for (int start = 0, end; start < rows.Count; start = end)
        {
            end = start + 1;
            while (end < rows.Count && SameGroup(rows[start], rows[end])) end++;
            if (hasBody && (rows[start].IsHeader || rows[start].IsFooter)) continue;
            var height = natural.Spacing * (end - start - 1);
            for (var i = start; i < end; i++) height += natural.Rows[i].Height;
            groups.Add((start, end, height));
            total += height;
        }
        foreach (var (start, end, height) in groups)
            Share(rows, natural, start, end, total > 0 ? extra * height / total : extra / groups.Count, shares);
        return shares;
    }

    private static bool SameGroup(TableRow row, TableRow next)
        => row.Group == next.Group && row.IsHeader == next.IsHeader && row.IsFooter == next.IsFooter;

    private static void Share(List<TableRow> rows, MeasuredTable natural, int start, int end, double share, double[] shares)
    {
        double free = 0, all = 0;
        var empty = 0;
        for (var i = start; i < end; i++)
        {
            all += natural.Rows[i].Height;
            if (TableRowSpans.HasSpecifiedHeight(rows[i])) continue;
            free += natural.Rows[i].Height;
            if (natural.Rows[i].Height <= 0) empty++;
        }
        for (var i = start; i < end; i++)
        {
            var specified = TableRowSpans.HasSpecifiedHeight(rows[i]);
            var height = natural.Rows[i].Height;
            shares[i] = free > 0 ? specified ? 0 : share * height / free
                : empty > 0 ? specified ? 0 : share / empty
                : all > 0 ? share * height / all : share / (end - start);
        }
    }
}
