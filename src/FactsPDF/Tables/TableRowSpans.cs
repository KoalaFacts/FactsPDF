namespace FactsPDF;

/// <summary>The rows' final heights in a table with rowspan cells or stretched by a flex or grid container:
/// what each row gains over its own cells, and the resulting height of each row.</summary>
internal sealed record TableRowSizes(double[] Extra, double[] Heights);

/// <summary>The kinds of content a cell places, each in a list of the measured table.</summary>
internal enum RowSpanContent { Runs, Images, Discs, Clips, ImageBoxes }

/// <summary>A measured cell with rowspan above 1. Its content is placed with its first row, whose index
/// ranges into the table's lists include the cell's own ranges kept here.</summary>
internal sealed class MeasuredRowSpan(int row, int endRow, MeasuredTableCell cell, bool hasBlock)
{
    internal int Row => row;
    internal int EndRow => endRow;
    internal MeasuredTableCell Cell => cell;
    internal bool HasBlock => hasBlock;
    /// <summary>The height the cell needs: its content with padding and borders, or its specified height.</summary>
    internal double MinHeight { get; init; }
    /// <summary>The height of the content with padding and borders.</summary>
    internal double NaturalHeight { get; init; }
    /// <summary>The height of the spanned rows with the border-spacing between them.</summary>
    internal double Height { get; set; }
    /// <summary>How far vertical-align has moved the content down inside <see cref="Height"/>.</summary>
    internal double Shift { get; init; }
    internal (int Start, int End) Runs { get; init; }
    internal (int Start, int End) Images { get; init; }
    internal (int Start, int End) Discs { get; init; }
    internal (int Start, int End) Clips { get; init; }
    /// <summary>The clip region of the cell itself, which vertical-align does not move (-1 without one).</summary>
    internal int OwnClip { get; init; } = -1;
    /// <summary>The paint boxes of the cell's content, relative to the row's until the table assigns them.</summary>
    internal (int Start, int End) ImageBoxes { get; set; }
    /// <summary>The cell's own paint box (-1 when it paints nothing).</summary>
    internal int BoxIndex { get; set; } = -1;
    internal (int Start, int End) Range(RowSpanContent content) => content switch
    {
        RowSpanContent.Runs => Runs,
        RowSpanContent.Images => Images,
        RowSpanContent.Discs => Discs,
        RowSpanContent.Clips => Clips,
        _ => ImageBoxes
    };
    /// <summary>The cell must not be broken: break-inside:avoid on the cell or its row.</summary>
    internal bool AvoidBreakInside { get; init; }
}

/// <summary>How much of a cut rowspan cell earlier page fragments already hold.</summary>
internal readonly record struct RowSpanProgress(int NextUnit, double Consumed, bool ContentPlaced);

/// <summary>One page fragment's part of a rowspan cell whose rows continue on another page. Tops are
/// relative to the table fragment. ContentBottom: the bottom of its last line here. Whole: all of the cell's content
/// is in its first part. Aligned: the cell keeps its full height and vertical alignment.</summary>
internal sealed record RowSpanPiece(MeasuredRowSpan Span, double Top, double Height, int StartUnit, int EndUnit,
    double ContentTop, double ContentBottom, bool IsFirst, bool IsLast, bool Whole, bool Aligned)
{
    /// <summary>How far to move the measured content up: vertical-align has no effect in a cut cell.</summary>
    internal double Shift => Aligned ? 0 : Span.Shift;

    internal RowSpanProgress Next(RowSpanProgress before)
        => new(EndUnit, before.Consumed + Height, before.ContentPlaced || Whole || EndUnit == Span.Cell.Units.Length);
}

/// <summary>The parts of the rowspan cells that a page fragment cuts. When the fragment cannot stay as it is, the row it
/// must end before instead (<c>Retreat</c>, else -1), or the row that must grow for the rest of a cut
/// cell (<c>GrowRow</c>, else -1).</summary>
internal readonly record struct RowSpanPlan(List<RowSpanPiece>? Pieces, int Retreat = -1, int GrowRow = -1, double GrowBy = 0);

/// <summary>Row heights and page fragments of cells with rowspan, as Chrome lays them out.</summary>
/// <remarks>
/// Rows are first sized by their other cells. Each spanning cell that needs more than its rows then gives
/// them the missing height: to the later rows in which another spanning cell starts, else in proportion to
/// the heights of the non-empty rows without a specified height, else to the last row when every row is empty,
/// else in proportion to all heights. Page breaks fall between any two rows, also inside a spanning cell. A
/// cell that is cut loses its vertical alignment: its content starts at its top edge and continues
/// line by line at the top of the next fragment, and its box reaches down to the end of the page. A forced
/// break leaves the cell its height and, when that fits on the page, its alignment.
/// </remarks>
internal static class TableRowSpans
{
    private const double Epsilon = .000001;

    internal static TableRowSizes Distribute(TableNode table, MeasuredTable natural, CancellationToken cancellation)
    {
        var count = natural.Rows.Count;
        var before = new double[count];
        for (var i = 0; i < count; i++) before[i] = natural.Rows[i].Height - natural.Rows[i].Lead;
        var heights = (double[])before.Clone();
        var spans = natural.RowSpans;
        if (spans is not null)
        {
            var starts = new bool[count];
            foreach (var span in spans) starts[span.Row] = true;
            var specified = new bool[count];
            for (var i = 0; i < count; i++) specified[i] = HasSpecifiedHeight(table.Rows[i]);
            // A cell inside another's rows goes first, otherwise the one that starts first.
            foreach (var span in spans.OrderBy(static span => span.EndRow).ThenByDescending(static span => span.Row))
            {
                cancellation.ThrowIfCancellationRequested();
                Grow(span, natural.Spacing, starts, specified, heights);
            }
        }
        var extra = new double[count];
        for (var i = 0; i < count; i++) extra[i] = heights[i] - before[i];
        return new(extra, heights);
    }

    private static void Grow(MeasuredRowSpan span, double spacing, bool[] starts, bool[] specified, double[] heights)
    {
        double total = 0, freeTotal = 0;
        int originating = 0, free = 0, filled = 0;
        for (var i = span.Row; i < span.EndRow; i++)
        {
            total += heights[i];
            if (i > span.Row && starts[i]) originating++;
            if (heights[i] <= 0) continue;
            filled++;
            if (specified[i]) continue;
            free++;
            freeTotal += heights[i];
        }
        var missing = span.MinHeight - spacing * (span.EndRow - span.Row - 1) - total;
        if (missing <= Epsilon) return;
        if (filled == 0 && originating == 0)
        {
            heights[span.EndRow - 1] += missing;
            return;
        }
        for (var i = span.Row; i < span.EndRow; i++)
        {
            if (originating > 0)
            {
                if (i > span.Row && starts[i]) heights[i] += missing / originating;
            }
            else if (heights[i] <= 0) continue;
            else if (free == 0) heights[i] += missing * heights[i] / total;
            else if (!specified[i]) heights[i] += missing * heights[i] / freeTotal;
        }
    }

    internal static bool HasSpecifiedHeight(TableRow row)
    {
        if (row.Box.Height is { IsPercent: false }) return true;
        foreach (var cell in row.Cells)
            if (cell.RowSpan == 1 && cell.BoxStyle.Height is { IsPercent: false }) return true;
        return false;
    }

    /// <summary>The measured span of a cell of <paramref name="row"/>, or null for an ordinary cell.</summary>
    internal static MeasuredRowSpan? Of(List<MeasuredRowSpan>? spans, int row, MeasuredTableCell cell)
    {
        for (var i = (spans?.Count ?? 0) - 1; i >= 0 && spans![i].Row >= row; i--)
            if (ReferenceEquals(spans[i].Cell, cell)) return spans[i];
        return null;
    }

    /// <summary>The parts of the cells starting in <paramref name="row"/> that this fragment cuts.</summary>
    internal static List<RowSpanPiece>? CutIn(List<RowSpanPiece>? pieces, MeasuredTable table, MeasuredTableRow row)
    {
        List<RowSpanPiece>? cuts = null;
        if (pieces is not null)
            foreach (var piece in pieces)
                if (piece.IsFirst && ReferenceEquals(table.Rows[piece.Span.Row], row)) (cuts ??= []).Add(piece);
        return cuts;
    }

    /// <summary>The cut cell whose content holds the item at this index of the table's list, if any.</summary>
    internal static RowSpanPiece? CutAt(List<RowSpanPiece>? cuts, RowSpanContent content, int index)
    {
        if (cuts is null) return null;
        foreach (var cut in cuts)
        {
            var (start, end) = cut.Span.Range(content);
            if (index >= start && index < end) return cut;
        }
        return null;
    }

    /// <summary>How many items before this index are left out of their row because their cell's content is cut.</summary>
    internal static int LeftOut(List<RowSpanPiece>? cuts, RowSpanContent content, int index)
    {
        var count = 0;
        if (cuts is not null)
            foreach (var cut in cuts)
            {
                var (start, end) = cut.Span.Range(content);
                if (!cut.Whole && end <= index) count += end - start;
            }
        return count;
    }

    /// <summary>Whether a cell of an earlier row still spans into this one.</summary>
    internal static bool Continues(List<MeasuredRowSpan>? spans, int row)
    {
        if (spans is null) return false;
        foreach (var span in spans)
            if (span.Row < row && row < span.EndRow) return true;
        return false;
    }

    internal static bool Covers(List<MeasuredRowSpan>? spans, int row)
    {
        if (spans is null) return false;
        foreach (var span in spans)
            if (span.Row <= row && row < span.EndRow) return true;
        return false;
    }

    /// <summary>
    /// What becomes of the spanning cells on a page fragment that holds the rows from <paramref name="start"/>. <paramref name="tops"/> holds
    /// the top of each row of the fragment, then the bottom of the last; <paramref name="spanLead"/> is the
    /// spacing a continuing cell has above the first of them; <paramref name="limit"/> is the end of the
    /// room for rows, above a repeated footer; <paramref name="freshStart"/> says that a fresh page would not
    /// give the fragment more room.
    /// </summary>
    internal static RowSpanPlan Plan(MeasuredTable table,
        Dictionary<MeasuredRowSpan, RowSpanProgress> progress, int start, double[] tops, double spanLead, double limit, bool freshStart,
        CancellationToken cancellation)
    {
        List<RowSpanPiece>? pieces = null;
        var retreat = -1;
        var growRow = -1;
        var growBy = 0d;
        var end = start + tops.Length - 1;
        var forced = end < table.BodyEnd && TablePagination.ForcedBreakAbove(table, end);
        foreach (var span in table.RowSpans!)
        {
            cancellation.ThrowIfCancellationRequested();
            var isFirst = span.Row >= start;
            var isLast = span.EndRow <= end;
            if (span.EndRow <= start || span.Row >= end || isFirst && isLast) continue;
            var mayRetreat = isFirst && (span.Row > start || !freshStart);
            if (mayRetreat && span.AvoidBreakInside) { Retreat(span.Row); continue; }
            var top = isFirst ? tops[span.Row - start] : tops[0] - spanLead;
            var before = isFirst ? default : progress[span];
            var cell = span.Cell;
            var room = limit - top;
            var occupied = isFirst ? cell.TopEdge : 0;
            var contentTop = occupied;
            var from = before.NextUnit;
            var to = from;
            var whole = false;
            if (!before.ContentPlaced)
            {
                if (span.HasBlock)
                {
                    occupied = span.NaturalHeight - cell.BottomEdge;
                    if (occupied > room + Epsilon && mayRetreat) { Retreat(span.Row); continue; }
                    if (occupied > room + Epsilon) throw Geometry(
                        "A cell with rowspan holding block content (a list, panel, heading, rule or nested table) that must split across pages is not supported.", cell.SourceOffset);
                    whole = true;
                }
                else
                {
                    var breaksOrphans = false;
                    for (; to < cell.Units.Length; to++)
                    {
                        var unit = cell.Units[to];
                        var gap = to == from && !isFirst && !unit.IsInitialGap ? 0 : unit.LeadingGap;
                        if (occupied + gap + unit.Height > room + Epsilon) break;
                        if (to == from) contentTop = occupied + gap;
                        occupied += gap + unit.Height;
                    }
                    var controlled = TableRowFragmentation.ControlledEnd(cell.Units, from, to, ref breaksOrphans);
                    if (controlled != to)
                    {
                        to = controlled;
                        occupied = to > from
                            ? contentTop + cell.Units[to - 1].Top + cell.Units[to - 1].Height - cell.Units[from].Top
                            : isFirst ? cell.TopEdge : 0;
                    }
                    if (mayRetreat && (breaksOrphans || to == from && to < cell.Units.Length)) { Retreat(span.Row); continue; }
                    if (to == from && to < cell.Units.Length) throw Geometry(
                        "The content of a cell with rowspan cannot fit beside its rows on a page.", cell.Units[to].SourceOffset);
                    whole = isFirst && to == cell.Units.Length;
                    // A cut cell's clip region would have to follow its lines across the pages.
                    var clips = TableLayout.CellClips(cell.BoxStyle, cell.SourceOffset);
                    if (!whole && clips && mayRetreat) { Retreat(span.Row); continue; }
                    if (!whole && clips) throw Geometry(
                        "A cell with rowspan and overflow other than visible whose content must split across pages is not supported.", cell.SourceOffset);
                }
            }
            var height = forced ? Math.Min(room, span.Height - before.Consumed) : room;
            if (isLast)
            {
                var needed = before.ContentPlaced ? 0 : occupied + cell.TerminalGap + cell.BottomEdge;
                // An earlier page had no room for the next line, so the rest needs more height than the
                // remaining rows have. Chrome prints it over the rows below; here the last row grows, on the
                // next page if this one has no room for it.
                var lacking = needed - (tops[span.EndRow - start] - top);
                if (to < cell.Units.Length || lacking > Epsilon)
                {
                    if (to == cell.Units.Length && tops[span.EndRow - start] + lacking <= limit + Epsilon)
                    {
                        if (growRow < 0) (growRow, growBy) = (span.EndRow - 1, lacking);
                    }
                    else if (span.EndRow - 1 > start) Retreat(span.EndRow - 1);
                    else throw Geometry("The rest of a cell with rowspan cannot fit beside its last row on a page.", cell.SourceOffset);
                    continue;
                }
                height = Math.Max(needed, span.Height - before.Consumed);
            }
            var aligned = forced && whole && height >= span.Height - Epsilon;
            (pieces ??= []).Add(new(span, top, Math.Max(0, height), from, to, contentTop,
                top + occupied + (aligned ? span.Shift : 0), isFirst, isLast, whole, aligned));
        }
        return retreat >= 0 ? new(null, retreat) : new(pieces, -1, growRow, growBy);

        void Retreat(int row) => retreat = retreat < 0 ? row : Math.Min(retreat, row);
    }

    /// <summary>Makes a measured row taller at its bottom, with the boxes, clip regions and spanning cells that reach it.</summary>
    internal static void GrowRow(MeasuredTable table, int index, double by)
    {
        var row = table.Rows[index];
        var (middle, bottom) = (row.Top + row.Height / 2, row.Top + row.Height);
        var grown = row with { Height = row.Height + by };
        table.Rows[index] = grown;
        for (var i = row.BoxStart; i < table.ContentBoxStarts![index]; i++)
        {
            var box = table.PaintBoxes[i];
            // The table's bottom grid line moves; cells and vertical lines grow. A cell that spans further is among
            // the spans below.
            if (table.CollapsedLines is not null && box.Top > middle) table.PaintBoxes[i] = box with { Top = box.Top + by };
            else if (box.Top + box.Height > middle && box.Top + box.Height < bottom + row.Height / 2 && !IsSpanBox(i))
                table.PaintBoxes[i] = box with { Height = box.Height + by };
        }
        foreach (var span in table.RowSpans!)
        {
            if (span.Row > index || span.EndRow <= index) continue;
            span.Height += by;
            if (span.BoxIndex >= 0) table.PaintBoxes[span.BoxIndex] = Taller(table.PaintBoxes[span.BoxIndex]);
            if (span.OwnClip >= 0) table.Clips![span.OwnClip] = table.Clips[span.OwnClip] with { Height = table.Clips[span.OwnClip].Height + by };
        }
        if (table.RowClips is not { } rowClips || !rowClips.Remove(row, out var ranges)) return;
        rowClips.Add(grown, ranges);
        foreach (var cell in row.Cells)
            for (var i = ranges.ClipStart; i < ranges.ClipStart + ranges.ClipCount; i++)
            {
                var clip = table.Clips![i];
                if (clip.Parent == 0 && TableLayout.CellClips(cell.BoxStyle, cell.SourceOffset) && Of(table.RowSpans, index, cell) is null
                    && Math.Abs(clip.X - cell.X - cell.BoxStyle.BorderLeft.EffectiveWidth) < Epsilon)
                    table.Clips[i] = clip with { Height = clip.Height + by };
            }

        PaintedBox Taller(PaintedBox box) => box with { Height = box.Height + by };
        bool IsSpanBox(int box)
        {
            foreach (var span in table.RowSpans!) if (span.BoxIndex == box) return true;
            return false;
        }
    }

    private static FactsPdfException Geometry(string message, int offset) => new("FPDF1302", message, offset);
}
