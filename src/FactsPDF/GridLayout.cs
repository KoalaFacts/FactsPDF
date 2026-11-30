namespace FactsPDF;

/// <summary>
/// CSS Grid Layout (levels 1 and 2 without subgrid) for report grid containers, as Chrome prints
/// them: the explicit grid from grid-template-rows, -columns and -areas (track lists with
/// lengths, percentages, fr, auto, min-content, max-content, minmax(), fit-content(), repeat()
/// with an integer, auto-fill or auto-fit, and named lines); line-based placement (numbers,
/// names, area names, spans, negative lines) and the auto-placement algorithm (§8.5, row or column
/// flow, sparse or dense) with implicit tracks sized by grid-auto-rows/-columns; the track sizing
/// algorithm (§12) for columns and then rows, spanning items included; container height,
/// min-height and max-height; justify-content and align-content; justify-self and align-self
/// (stretch, start, end, center, baseline, last baseline).
/// </summary>
/// <remarks>
/// Pagination: rows that no item spans across are separate page units, after the row gap (dropped
/// where a unit starts a new page); a unit of one row that does not fit is split between pages
/// like a flex line (FlexFragmentation). A grid whose rows share a definite or minimum height, a
/// maximum height, distributed align-content space or a percentage row gap of an automatic height
/// is one unit. Text is emitted in document order (the Tagged PDF reading order); boxes paint in
/// order-modified document order.
/// </remarks>
internal static partial class FlexLayout
{
    private sealed class GridCell
    {
        public required BlockChild Child;
        public required int Index;
        public required int Order;
        public required BoxStyle Box;
        // Final 0-based track indices and spans.
        public int Row, RowSpan = 1, Column, ColumnSpan = 1;
        public bool RowDefinite, ColumnDefinite;
        public Item? Laid;
        public double MinWidth, MaxWidth; // outer min-content and max-content width contributions
    }

    // One axis resolved: definite (Start, End as explicit-grid line indices, may be negative) or auto with a span.
    private readonly record struct AxisPlacement(bool Definite, int Start, int End, int Span);

    private sealed class GridPlan
    {
        public required GridTrackSize[] Columns;
        public required GridTrackSize[] Rows;
        public required bool[] CollapsedColumns;
        public required bool[] CollapsedRows;
        public required List<GridCell> Cells;
    }

    // The most tracks the growing (flow) axis of a grid may have (one row per item of a long list),
    // and the most occupancy words auto-placement may scan or write.
    private const int MaxGridMajor = 10_000;
    private const long MaxPlacementWork = 20_000_000;

    private static BoxStyle ChildBox(BlockChild child) => child switch
    {
        BlockNode node => node.BoxStyle,
        ImageNode image => image.BoxStyle,
        TableNode table => table.LayoutBox,
        _ => BoxStyle.Initial
    };

    // ---------------------------------------------------------------- placement

    // The repetitions of an automatic repeat() (§7.2.3.2) for a definite available size (null: one).
    private static int AutoRepeatCount(GridTrackList list, double? available, double? minimum, double gap, int offset)
    {
        if (list.Repeat is not { } repeat) return 0;
        var basis = available ?? minimum;
        if (basis is not { } size) return 1;
        double Fixed(GridTrackSize track) =>
            track.Max.Kind == GridBreadthKind.Length ? track.Max.Length.Resolve(size)
            : track.Min.Kind == GridBreadthKind.Length ? track.Min.Length.Resolve(size) : 0;
        var other = list.Before.Tracks.Sum(Fixed) + list.After.Tracks.Sum(Fixed);
        var otherCount = list.Before.Tracks.Length + list.After.Tracks.Length;
        var unit = repeat.Tracks.Sum(Fixed);
        var unitCount = repeat.Tracks.Length;
        double Total(int n) => other + n * unit + Math.Max(0, otherCount + n * unitCount - 1) * gap;
        // A repetition that takes no space repeats once (§7.2.3.2).
        var step = unit + unitCount * gap;
        if (step <= Epsilon) return 1;
        // The count is computed, not searched, and must keep the grid within the track limit:
        // truncating it would print fewer tracks than Chrome, so a larger count fails.
        var limit = Math.Max(1, (CssGridValues.MaxTracks - otherCount) / unitCount);
        // Total(n) = other + (otherCount - 1) * gap + n * step.
        var fill = (size - other - (otherCount - 1) * gap) / step;
        var count = available is null
            ? Math.Max(1, (int)Math.Ceiling(Math.Min(fill, limit + 1d) - Epsilon))
            : Math.Max(1, (int)Math.Floor(Math.Min(fill, limit + 1d) + Epsilon));
        while (count > 1 && available is not null && Total(count) > size + Epsilon) count--;
        if (count > limit)
            throw new FactsPdfException("FPDF1302",
                $"repeat(auto-fill) or repeat(auto-fit) would create more than {CssGridValues.MaxTracks} grid tracks.", offset);
        return count;
    }

    // Line names of the explicit grid, with the implicit names of grid-template-areas.
    private static List<string>[] LineNames(string[][] template, int explicitTracks, GridAreas? areas, bool rows)
    {
        var lines = new List<string>[explicitTracks + 1];
        for (var i = 0; i <= explicitTracks; i++) lines[i] = i < template.Length ? [.. template[i]] : [];
        if (areas is not null)
            foreach (var (name, area) in areas.Areas)
            {
                var (start, end) = rows ? (area.Row, area.RowEnd) : (area.Column, area.ColumnEnd);
                lines[start].Add(name + "-start");
                lines[end].Add(name + "-end");
            }
        return lines;
    }

    // The index of the nth line (n > 0 from the start, n < 0 from the end) named name; lines past
    // the explicit grid all carry every name.
    private static int NamedLine(List<string>[] names, string name, int n)
    {
        var explicitEnd = names.Length - 1;
        if (n > 0)
        {
            for (var i = 0; i <= explicitEnd; i++)
                if (names[i].Contains(name) && --n == 0) return i;
            return explicitEnd + n;
        }
        for (var i = explicitEnd; i >= 0; i--)
            if (names[i].Contains(name) && ++n == 0) return i;
        return n; // n is negative: implicit lines before the grid
    }

    private static bool HasName(List<string>[] names, string name)
    {
        foreach (var line in names) if (line.Contains(name)) return true;
        return false;
    }

    // Resolves one definite line (not a span, not auto).
    private static int DefiniteLine(GridLine line, List<string>[] names, bool start)
    {
        var explicitEnd = names.Length - 1;
        if (line.Name is null) return line.Number > 0 ? line.Number - 1 : explicitEnd + 1 + line.Number;
        if (line.Number == 0)
        {
            var edge = line.Name + (start ? "-start" : "-end");
            if (HasName(names, edge)) return NamedLine(names, edge, 1);
            return NamedLine(names, line.Name, 1);
        }
        return NamedLine(names, line.Name, line.Number);
    }

    // A span from a definite line towards (forward) or away from it, counting named lines.
    private static int SpanFrom(GridLine span, List<string>[] names, int from, bool forward)
    {
        if (span.Name is null) return forward ? from + span.Number : from - span.Number;
        var count = span.Number;
        var explicitEnd = names.Length - 1;
        var i = from;
        while (count > 0)
        {
            i += forward ? 1 : -1;
            if (i < 0 || i > explicitEnd || names[i].Contains(span.Name)) count--;
            if (Math.Abs(i) > 100_000) break;
        }
        return i;
    }

    private static AxisPlacement Resolve(GridLine start, GridLine end, List<string>[] names)
    {
        if (start.Kind == GridLineKind.Span && end.Kind == GridLineKind.Span) end = GridLine.Auto;
        if (start.Kind == GridLineKind.Line && end.Kind == GridLineKind.Line)
        {
            var a = DefiniteLine(start, names, true);
            var b = DefiniteLine(end, names, false);
            if (a == b) b = a + 1;
            if (a > b) (a, b) = (b, a);
            return new(true, a, b, b - a);
        }
        if (start.Kind == GridLineKind.Line)
        {
            var a = DefiniteLine(start, names, true);
            var b = end.Kind == GridLineKind.Span ? SpanFrom(end, names, a, forward: true) : a + 1;
            return new(true, a, b, b - a);
        }
        if (end.Kind == GridLineKind.Line)
        {
            var b = DefiniteLine(end, names, false);
            var a = start.Kind == GridLineKind.Span ? SpanFrom(start, names, b, forward: false) : b - 1;
            return new(true, a, b, b - a);
        }
        // An automatic position: a named span counts as one track.
        var span = start.Kind == GridLineKind.Span && start.Name is null ? start.Number
            : end.Kind == GridLineKind.Span && end.Name is null ? end.Number : 1;
        return new(false, 0, 0, Math.Max(1, span));
    }

    private static GridPlan Plan(BlockNode container, double? width, double? height, double? minHeight, double? maxHeight,
        CancellationToken cancellation)
    {
        var style = container.BoxStyle.Flex;
        var offset = container.SourceOffset;
        var columnGap = style.ColumnGap is { } cg ? (cg.IsPercent ? (width is { } w ? cg.Resolve(w) : 0) : cg.Value) : 0;
        var rowGap = style.RowGap is { } rg ? (rg.IsPercent ? (height is { } h ? rg.Resolve(h) : 0) : rg.Value) : 0;
        var areas = style.GridAreas;

        // The explicit grid.
        var columnRepeat = style.GridColumns is { } columnList ? AutoRepeatCount(columnList, width, null, columnGap, offset) : 0;
        var (templateColumns, columnNames, columnRepeatStart, columnRepeatTracks) = style.GridColumns is { } columnTemplate
            ? columnTemplate.Expand(columnRepeat) : (Array.Empty<GridTrackSize>(), new[] { Array.Empty<string>() }, 0, 0);
        var rowRepeat = style.GridRows is { } rowList ? AutoRepeatCount(rowList, height ?? maxHeight, minHeight, rowGap, offset) : 0;
        var (templateRows, rowNames, rowRepeatStart, rowRepeatTracks) = style.GridRows is { } rowTemplate
            ? rowTemplate.Expand(rowRepeat) : (Array.Empty<GridTrackSize>(), new[] { Array.Empty<string>() }, 0, 0);
        var explicitColumns = Math.Max(templateColumns.Length, areas?.Columns ?? 0);
        var explicitRows = Math.Max(templateRows.Length, areas?.Rows ?? 0);
        var columnLines = LineNames(columnNames, explicitColumns, areas, rows: false);
        var rowLines = LineNames(rowNames, explicitRows, areas, rows: true);

        // Items in order-modified document order, with their resolved definite lines.
        var cells = new List<GridCell>(container.Children.Count);
        for (var i = 0; i < container.Children.Count; i++)
        {
            var child = container.Children[i];
            var box = ChildBox(child);
            cells.Add(new GridCell { Child = child, Index = i, Order = box.Flex.Order, Box = box });
        }
        cells.Sort(static (a, b) => a.Order != b.Order ? a.Order.CompareTo(b.Order) : a.Index.CompareTo(b.Index));
        var rowPlacements = new AxisPlacement[cells.Count];
        var columnPlacements = new AxisPlacement[cells.Count];
        int minRow = 0, maxRow = explicitRows, minColumn = 0, maxColumn = explicitColumns;
        for (var i = 0; i < cells.Count; i++)
        {
            var flex = cells[i].Box.Flex;
            rowPlacements[i] = Resolve(flex.RowStart, flex.RowEnd, rowLines);
            columnPlacements[i] = Resolve(flex.ColumnStart, flex.ColumnEnd, columnLines);
            if (rowPlacements[i].Definite)
            {
                minRow = Math.Min(minRow, rowPlacements[i].Start);
                maxRow = Math.Max(maxRow, rowPlacements[i].End);
            }
            if (columnPlacements[i].Definite)
            {
                minColumn = Math.Min(minColumn, columnPlacements[i].Start);
                maxColumn = Math.Max(maxColumn, columnPlacements[i].End);
            }
        }
        if (maxRow - minRow > CssGridValues.MaxTracks * 2 || maxColumn - minColumn > CssGridValues.MaxTracks * 2)
            throw new FactsPdfException("FPDF1202", "A grid item is placed too far outside the explicit grid.", offset);

        // Auto-placement (§8.5) in flow axis terms: the cross ("minor") axis has a fixed count of
        // tracks, the flow ("major") axis grows. Row flow: minor = columns.
        var column = style.GridFlowColumn;
        var dense = style.GridFlowDense;
        var minorShift = column ? -minRow : -minColumn;
        var majorShift = column ? -minColumn : -minRow;
        var minorCount = column ? maxRow - minRow : maxColumn - minColumn;
        for (var i = 0; i < cells.Count; i++)
        {
            var minorPlacement = column ? rowPlacements[i] : columnPlacements[i];
            if (!minorPlacement.Definite) minorCount = Math.Max(minorCount, minorPlacement.Span);
        }
        // Occupied cells as one bitset over the minor axis per occupied major track (the minor axis
        // has at most MaxTracks * 4 tracks). Every word scanned or written is charged to a work
        // budget, so hostile placement fails with FPDF1302 instead of running long.
        var occupied = new Dictionary<int, ulong[]>();
        var placedMajor = new int[cells.Count];
        var placedMinor = new int[cells.Count];
        var majorSpan = new int[cells.Count];
        var minorSpan = new int[cells.Count];
        var done = new bool[cells.Count];
        long work = 0;
        void Charge(long amount)
        {
            var before = work;
            work += amount;
            if (work > MaxPlacementWork)
                throw new FactsPdfException("FPDF1302", "Grid auto-placement exceeds the supported amount of work.", offset);
            if (before >> 16 != work >> 16) cancellation.ThrowIfCancellationRequested();
        }
        void Bounds(int major, int minor, int majorLength, int minorLength)
        {
            if (major < 0 || minor < 0 || major + majorLength > MaxGridMajor || minor + minorLength > CssGridValues.MaxTracks * 4)
                throw new FactsPdfException("FPDF1302", "The grid has more tracks than supported.", offset);
        }
        // -1 when the area is free, else the last minor index found occupied inside it (any start up
        // to that index overlaps it too, so a search continues after it).
        int Conflict(int major, int minor, int majorLength, int minorLength)
        {
            Bounds(major, minor, majorLength, minorLength);
            var found = -1;
            var end = minor + minorLength;
            for (var a = major; a < major + majorLength; a++)
            {
                if (!occupied.TryGetValue(a, out var bits)) { Charge(1); continue; }
                for (var w = minor >> 6; w <= (end - 1) >> 6 && w < bits.Length; w++)
                {
                    Charge(1);
                    var word = bits[w];
                    if (word == 0) continue;
                    var low = Math.Max(minor, w << 6) - (w << 6);
                    var high = Math.Min(end, (w + 1) << 6) - (w << 6);
                    var mask = (high == 64 ? ulong.MaxValue : (1UL << high) - 1) & ~((1UL << low) - 1);
                    var hit = word & mask;
                    if (hit != 0) found = Math.Max(found, (w << 6) + 63 - System.Numerics.BitOperations.LeadingZeroCount(hit));
                }
            }
            return found;
        }
        void Occupy(int i, int major, int minor)
        {
            Bounds(major, minor, majorSpan[i], minorSpan[i]);
            placedMajor[i] = major; placedMinor[i] = minor; done[i] = true;
            var end = minor + minorSpan[i];
            var words = ((end - 1) >> 6) + 1;
            for (var a = major; a < major + majorSpan[i]; a++)
            {
                if (!occupied.TryGetValue(a, out var bits)) occupied[a] = bits = new ulong[words];
                else if (bits.Length < words) { Array.Resize(ref bits, words); occupied[a] = bits; }
                // Whole words with masks, one unit of work per word, as Conflict scans them.
                for (var w = minor >> 6; w <= (end - 1) >> 6; w++)
                {
                    Charge(1);
                    var low = Math.Max(minor, w << 6) - (w << 6);
                    var high = Math.Min(end, (w + 1) << 6) - (w << 6);
                    bits[w] |= (high == 64 ? ulong.MaxValue : (1UL << high) - 1) & ~((1UL << low) - 1);
                }
            }
        }
        for (var i = 0; i < cells.Count; i++)
        {
            majorSpan[i] = column ? columnPlacements[i].Span : rowPlacements[i].Span;
            minorSpan[i] = column ? rowPlacements[i].Span : columnPlacements[i].Span;
            // Validated before anything is placed: no span may exceed the track limit.
            if (majorSpan[i] > CssGridValues.MaxTracks || minorSpan[i] > CssGridValues.MaxTracks)
                throw new FactsPdfException("FPDF1302", $"A grid item spans more than {CssGridValues.MaxTracks} tracks.", cells[i].Child switch
                {
                    BlockNode node => node.SourceOffset,
                    _ => offset
                });
        }
        // 1. Items with definite positions on both axes.
        for (var i = 0; i < cells.Count; i++)
            if (rowPlacements[i].Definite && columnPlacements[i].Definite)
            {
                var major = (column ? columnPlacements[i].Start : rowPlacements[i].Start) + majorShift;
                var minor = (column ? rowPlacements[i].Start : columnPlacements[i].Start) + minorShift;
                Occupy(i, major, minor);
            }
        // 2. Items locked to a major track (a definite row in row flow).
        var lockedCursor = new Dictionary<int, int>();
        for (var i = 0; i < cells.Count; i++)
        {
            if (done[i]) continue;
            var majorPlacement = column ? columnPlacements[i] : rowPlacements[i];
            if (!majorPlacement.Definite) continue;
            cancellation.ThrowIfCancellationRequested();
            var major = majorPlacement.Start + majorShift;
            var minor = dense ? 0 : lockedCursor.GetValueOrDefault(major);
            for (var hit = Conflict(major, minor, majorSpan[i], minorSpan[i]); hit >= 0; hit = Conflict(major, minor, majorSpan[i], minorSpan[i]))
                minor = hit + 1;
            Occupy(i, major, minor);
            lockedCursor[major] = minor + minorSpan[i];
            minorCount = Math.Max(minorCount, minor + minorSpan[i]);
        }
        // 4. The remaining items.
        int cursorMajor = 0, cursorMinor = 0;
        for (var i = 0; i < cells.Count; i++)
        {
            if (done[i]) continue;
            cancellation.ThrowIfCancellationRequested();
            var minorPlacement = column ? rowPlacements[i] : columnPlacements[i];
            if (dense) { cursorMajor = 0; cursorMinor = 0; }
            if (minorPlacement.Definite)
            {
                var minor = minorPlacement.Start + minorShift;
                if (!dense && minor < cursorMinor) cursorMajor++;
                cursorMinor = minor;
                while (Conflict(cursorMajor, minor, majorSpan[i], minorSpan[i]) >= 0) cursorMajor++;
                Occupy(i, cursorMajor, minor);
                continue;
            }
            while (true)
            {
                if (cursorMinor + minorSpan[i] > minorCount)
                {
                    cursorMajor++;
                    cursorMinor = 0;
                    Charge(1);
                    continue;
                }
                var hit = Conflict(cursorMajor, cursorMinor, majorSpan[i], minorSpan[i]);
                if (hit < 0) break;
                cursorMinor = hit + 1;
            }
            Occupy(i, cursorMajor, cursorMinor);
            cursorMinor += minorSpan[i];
        }

        // The final grid: shifted so its first track is 0.
        var rowCount = maxRow - minRow;
        var columnCount = maxColumn - minColumn;
        for (var i = 0; i < cells.Count; i++)
        {
            var cell = cells[i];
            var (row, col) = column ? (placedMinor[i], placedMajor[i]) : (placedMajor[i], placedMinor[i]);
            cell.Row = row; cell.Column = col;
            cell.RowSpan = column ? minorSpan[i] : majorSpan[i];
            cell.ColumnSpan = column ? majorSpan[i] : minorSpan[i];
            cell.RowDefinite = rowPlacements[i].Definite;
            cell.ColumnDefinite = columnPlacements[i].Definite;
            rowCount = Math.Max(rowCount, row + cell.RowSpan);
            columnCount = Math.Max(columnCount, col + cell.ColumnSpan);
        }
        if ((column ? columnCount : rowCount) > MaxGridMajor || (column ? rowCount : columnCount) > CssGridValues.MaxTracks * 4)
            throw new FactsPdfException("FPDF1302", "The grid has more tracks than supported.", offset);
        var rowStart = -minRow;
        var columnStart = -minColumn;
        GridTrackSize Track(int index, int explicitStart, GridTrackSize[] template, int explicitCount, GridTrackSize[]? implicitTracks)
        {
            var e = index - explicitStart;
            if (e >= 0 && e < template.Length) return template[e];
            if (implicitTracks is null || implicitTracks.Length == 0) return GridTrackSize.Auto;
            var n = implicitTracks.Length;
            // Implicit tracks after the explicit grid (and explicit tracks only areas create) cycle
            // forwards from the first grid-auto size; tracks before it cycle backwards from the last.
            var k = e >= explicitCount ? e - explicitCount : e >= 0 ? e - template.Length : e;
            return implicitTracks[((k % n) + n) % n];
        }
        var columns = new GridTrackSize[columnCount];
        var rows = new GridTrackSize[rowCount];
        for (var c = 0; c < columnCount; c++) columns[c] = Track(c, columnStart, templateColumns, explicitColumns, style.GridAutoColumns);
        for (var r = 0; r < rowCount; r++) rows[r] = Track(r, rowStart, templateRows, explicitRows, style.GridAutoRows);
        var collapsedColumns = new bool[columnCount];
        var collapsedRows = new bool[rowCount];
        // auto-fit: repeated tracks no item occupies collapse, with their gaps.
        void Collapse(bool[] collapsed, bool autoFit, int start, int repeatStart, int repeatTracks, bool rowsAxis)
        {
            if (!autoFit) return;
            var used = new bool[collapsed.Length];
            foreach (var cell in cells)
            {
                var (first, span) = rowsAxis ? (cell.Row, cell.RowSpan) : (cell.Column, cell.ColumnSpan);
                Charge(span);
                for (var t = first; t < first + span; t++) used[t] = true;
            }
            Charge(repeatTracks);
            for (var t = start + repeatStart; t < start + repeatStart + repeatTracks; t++) collapsed[t] = !used[t];
        }
        Collapse(collapsedColumns, style.GridColumns?.AutoFit == true, columnStart, columnRepeatStart, columnRepeatTracks, false);
        Collapse(collapsedRows, style.GridRows?.AutoFit == true, rowStart, rowRepeatStart, rowRepeatTracks, true);
        return new GridPlan { Columns = columns, Rows = rows, CollapsedColumns = collapsedColumns, CollapsedRows = collapsedRows, Cells = cells };
    }

    // ---------------------------------------------------------------- track sizing (§12)

    private readonly record struct Contribution(int Start, int Span, double Minimum, double Min, double Max);

    private static GridBreadth Used(GridBreadth breadth, double? available) =>
        breadth.Kind == GridBreadthKind.Length && breadth.Length.IsPercent && available is null ? GridBreadth.Auto : breadth;

    private static bool IntrinsicMax(GridTrackSize track, double? available)
        => track.FitContent is not null || Used(track.Max, available).IsIntrinsic;

    private static bool MaxContentMax(GridTrackSize track, double? available)
        => track.FitContent is not null || Used(track.Max, available).Kind is GridBreadthKind.MaxContent or GridBreadthKind.Auto;

    // The size of the gaps inside a span of tracks (collapsed tracks have no gap).
    private static double SpanGaps(bool[] collapsed, int start, int span, double gap)
    {
        var tracks = 0;
        for (var t = start; t < start + span; t++) if (!collapsed[t]) tracks++;
        return Math.Max(0, tracks - 1) * gap;
    }

    /// <summary>
    /// The track sizing algorithm for one axis. available is the definite content size (null: an
    /// indefinite size; percentages then behave as auto); stretchTo is the size auto tracks stretch
    /// to when stretch is true (the definite size, or a minimum); maxContent sizes under a
    /// max-content constraint (and minContent under a min-content one) when available is null.
    /// </summary>
    private static double[] SizeTracks(GridTrackSize[] tracks, bool[] collapsed, double gap, double? available,
        double? stretchTo, bool stretch, List<Contribution> items, bool minContent, CancellationToken cancellation)
    {
        var count = tracks.Length;
        var size = new double[count];
        var limit = new double[count]; // -1: an intrinsic growth limit not yet set (infinite)
        double Resolve(CssLength length) => length.Resolve(available ?? 0);
        for (var t = 0; t < count; t++)
        {
            if (collapsed[t]) { size[t] = limit[t] = 0; continue; }
            var min = Used(tracks[t].Min, available);
            var max = Used(tracks[t].Max, available);
            size[t] = min.Kind == GridBreadthKind.Length ? Resolve(min.Length) : 0;
            limit[t] = tracks[t].FitContent is null && max.Kind == GridBreadthKind.Length ? Resolve(max.Length) : -1;
            if (limit[t] >= 0 && limit[t] < size[t]) limit[t] = size[t];
        }
        double Limit(int t) => limit[t] < 0 ? size[t] : limit[t];
        var gaps = 0d;
        var visible = 0;
        for (var t = 0; t < count; t++) if (!collapsed[t]) visible++;
        gaps = Math.Max(0, visible - 1) * gap;
        bool Flexible(int t) => !collapsed[t] && tracks[t].IsFlexible;
        bool SpansFlexible(Contribution item)
        {
            for (var t = item.Start; t < item.Start + item.Span; t++) if (Flexible(t)) return true;
            return false;
        }
        double FitLimit(int t, double value) =>
            tracks[t].FitContent is { } fit ? Math.Min(value, Math.Max(size[t], fit.Resolve(available ?? 0))) : value;
        // Under a max-content constraint an auto minimum takes the max-content contribution.
        var maxContent = available is null && !minContent;

        // Items spanning one track that is not flexible.
        foreach (var item in items)
        {
            if (item.Span != 1 || Flexible(item.Start) || collapsed[item.Start]) continue;
            var t = item.Start;
            var min = Used(tracks[t].Min, available);
            switch (min.Kind)
            {
                case GridBreadthKind.MinContent: size[t] = Math.Max(size[t], item.Min); break;
                case GridBreadthKind.MaxContent: size[t] = Math.Max(size[t], item.Max); break;
                case GridBreadthKind.Auto: size[t] = Math.Max(size[t], maxContent ? item.Max : item.Minimum); break;
            }
            var max = Used(tracks[t].Max, available);
            if (tracks[t].FitContent is not null)
                limit[t] = Math.Max(limit[t], FitLimit(t, item.Max));
            else if (max.Kind == GridBreadthKind.MinContent) limit[t] = Math.Max(limit[t], item.Min);
            else if (max.Kind is GridBreadthKind.MaxContent or GridBreadthKind.Auto) limit[t] = Math.Max(limit[t], item.Max);
        }
        for (var t = 0; t < count; t++) if (limit[t] >= 0 && limit[t] < size[t]) limit[t] = size[t];

        // Items spanning several tracks, none flexible, by increasing span; then items crossing
        // flexible tracks, together, into the flexible tracks only.
        var spanning = items.Where(item => item.Span > 1 && !SpansFlexible(item)).OrderBy(item => item.Span).ToList();
        var index = 0;
        while (index < spanning.Count)
        {
            cancellation.ThrowIfCancellationRequested();
            var span = spanning[index].Span;
            var group = new List<Contribution>();
            while (index < spanning.Count && spanning[index].Span == span) group.Add(spanning[index++]);
            Grow(group, base_: true, t => Used(tracks[t].Min, available).IsIntrinsic, item => maxContent ? item.Max : item.Minimum,
                t => IntrinsicMax(tracks[t], available));
            Grow(group, base_: true, t => Used(tracks[t].Min, available).Kind is GridBreadthKind.MinContent or GridBreadthKind.MaxContent,
                item => item.Min, t => IntrinsicMax(tracks[t], available));
            Grow(group, base_: true, t => Used(tracks[t].Min, available).Kind == GridBreadthKind.MaxContent
                    || maxContent && Used(tracks[t].Min, available).Kind == GridBreadthKind.Auto,
                item => item.Max, t => MaxContentMax(tracks[t], available));
            for (var t = 0; t < count; t++) if (limit[t] >= 0 && limit[t] < size[t]) limit[t] = size[t];
            Grow(group, base_: false, t => IntrinsicMax(tracks[t], available), item => item.Min, _ => true);
            Grow(group, base_: false, t => MaxContentMax(tracks[t], available), item => item.Max, _ => true);
        }
        var crossing = items.Where(SpansFlexible).ToList();
        if (crossing.Count > 0)
        {
            DistributeFlexible(crossing, t => Used(tracks[t].Min, available).IsIntrinsic,
                item => maxContent ? item.Max : item.Minimum);
            DistributeFlexible(crossing, t => Used(tracks[t].Min, available).Kind is GridBreadthKind.MinContent or GridBreadthKind.MaxContent,
                item => item.Min);
            DistributeFlexible(crossing, t => Used(tracks[t].Min, available).Kind == GridBreadthKind.MaxContent
                    || maxContent && Used(tracks[t].Min, available).Kind == GridBreadthKind.Auto,
                item => item.Max);
        }
        for (var t = 0; t < count; t++)
        {
            if (limit[t] < 0) limit[t] = size[t];
            if (limit[t] < size[t]) limit[t] = size[t];
        }

        // Maximize tracks.
        if (available is { } space)
        {
            var free = space - gaps - size.Sum();
            for (var round = 0; round <= count && free > Epsilon; round++)
            {
                var growable = new List<int>();
                for (var t = 0; t < count; t++) if (!collapsed[t] && size[t] < limit[t] - Epsilon) growable.Add(t);
                if (growable.Count == 0) break;
                var share = free / growable.Count;
                foreach (var t in growable)
                {
                    var add = Math.Min(share, limit[t] - size[t]);
                    size[t] += add;
                    free -= add;
                }
            }
        }
        else if (!minContent)
            for (var t = 0; t < count; t++) if (!Flexible(t)) size[t] = limit[t];

        // Expand flexible tracks.
        var flexible = Enumerable.Range(0, count).Where(Flexible).ToList();
        if (flexible.Count > 0 && !(available is null && minContent))
        {
            double fr;
            if (available is { } definite)
                fr = FindFr(Enumerable.Range(0, count).Where(t => !collapsed[t]).ToList(), definite - gaps);
            else
            {
                fr = 0;
                foreach (var t in flexible)
                {
                    var factor = tracks[t].Max.Fraction;
                    fr = Math.Max(fr, factor > 1 ? size[t] / factor : size[t]);
                }
                foreach (var item in crossing)
                {
                    var spanned = Enumerable.Range(item.Start, item.Span).Where(t => !collapsed[t]).ToList();
                    fr = Math.Max(fr, FindFr(spanned, item.Max - SpanGaps(collapsed, item.Start, item.Span, gap)));
                }
            }
            foreach (var t in flexible) size[t] = Math.Max(size[t], fr * tracks[t].Max.Fraction);
        }

        // Stretch auto tracks.
        if (stretch && stretchTo is { } target)
        {
            var free = target - gaps - size.Sum();
            var autos = new List<int>();
            for (var t = 0; t < count; t++)
                if (!collapsed[t] && tracks[t].FitContent is null && Used(tracks[t].Max, available).Kind == GridBreadthKind.Auto) autos.Add(t);
            if (free > Epsilon && autos.Count > 0)
                foreach (var t in autos) size[t] += free / autos.Count;
        }
        return size;

        double FindFr(List<int> set, double spaceToFill)
        {
            var leftover = spaceToFill;
            var active = new List<int>();
            foreach (var t in set)
            {
                if (Flexible(t)) active.Add(t);
                else leftover -= size[t];
            }
            while (true)
            {
                cancellation.ThrowIfCancellationRequested();
                var factors = active.Sum(t => tracks[t].Max.Fraction);
                var hypothetical = Math.Max(0, leftover) / Math.Max(1, factors);
                var inflexible = active.Where(t => size[t] > hypothetical * tracks[t].Max.Fraction + Epsilon).ToList();
                if (inflexible.Count == 0) return hypothetical;
                foreach (var t in inflexible)
                {
                    active.Remove(t);
                    leftover -= size[t];
                }
            }
        }

        // §12.5.1: distributes each item's extra space over the affected tracks it spans, equally
        // up to their limits and then beyond them, and grows every track by its largest increase.
        void Grow(List<Contribution> group, bool base_, Func<int, bool> affected, Func<Contribution, double> contribution,
            Func<int, bool> beyond)
        {
            var planned = new double[count];
            var any = false;
            foreach (var item in group)
            {
                var targets = new List<int>();
                var used = 0d;
                for (var t = item.Start; t < item.Start + item.Span; t++)
                {
                    if (collapsed[t]) continue;
                    used += base_ ? size[t] : Limit(t);
                    if (affected(t)) targets.Add(t);
                }
                if (targets.Count == 0) continue;
                var extra = contribution(item) - used - SpanGaps(collapsed, item.Start, item.Span, gap);
                if (extra <= Epsilon) continue;
                var incurred = new double[count];
                // Up to the limits: a base size up to its growth limit; a growth limit up to a
                // fit-content argument, else without limit.
                var open = new List<int>(targets);
                while (extra > Epsilon && open.Count > 0)
                {
                    var share = extra / open.Count;
                    var next = new List<int>();
                    foreach (var t in open)
                    {
                        var current = (base_ ? size[t] : Limit(t)) + incurred[t];
                        var cap = base_ ? (limit[t] < 0 ? double.PositiveInfinity : limit[t])
                            : tracks[t].FitContent is { } fit ? Math.Max(Limit(t), fit.Resolve(available ?? 0)) : double.PositiveInfinity;
                        var add = Math.Min(share, Math.Max(0, cap - current));
                        incurred[t] += add;
                        extra -= add;
                        if (add >= share - Epsilon) next.Add(t);
                    }
                    if (next.Count == open.Count) break;
                    open = next;
                }
                if (extra > Epsilon)
                {
                    var past = targets.Where(beyond).ToList();
                    if (past.Count == 0) past = targets;
                    foreach (var t in past) incurred[t] += extra / past.Count;
                }
                foreach (var t in targets) planned[t] = Math.Max(planned[t], incurred[t]);
                any = true;
            }
            if (!any) return;
            for (var t = 0; t < count; t++)
            {
                if (planned[t] <= 0) continue;
                if (base_) size[t] += planned[t];
                else limit[t] = Limit(t) + planned[t];
            }
        }

        void DistributeFlexible(List<Contribution> group, Func<int, bool> match, Func<Contribution, double> contribution)
        {
            var planned = new double[count];
            foreach (var item in group)
            {
                var used = 0d;
                var targets = new List<int>();
                for (var t = item.Start; t < item.Start + item.Span; t++)
                {
                    if (collapsed[t]) continue;
                    used += size[t];
                    if (Flexible(t) && match(t)) targets.Add(t);
                }
                var extra = contribution(item) - used - SpanGaps(collapsed, item.Start, item.Span, gap);
                if (extra <= Epsilon || targets.Count == 0) continue;
                var factors = targets.Sum(t => tracks[t].Max.Fraction);
                foreach (var t in targets)
                    planned[t] = Math.Max(planned[t], factors > 0 ? extra * tracks[t].Max.Fraction / factors : extra / targets.Count);
            }
            for (var t = 0; t < count; t++) size[t] += planned[t];
        }
    }

    // Track start positions after content distribution (justify-content or align-content).
    private static (double[] Starts, double Between) Positions(double[] size, bool[] collapsed, double gap, double free,
        FlexJustify justify, bool safe, double origin)
    {
        var count = size.Length;
        var visible = 0;
        for (var t = 0; t < count; t++) if (!collapsed[t]) visible++;
        double leading = 0, between = 0;
        if (free > Epsilon)
        {
            (leading, between) = justify switch
            {
                FlexJustify.End or FlexJustify.FlexEnd or FlexJustify.Right => (free, 0d),
                FlexJustify.Center => (free / 2, 0d),
                FlexJustify.SpaceBetween => visible > 1 ? (0d, free / (visible - 1)) : (0d, 0d),
                FlexJustify.SpaceAround => visible > 0 ? (free / visible / 2, free / visible) : (0d, 0d),
                FlexJustify.SpaceEvenly => (free / (visible + 1), free / (visible + 1)),
                _ => (0d, 0d)
            };
        }
        else if (free < -Epsilon && !safe)
        {
            leading = justify switch
            {
                FlexJustify.End or FlexJustify.FlexEnd or FlexJustify.Right => free,
                FlexJustify.Center => free / 2,
                _ => 0
            };
        }
        var starts = new double[count + 1];
        var position = origin + leading;
        var first = true;
        for (var t = 0; t < count; t++)
        {
            if (!collapsed[t] && !first) position += gap + between;
            starts[t] = position;
            position += size[t];
            if (!collapsed[t]) first = false;
        }
        starts[count] = position;
        return (starts, between);
    }

    private static double AreaSize(double[] starts, double[] size, int start, int span)
        => starts[start + span - 1] + size[start + span - 1] - starts[start];

    private static FlexJustify LineJustify(FlexLineAlign align) => align switch
    {
        FlexLineAlign.Start or FlexLineAlign.FlexStart => FlexJustify.Start,
        FlexLineAlign.End or FlexLineAlign.FlexEnd => FlexJustify.End,
        FlexLineAlign.Center => FlexJustify.Center,
        FlexLineAlign.SpaceBetween => FlexJustify.SpaceBetween,
        FlexLineAlign.SpaceAround => FlexJustify.SpaceAround,
        FlexLineAlign.SpaceEvenly => FlexJustify.SpaceEvenly,
        _ => FlexJustify.Normal
    };

    // ---------------------------------------------------------------- layout

    internal static List<MeasuredFlex> MeasureGrid(LayoutGrid grid, PdfOptions options,
        Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved,
        LayoutBudget budget, CancellationToken cancellation, out double rowGap)
    {
        var container = grid.Container;
        var box = container.BoxStyle;
        var style = box.Flex;
        var offset = container.SourceOffset;
        var width = grid.ContentWidth;
        var usableHeight = options.ContentHeight;
        var height = DefiniteHeight(box, grid.VerticalEdges);
        var minHeight = box.MinHeight is { IsPercent: false } ? MinimumHeight(box, grid.VerticalEdges) : (double?)null;
        double? maxHeight = box.MaxHeight is { IsPercent: false } upper
            ? Math.Max(0, upper.Value - (box.BorderBoxSizing ? grid.VerticalEdges : 0)) : null;
        var columnGap = Checked(style.ColumnGap?.Resolve(width) ?? 0, offset);
        var percentRowGap = style.RowGap is { IsPercent: true } && height is null;
        var sizingRowGap = style.RowGap is { } gapLength
            ? (gapLength.IsPercent ? (height is { } h ? gapLength.Resolve(h) : 0) : Checked(gapLength.Value, offset)) : 0;

        var plan = Plan(container, width, height, minHeight, maxHeight, cancellation);
        var cells = plan.Cells;

        // Columns from the items' width contributions.
        var columnItems = new List<Contribution>(cells.Count);
        foreach (var cell in cells)
        {
            cancellation.ThrowIfCancellationRequested();
            var (min, max) = Intrinsic.Of(cell.Child, options, resolved, cancellation);
            if (double.IsNaN(max))
                throw new FactsPdfException("FPDF1201", "This grid item cannot be sized from its content.", offset);
            cell.MinWidth = min;
            cell.MaxWidth = max;
            // A scroll container's automatic minimum is zero.
            var minimum = cell.Box.Width is null && IsScrollContainer(cell.Box) ? 0 : min;
            columnItems.Add(new(cell.Column, cell.ColumnSpan, minimum, min, max));
        }
        var columnSize = SizeTracks(plan.Columns, plan.CollapsedColumns, columnGap, width, width,
            style.JustifyContent == FlexJustify.Normal, columnItems, minContent: false, cancellation);
        var columnFree = width - columnSize.Sum() - Math.Max(0, plan.CollapsedColumns.Count(c => !c) - 1) * columnGap;
        var (columnStarts, _) = Positions(columnSize, plan.CollapsedColumns, columnGap, columnFree, style.JustifyContent,
            style.JustifySafe, grid.X);

        // Lay every item out in its column area to find its height and baselines.
        foreach (var cell in cells)
        {
            cancellation.ThrowIfCancellationRequested();
            var areaX = columnStarts[cell.Column];
            var area = AreaSize(columnStarts, columnSize, cell.Column, cell.ColumnSpan);
            var item = PlaceGridItem(cell.Child, areaX, area, style, options, resolved, cancellation);
            item.DomIndex = cell.Index;
            LayoutItem(item, options, resolved, usableHeight, stretchedHeight: null, cancellation);
            cell.Laid = item;
        }

        // Rows from the items' heights (a baseline-aligned item adds the shim above it).
        var rowCount = plan.Rows.Length;
        var ascent = new double[rowCount];
        var lastDescent = new double[rowCount];
        foreach (var cell in cells)
        {
            var item = cell.Laid!;
            if (cell.RowSpan != 1) continue;
            if (item.Align == FlexAlign.Baseline) ascent[cell.Row] = Math.Max(ascent[cell.Row], item.Baseline);
            else if (item.Align == FlexAlign.LastBaseline)
                lastDescent[cell.Row] = Math.Max(lastDescent[cell.Row], item.OuterHeight - item.LastBaseline);
        }
        var rowItems = new List<Contribution>(cells.Count);
        foreach (var cell in cells)
        {
            var item = cell.Laid!;
            var outer = item.OuterHeight;
            if (cell.RowSpan == 1 && item.Align == FlexAlign.Baseline) outer += ascent[cell.Row] - item.Baseline;
            else if (cell.RowSpan == 1 && item.Align == FlexAlign.LastBaseline)
                outer += lastDescent[cell.Row] - (item.OuterHeight - item.LastBaseline);
            rowItems.Add(new(cell.Row, cell.RowSpan, outer, outer, outer));
        }
        var stretchRows = style.AlignContent == FlexLineAlign.Stretch;
        var rowStretchTarget = height ?? minHeight;
        var rowSize = SizeTracks(plan.Rows, plan.CollapsedRows, sizingRowGap, height, rowStretchTarget, stretchRows, rowItems,
            minContent: false, cancellation);
        var rowTracksHeight = rowSize.Sum() + Math.Max(0, plan.CollapsedRows.Count(c => !c) - 1) * sizingRowGap;
        var contentHeight = height ?? Math.Max(rowTracksHeight, minHeight ?? 0);
        if (maxHeight is { } cap && height is null) contentHeight = Math.Min(contentHeight, Math.Max(cap, minHeight ?? 0));
        // A percentage row gap of an automatic height resolves against the height it computed to.
        var placedRowGap = percentRowGap ? style.RowGap!.Value.Resolve(contentHeight) : sizingRowGap;
        var rowFree = contentHeight - rowSize.Sum() - Math.Max(0, plan.CollapsedRows.Count(c => !c) - 1) * placedRowGap;
        var (rowStarts, rowBetween) = Positions(rowSize, plan.CollapsedRows, placedRowGap, rowFree,
            LineJustify(style.AlignContent), safe: false, 0);

        // Cross-axis (block) alignment in the row area.
        foreach (var cell in cells)
        {
            cancellation.ThrowIfCancellationRequested();
            var item = cell.Laid!;
            var areaTop = rowStarts[cell.Row];
            var area = AreaSize(rowStarts, rowSize, cell.Row, cell.RowSpan);
            item.LineTop = areaTop;
            var free = area - item.OuterHeight;
            var align = item.Align;
            if (free < -Epsilon && align is FlexAlign.SafeCenter or FlexAlign.SafeEnd or FlexAlign.SafeFlexStart or FlexAlign.SafeFlexEnd)
                align = FlexAlign.Start;
            switch (align)
            {
                case FlexAlign.Stretch:
                    if (free > Epsilon && CanStretch(item))
                        LayoutItem(item, options, resolved, usableHeight, area - item.MarginTop - item.MarginBottom, cancellation);
                    item.CrossOffset = 0;
                    break;
                case FlexAlign.End or FlexAlign.SafeEnd or FlexAlign.FlexEnd or FlexAlign.SafeFlexEnd: item.CrossOffset = free; break;
                case FlexAlign.Center or FlexAlign.SafeCenter: item.CrossOffset = free / 2; break;
                case FlexAlign.Baseline:
                    item.CrossOffset = cell.RowSpan == 1 ? ascent[cell.Row] - item.Baseline : 0;
                    break;
                case FlexAlign.LastBaseline:
                    item.CrossOffset = cell.RowSpan == 1 ? area - lastDescent[cell.Row] - item.LastBaseline : free;
                    break;
                default: item.CrossOffset = 0; break;
            }
        }

        // Page units: groups of rows no item spans across, unless the rows share their space.
        var oneUnit = height is not null || minHeight is not null && minHeight > rowTracksHeight + Epsilon
            || maxHeight is not null && rowTracksHeight > contentHeight + Epsilon
            || percentRowGap && placedRowGap > 0 || rowStarts.Length > 0 && rowStarts[0] > Epsilon || rowBetween > Epsilon;
        var units = new List<MeasuredFlex>();
        if (oneUnit || rowCount == 0)
        {
            var items = cells.Select(cell => cell.Laid!).ToList();
            units.Add(Assemble(items, contentHeight, options, budget, cancellation));
            rowGap = 0;
            return units;
        }
        // Rows no item spans across form a group; cells are bucketed by their first row once.
        var groupEnd = new int[rowCount];
        var byRow = new List<GridCell>?[rowCount];
        for (var r = 0; r < rowCount; r++) groupEnd[r] = r + 1;
        foreach (var cell in cells)
        {
            groupEnd[cell.Row] = Math.Max(groupEnd[cell.Row], cell.Row + cell.RowSpan);
            (byRow[cell.Row] ??= []).Add(cell);
        }
        var start = 0;
        while (start < rowCount)
        {
            cancellation.ThrowIfCancellationRequested();
            var end = groupEnd[start];
            for (var r = start; r < end; r++) end = Math.Max(end, groupEnd[r]);
            var top = rowStarts[start];
            var groupHeight = rowStarts[end - 1] + rowSize[end - 1] - top;
            var groupCells = new List<GridCell>();
            var allCollapsed = true;
            for (var r = start; r < end; r++)
            {
                allCollapsed &= plan.CollapsedRows[r];
                if (byRow[r] is { } rowCells) groupCells.AddRange(rowCells);
            }
            // Boxes paint in order-modified document order, as across the whole grid.
            groupCells.Sort(static (a, b) => a.Order != b.Order ? a.Order.CompareTo(b.Order) : a.Index.CompareTo(b.Index));
            var items = new List<Item>(groupCells.Count);
            foreach (var cell in groupCells)
            {
                cell.Laid!.LineTop -= top;
                items.Add(cell.Laid);
            }
            if (allCollapsed && items.Count == 0) { start = end; continue; }
            var unit = Assemble(items, groupHeight, options, budget, cancellation);
            units.Add(end - start == 1 && items.Count > 0 ? Splittable(unit, items, options, resolved, budget, cancellation) : unit);
            start = end;
        }
        rowGap = placedRowGap;
        return units;
    }

    // Sizes one grid item in its area: justify-self stretch fills the area (an image keeps its own
    // width and starts the area); start, end and center use the fit-content width.
    private static Item PlaceGridItem(BlockChild child, double areaX, double area, FlexStyle container, PdfOptions options,
        Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved, CancellationToken cancellation)
    {
        var item = CreateItem(child, area, cancellation);
        item.ContainerWidth = area;
        var box = item.Box;
        var offset = item.SourceOffset;
        var justify = box.Flex.JustifySelf ?? container.JustifyItems;
        item.Align = box.Flex.AlignSelf ?? container.AlignItems;
        if (child is ImageNode image)
        {
            item.Image = ImageLayout.Resolve(image, area);
            item.Edges = item.Image.OuterWidth - item.Image.Width;
            item.Target = item.Image.Width;
            // A replaced item is not stretched by normal alignment.
            if (justify == FlexAlign.Stretch) justify = FlexAlign.Start;
            if (item.Align == FlexAlign.Stretch) item.Align = FlexAlign.Start;
        }
        else
        {
            item.Edges = child is BlockNode or TableNode
                ? Checked(box.PaddingLeft.Resolve(area), offset) + Checked(box.PaddingRight.Resolve(area), offset)
                    + box.BorderLeft.EffectiveWidth + box.BorderRight.EffectiveWidth
                : 0;
            var sizing = box.BorderBoxSizing || child is TableNode { Collapsed: not null } ? item.Edges : 0;
            double ContentOf(CssLength length) => Math.Max(0, Checked(length.Resolve(area), offset) - sizing);
            var available = Math.Max(0, area - item.MarginLeft - item.MarginRight - item.Edges);
            double target;
            if (box.Width is { } specified) target = ContentOf(specified);
            else if (justify == FlexAlign.Stretch && !item.AutoLeft && !item.AutoRight) target = available;
            else
            {
                var (min, max) = child switch
                {
                    BlockNode node => Intrinsic.Content(node, options, resolved, cancellation),
                    TableNode table => Intrinsic.TableContent(table, options, resolved, cancellation),
                    _ => Intrinsic.Of(child, options, resolved, cancellation)
                };
                target = Math.Min(max, Math.Max(min, available));
            }
            if (box.MaxWidth is { } upper) target = Math.Min(target, ContentOf(upper));
            if (box.MinWidth is { } lower) target = Math.Max(target, ContentOf(lower));
            item.Target = target;
        }
        item.LayoutWidth = item.Target;
        // Auto margins take the area's free space, then justify-self places the item.
        var free = area - item.Outer;
        if (free > Epsilon)
        {
            if (item.AutoLeft && item.AutoRight) { item.MarginLeft += free / 2; item.MarginRight += free / 2; free = 0; }
            else if (item.AutoLeft) { item.MarginLeft += free; free = 0; }
            else if (item.AutoRight) { item.MarginRight += free; free = 0; }
        }
        item.X = areaX + (free <= Epsilon ? 0 : justify switch
        {
            FlexAlign.End => free,
            FlexAlign.Center => free / 2,
            _ => 0
        });
        return item;
    }

    /// <summary>
    /// A grid container's min-content and max-content widths: its column tracks sized under a
    /// min-content or max-content constraint (percentages of the indefinite width behave as auto).
    /// </summary>
    internal static (double Min, double Max) GridContentWidths(BlockNode node, PdfOptions options,
        Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved, CancellationToken cancellation)
    {
        var style = node.BoxStyle.Flex;
        var plan = Plan(node, null, null, null, null, cancellation);
        var gap = style.ColumnGap is { IsPercent: false } fixedGap ? fixedGap.Value : 0;
        var items = new List<Contribution>(plan.Cells.Count);
        foreach (var cell in plan.Cells)
        {
            var (min, max) = Intrinsic.Of(cell.Child, options, resolved, cancellation);
            if (double.IsNaN(max)) return (double.NaN, double.NaN);
            var minimum = cell.Box.Width is null && IsScrollContainer(cell.Box) ? 0 : min;
            items.Add(new(cell.Column, cell.ColumnSpan, minimum, min, max));
        }
        var visible = Math.Max(0, plan.CollapsedColumns.Count(c => !c) - 1) * gap;
        var minSizes = SizeTracks(plan.Columns, plan.CollapsedColumns, gap, null, null, false, items, minContent: true, cancellation);
        var maxSizes = SizeTracks(plan.Columns, plan.CollapsedColumns, gap, null, null, false, items, minContent: false, cancellation);
        return (minSizes.Sum() + visible, maxSizes.Sum() + visible);
    }
}
