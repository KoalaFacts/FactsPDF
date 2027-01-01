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
        bool first, CancellationToken cancellation, int limit = int.MaxValue)
    {
        var height = (first ? table.Top : 0) + table.HeaderHeight(first);
        // The first fragment starts below the table's top edge; a continuation below its header.
        var placed = first || table.HeaderRows > 0;
        var footer = table.FooterHeight;
        var bodyEnd = table.BodyEnd;
        // The rows this fragment may hold (see FitRows).
        var rowsEnd = Math.Min(bodyEnd, limit);
        var end = startRow;
        while (end < rowsEnd)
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
            } while (groupEnd < rowsEnd && table.Rows[groupEnd - 1].Height == 0);
            while (groupEnd < rowsEnd && table.Rows[groupEnd].Height == 0)
            {
                cancellation.ThrowIfCancellationRequested();
                next += table.Spacing;
                groupEnd++;
            }
            var trailing = footer + (groupEnd == bodyEnd ? Terminal(table) : 0);
            if (next + trailing > available + 0.000001)
            {
                // Only rows that cannot be cut come here (see FitWithContinuations for the others).
                for (var i = end; i < groupEnd; i++)
                    if (table.Rows[i].Height > 0) { CutsRow(table.Rows[i], available - footer - (next - table.Rows[i].Height - table.Spacing * (groupEnd - i - 1))); break; }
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

    /// <summary>What a page fragment starting at the cursor holds: its rows (<c>Plan</c> when the table has rows that
    /// split), and the parts of the rowspan cells it cuts. A cell that must not be cut there ends the fragment
    /// before its first row; <c>Progress</c> is false when that, or the room, leaves no row. <c>SpanLead</c> is
    /// the border-spacing a cell that continues from the page before keeps above the first row, and <c>FooterGap</c>
    /// the space between the last row and the repeated footer.</summary>
    internal readonly record struct RowsFit(Fragment Fragment, TableFragmentPlan? Plan, List<RowSpanPiece>? Pieces, bool Progress,
        double SpanLead, double FooterGap = 0);

    internal static RowsFit FitRows(MeasuredTable table, TableCursor cursor, Dictionary<MeasuredRowSpan, RowSpanProgress>? spans,
        bool splitRows, double available, TableFreshSpace freshSpace, bool first, bool freshStart, CancellationToken cancellation)
    {
        var limit = int.MaxValue;
        // Chrome drops the spacing above the first row of a continuation, but not inside a spanning cell that
        // breaks where the page is full.
        var spanLead = spans is not null && !ForcedBreakAbove(table, cursor.RowIndex) && TableRowSpans.Continues(table.RowSpans, cursor.RowIndex) ? table.Spacing : 0;
        while (true)
        {
            var plan = splitRows
                ? FitWithContinuations(table, cursor, available - spanLead, freshSpace, first, cancellation, freshStart, limit) : null;
            var fragment = plan is null ? Fit(table, cursor.RowIndex, available - spanLead, first, cancellation, limit)
                : new Fragment(plan.Next.RowIndex, plan.Height);
            fragment = fragment with { Height = fragment.Height + spanLead };
            var progress = plan is null ? fragment.EndRow > cursor.RowIndex : plan.Parts.Count > 0;
            // A break between rows that break-before or break-after:avoid asks to avoid moves to the last
            // earlier break between rows of this fragment that nothing avoids, as in Chrome; without one the
            // avoided break is taken.
            if (progress && plan?.Next.Continuation is null && fragment.EndRow > cursor.RowIndex && fragment.EndRow < table.BodyEnd
                && AvoidedBreak(table, fragment.EndRow))
            {
                var earlier = fragment.EndRow - 1;
                while (earlier > cursor.RowIndex && (AvoidedBreak(table, earlier) || table.Rows[earlier].Height == 0 || table.Rows[earlier - 1].Height == 0)) earlier--;
                if (earlier > cursor.RowIndex) { limit = earlier; continue; }
            }
            if (!progress || spans is null) return new(fragment, plan, null, progress, spanLead);
            var tops = RowTops(table, cursor.RowIndex, fragment.EndRow, plan, first, spanLead);
            var (pieces, retreat, growRow, growBy) = TableRowSpans.Plan(table, spans, cursor.RowIndex, tops, spanLead, available - table.FooterHeight, freshStart, cancellation);
            if (growRow >= 0)
            {
                TableRowSpans.GrowRow(table, growRow, growBy);
                continue;
            }
            if (retreat < 0)
            {
                var gap = FooterGap(table, fragment.EndRow, plan, pieces, tops[^1], available - table.FooterHeight, freshSpace, cancellation);
                return new(fragment with { Height = fragment.Height + gap }, plan, pieces, true, spanLead, gap);
            }
            if (retreat <= cursor.RowIndex) return new(fragment, plan, null, false, spanLead);
            limit = retreat;
        }
    }

    // Whether Chrome cuts a row where the page ends (RowCut): the row does not fit the room, but its content does.
    // A row that cannot be laid out in two pieces fails.
    private static bool CutsRow(MeasuredTableRow row, double room)
    {
        if (row.Cut is not { } cut || row.AvoidBreakInside || room >= row.Height - .000001 || row.Height - cut.Free > room + .000001) return false;
        if (cut.Blocked)
            throw new FactsPdfException("FPDF1302",
                "A table row with a height greater than its content, which Chrome cuts where the page ends, is not supported in a table with collapsed borders, beside a cell that spans rows, or with block or clipped content: remove the height, or set break-inside:avoid on the row.",
                row.SourceOffset);
        return true;
    }

    // Whether the break above a row is one to avoid: a forced break there wins.
    private static bool AvoidedBreak(MeasuredTable table, int row)
        => (table.Rows[row].AvoidBefore || table.Rows[row - 1].AvoidAfter) && !ForcedBreakAbove(table, row);

    internal static bool ForcedBreakAbove(MeasuredTable table, int row)
        => table.Rows[row].BreakBefore || row > 0 && table.Rows[row - 1].BreakAfter;

    // The repeated footer follows the last row. Beside a cut spanning cell it goes to the end of the page when
    // it would cover the cell's text, or when Chrome fills the space above it with the start of the next row,
    // which FactsPDF keeps whole.
    private static double FooterGap(MeasuredTable table, int next, TableFragmentPlan? plan, List<RowSpanPiece>? pieces,
        double rowsBottom, double limit, TableFreshSpace freshSpace, CancellationToken cancellation)
    {
        if (table.FooterHeight <= 0 || next >= table.BodyEnd || pieces is null) return 0;
        var cut = false;
        foreach (var piece in pieces)
        {
            if (piece.IsLast) continue;
            if (piece.ContentBottom > rowsBottom + 0.000001) return limit - rowsBottom;
            cut = true;
        }
        var row = table.Rows[next];
        if (!cut || plan?.Next.Continuation is not null || row.AvoidBreakInside || ForcedBreakAbove(table, next)) return 0;
        var split = TableRowFragmentation.Fit(row, new(new int[row.Cells.Length], true), limit - rowsBottom - table.Spacing, 0, false,
            cancellation, freshSpace.UsableHeight);
        return split is { Status: RowFitStatus.Progress, BreaksOrphans: false } ? limit - rowsBottom : 0;
    }

    // The tops of the rows a fragment holds, relative to the fragment, then the bottom of its last row.
    private static double[] RowTops(MeasuredTable table, int start, int end, TableFragmentPlan? plan, bool first, double spanLead)
    {
        // A row continuing on the next page counts as held: no spanning cell covers it.
        var count = plan?.Parts.Count ?? end - start;
        var tops = new double[count + 1];
        var y = (first ? table.Top : 0) + table.HeaderHeight(first) + spanLead;
        var placed = first || table.HeaderRows > 0;
        for (var i = 0; i < count; i++)
        {
            y += Lead(table, placed);
            placed = true;
            tops[i] = y;
            y += plan?.Parts[i].Slice?.Height ?? table.Rows[start + i].Height;
        }
        tops[count] = y;
        return tops;
    }

    // freshStart: this fragment begins where a fresh page would place it, so breaking before a kept
    // row cannot give it more room.
    internal static TableFragmentPlan FitWithContinuations(MeasuredTable table, TableCursor cursor,
        double available, TableFreshSpace freshSpace, bool first, CancellationToken cancellation, bool freshStart = true, int limit = int.MaxValue)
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
        var rowsEnd = Math.Min(bodyEnd, limit);
        while (index < rowsEnd)
        {
            cancellation.ThrowIfCancellationRequested();
            var occupied = index;
            while (occupied + 1 < rowsEnd && table.Rows[occupied].Height == 0)
            {
                cancellation.ThrowIfCancellationRequested();
                occupied++;
            }
            var groupEnd = occupied + 1;
            while (groupEnd < rowsEnd && table.Rows[groupEnd].Height == 0)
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
                if (nextCursor.Continuation is { Remainder: > 0 } rest)
                {
                    // The rest of a cut row: its height, with nothing in it.
                    var empty = new CellUnitSlice[row.Cells.Length];
                    for (var i = 0; i < empty.Length; i++) empty[i] = new(i, row.Cells[i].Units.Length, row.Cells[i].Units.Length, 0, 0);
                    parts.Add(new(occupied, new(empty, rest.Remainder, false, true, 0)));
                    for (var i = occupied + 1; i < groupEnd; i++) parts.Add(new(i, null));
                    height += before + lead + rest.Remainder + after + terminal;
                    var forcedBelow = BreaksAfter(table, index, groupEnd);
                    index = groupEnd;
                    nextCursor = new(index);
                    placed = true;
                    if (forcedBelow && index < bodyEnd) break;
                    continue;
                }
                if (height + before + lead + row.Height + after + terminal + footer > available + .000001)
                {
                    var room = available - height - before - lead - footer;
                    // Only below something on this page or column: a row that does not fit an empty one is not cut.
                    if ((parts.Count > 0 || !freshStart) && CutsRow(row, room))
                    {
                        var cut = row.Cut!;
                        var slices = new CellUnitSlice[row.Cells.Length];
                        for (var i = 0; i < slices.Length; i++)
                        {
                            var cell = row.Cells[i];
                            // Chrome leaves the content at the top of the piece, whatever vertical-align says.
                            var top = cell.TopEdge + (cell.Units.Length == 0 ? 0 : cell.Units[0].LeadingGap);
                            slices[i] = new(i, 0, cell.Units.Length, top, room, cut.Shift[i]);
                        }
                        for (var i = index; i < occupied; i++) parts.Add(new(i, null));
                        parts.Add(new(occupied, new(slices, room, true, false, 0)));
                        height += before + lead + room;
                        nextCursor = new(occupied, new(slices.Select(slice => slice.EndUnit).ToArray(), false) {
                            // The rest holds at least the cells' bottom padding and border, as in Chrome.
                            Remainder = Math.Max(row.Height - room, row.Cells.Max(cell => cell.BottomEdge))
                        });
                        break;
                    }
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
