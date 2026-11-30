namespace FactsPDF;

/// <summary>Choose a whole-row fragment, never a header without a body row.</summary>
/// <remarks>
/// A fragment holds the repeated header rows, body rows from the cursor, then the repeated footer rows
/// (<see cref="MeasuredTable.FooterRows"/>) and, on the last fragment, the table's bottom spacing,
/// padding and border and a caption-side:bottom caption. Every row is preceded by the vertical
/// border-spacing, except the first row of a continuation fragment, which starts at the fragment's
/// top edge as in Chrome (chrome-ref c12 spacing-long, long-thead-tfoot).
/// </remarks>
internal static class TablePagination
{
    internal readonly record struct Fragment(int EndRow, double Height);

    // The spacing above a row: dropped only when nothing precedes it on a continuation fragment.
    private static double Lead(MeasuredTable table, bool placed) => placed ? table.Spacing : 0;

    // The trailing decoration of the last fragment: the bottom spacing, padding and border, and a
    // bottom caption.
    private static double Terminal(MeasuredTable table) => table.Bottom + table.CaptionBelowHeight;

    internal static Fragment Fit(MeasuredTable table, int startRow, double available,
        bool first, CancellationToken cancellation)
    {
        var height = (first ? table.Top : 0) + table.HeaderHeight(first);
        // The first fragment starts below the table's top edge; a continuation below its header.
        var placed = first || table.HeaderRows > 0;
        var footer = table.FooterHeight;
        var bodyEnd = table.BodyEnd;
        var end = startRow;
        while (end < bodyEnd)
        {
            cancellation.ThrowIfCancellationRequested();
            // A forced break before a row ends the fragment once a row is placed in it.
            if (end > startRow && table.Rows[end].BreakBefore) break;
            // Leading zero-height rows travel with the next occupied row;
            // trailing ones travel with the preceding row. Neither can create
            // an orphan header or detach bottom decoration from the last row.
            var groupEnd = end;
            var next = height;
            do
            {
                cancellation.ThrowIfCancellationRequested();
                next += Lead(table, placed || groupEnd > end) + table.Rows[groupEnd++].Height;
            } while (groupEnd < bodyEnd && table.Rows[groupEnd - 1].Height == 0);
            while (groupEnd < bodyEnd && table.Rows[groupEnd].Height == 0)
            {
                cancellation.ThrowIfCancellationRequested();
                next += table.Spacing;
                groupEnd++;
            }
            var trailing = footer + (groupEnd == bodyEnd ? Terminal(table) : 0);
            if (next + trailing > available + 0.000001)
            {
                if (groupEnd == bodyEnd) CheckCaptionBelow(table, next + footer + table.Bottom, available);
                break;
            }
            var forcedAfter = BreaksAfter(table, end, groupEnd);
            height = next;
            end = groupEnd;
            placed = true;
            if (forcedAfter && end < bodyEnd) break;
        }
        height += footer;
        if (end == bodyEnd) height += Terminal(table);
        return new(end, height);
    }

    // Chrome may break between a table and its bottom caption; FactsPDF keeps the caption with the
    // table's last fragment, so a last fragment that fits only without its caption fails instead.
    private static void CheckCaptionBelow(MeasuredTable table, double withoutCaption, double available)
    {
        if (table.CaptionBelowHeight > 0 && withoutCaption <= available + 0.000001)
            throw new FactsPdfException("FPDF1302",
                "A caption-side:bottom caption that does not fit below its table's last row on the page is not supported.",
                table.Rows[^1].SourceOffset);
    }

    // Whether a row of [start, end) has break-after:page.
    private static bool BreaksAfter(MeasuredTable table, int start, int end)
    {
        for (var i = start; i < end; i++) if (table.Rows[i].BreakAfter) return true;
        return false;
    }

    // freshStart: this fragment begins where a fresh page would place it, so breaking before a kept
    // row cannot give it more room.
    internal static TableFragmentPlan FitWithContinuations(MeasuredTable table, TableCursor cursor,
        double available, TableFreshSpace freshSpace, bool first, CancellationToken cancellation, bool freshStart = true)
    {
        var height = table.HeaderHeight(first) + (first ? table.Top : 0);
        var placed = first || table.HeaderRows > 0;
        var footer = table.FooterHeight;
        var bodyEnd = table.BodyEnd;
        // The room above a body row on a fresh continuation fragment: the header with its first spacing
        // dropped and the row's own spacing (none without a header), and the repeated footer.
        var continuationTop = table.HeaderHeight(false) + Lead(table, table.HeaderRows > 0);
        var parts = new List<TableFragmentPart>();
        var nextCursor = cursor;
        var index = cursor.RowIndex;
        while (index < bodyEnd)
        {
            cancellation.ThrowIfCancellationRequested();
            var occupied = index;
            while (occupied + 1 < bodyEnd && table.Rows[occupied].Height == 0)
            {
                cancellation.ThrowIfCancellationRequested();
                occupied++;
            }
            var groupEnd = occupied + 1;
            while (groupEnd < bodyEnd && table.Rows[groupEnd].Height == 0)
            {
                cancellation.ThrowIfCancellationRequested();
                groupEnd++;
            }
            var terminal = groupEnd == bodyEnd ? Terminal(table) : 0;
            var row = table.Rows[occupied];
            // A forced break before a row ends the fragment once something is placed in it.
            if (parts.Count > 0 && nextCursor.Continuation is null && table.Rows[index].BreakBefore) break;
            // The spacing of the zero-height rows travelling with this one, and of this row itself
            // (a continued row has none: it starts at the fragment's top or below the header).
            var continuing = nextCursor.Continuation is { IsFirstFragment: false };
            var before = 0d;
            for (var i = index; i < occupied; i++) before += Lead(table, placed || i > index);
            var lead = continuing ? Lead(table, placed) : Lead(table, placed || occupied > index);
            var after = table.Spacing * (groupEnd - occupied - 1);
            if (!row.CanSplit)
            {
                if (height + before + lead + row.Height + after + terminal + footer > available + .000001)
                {
                    if (groupEnd == bodyEnd)
                        CheckCaptionBelow(table, height + before + lead + row.Height + after + table.Bottom + footer, available);
                    break;
                }
                for (var i = index; i < groupEnd; i++) parts.Add(new(i, null));
                height += before + lead + row.Height + after + terminal;
                var forced = BreaksAfter(table, index, groupEnd);
                index = groupEnd;
                nextCursor = new(index);
                placed = true;
                if (forced && index < bodyEnd) break;
                continue;
            }
            var continuation = nextCursor.Continuation ?? new(new int[row.Cells.Length], true);
            // Like Chrome, a kept row taller than a fresh fragment first breaks before itself (before
            // the table for the first body row) and only then continues from the fresh page.
            if (row.AvoidBreakInside && continuation.IsFirstFragment && (parts.Count > 0 || !freshStart)) break;
            // Logical group identity survives positive heights that round away
            // when accumulated into table-local coordinates.
            var firstCapacity = freshSpace.UsableHeight - footer
                - (row.IsFirstBodyGroup ? table.Top + freshSpace.FirstLeading + table.HeaderHeight(true) + table.Spacing : continuationTop);
            var freshCapacity = freshSpace.UsableHeight - footer - continuationTop;
            if (continuation.IsFirstFragment)
                TableRowFragmentation.Validate(row, firstCapacity, freshCapacity, terminal, cancellation);
            var result = TableRowFragmentation.Fit(row, continuation, available - height - before - lead - footer,
                terminal, false, cancellation, freshCapacity);
            if (result.Status == RowFitStatus.NoProgress) break;
            // A cell paragraph that cannot keep its orphans on the row's first fragment breaks
            // before the row instead, as in Chrome, unless nothing precedes it on this page.
            if (result.BreaksOrphans && continuation.IsFirstFragment && (parts.Count > 0 || !freshStart)) break;
            var slice = result.Fragment!;
            for (var i = index; i < occupied; i++) parts.Add(new(i, null));
            parts.Add(new(occupied, slice));
            height += before + lead + slice.Height;
            placed = true;
            if (!slice.IsLast)
            {
                nextCursor = new(occupied, new(slice.Cells.Select(cell => cell.EndUnit).ToArray(), false));
                break;
            }
            for (var i = occupied + 1; i < groupEnd; i++) parts.Add(new(i, null));
            height += after + terminal;
            var forcedAfter = BreaksAfter(table, index, groupEnd);
            index = groupEnd;
            nextCursor = new(index);
            if (forcedAfter && index < bodyEnd) break;
        }
        return new(parts, height + footer, nextCursor);
    }
}
