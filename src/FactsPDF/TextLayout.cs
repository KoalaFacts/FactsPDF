using static FactsPDF.TextLines;

namespace FactsPDF;

internal static class TextLayout
{
    private readonly record struct OpenBlock(double Top, int ContentEpoch, BoxStyle Style,
        double X, double Width, Rgb TextColor, int SourceOffset, int StartPage,
        double StartY, int Order, bool IsParagraph, bool HasOccupiedDescendant = false,
        bool HasParagraphDescendant = false, bool TopConsumed = false,
        double MarginTop = 0, double MinimumOuterHeight = 0,
        int OpeningMarginPage = -1, int OpeningPaddingPage = -1,
        double? FixedOuterHeight = null,
        bool TopPending = false, double CommittedStrut = 0, bool ClosesEdges = false,
        TextVisibility Visibility = TextVisibility.Visible, double BottomEdges = 0,
        int RunStart = 0, int DiscStart = 0, int ImageStart = 0, int BoxStart = 0,
        RelativeShift? Relative = null, int ClipStart = 0, int RegionStart = 0, int LayerStart = 0,
        double? MaximumOuterHeight = null, string PageName = "auto")
    {
        // The border-box height a max-height box is capped at (never below its minimum), or null.
        internal double? MaximumCap => MaximumOuterHeight is { } maximum ? Math.Max(maximum, MinimumOuterHeight) : null;
        internal bool ClipX => Style.ClipsX;
        internal bool ClipY => Style.ClipsY;
        internal bool AutoX => Style.AutoX;
        internal bool AutoY => Style.AutoY;
    }

    // The layout state to return to if a break-inside:avoid box has to move to the next page.
    private sealed class AvoidProbe(List<BlockLayoutStep> group, int sourceOffset)
    {
        public readonly List<BlockLayoutStep> Group = group;
        public readonly int SourceOffset = sourceOffset;
        public string PageName = "auto";
        public int FirstPage, BreakCount, Commands, ContentEpoch, PaintOrder, Regions, Fragments, Layers;
        public int[] Counts = [];
        public Holds?[]? Holds; // of each page, when one has any
        // Avoided breaks between boxes (break-before/break-after:avoid): Serial orders captures, so a
        // restore cancels every probe taken after it; a boundary probe keeps the unit before the boundary
        // (Group), the active probes and armed boundaries at its capture, and the journal position.
        public int Serial, JournalCount, JournalStart, BoundaryPage, UnitLines;
        public bool Boundary, Cancelled, Split;
        public int[] BoundaryCounts = [];
        public AvoidProbe[] Probes = [], Armed = [];
        public BlockLayoutStep? Unit;
        public OpenBlock[] Opened = [];
        public double Y, Strut, Dip, PlainStrut, PendingTop, PendingClosed, RootBlockEnd, FirstLineBaseline, LastLineBaseline, TableBaseline;
        public bool BreakNext, BreakTop, QuirkStart, FollowsKeptHeading, ClosedBoxOccupied, ViolatedOrphansWidows;
    }

    [ThreadStatic] private static Dictionary<BlockNode, MarkerOverride>? activeMarkerStyles;

    // Marks where the steps of a probed box end.
    private sealed record AvoidEnd(AvoidProbe Probe) : BlockLayoutStep;

    // Marks an avoided break between the unit a boundary probe holds and the next box: from here until
    // something is placed, an unforced page break would be the avoided one.
    private sealed record AvoidBoundary(AvoidProbe Probe) : BlockLayoutStep;

    // Unwinds layout to the boundary probe whose avoided break was about to be taken.
    private sealed class BoundaryViolation(AvoidProbe probe) : Exception
    {
        public readonly AvoidProbe Probe = probe;
    }

    // M6 resolves content widths and X positions from the nested tree, while
    // glyphs and pagination remain text-based. Traverse lazily without flattening
    // the box hierarchy into a second global paragraph list.
    public static List<LayoutPage> Layout(DocumentRoot document, PdfOptions o, CancellationToken cancellation)
    {
        // Tagged PDF: line placement splits runs where the structural owner changes (see TextLines.AppendLine).
        var previous = DocumentStructure.Active;
        var previousMarkerStyles = activeMarkerStyles;
        DocumentStructure.Active = document.Structure;
        activeMarkerStyles = document.MarkerStyles;
        try
        {
            // A second layout (a page printed scaled down) records the targets of in-document links again.
            document.LinkTargets?.ClearPositions();
            List<LayoutPage> pages;
            for (var pass = 0; ; pass++)
            {
                var resolved = new Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)>();
                try
                {
                    pages = LayoutCore(BlockLayout.Steps(document, o, cancellation,
                        ListLayout.Prepare(document, o, cancellation), resolved), o, cancellation, resolved,
                        targets: document.LinkTargets, avoidBreaks: document.HasBreakAvoid, absolutes: document.Absolutes);
                    break;
                }
                // A table was marked to be laid out as blocks (TableAsBlocks): each pass marks one more, so this ends.
                catch (TableRelayout)
                {
                    if (pass >= 4096) throw new FactsPdfException("FPDF1302", "Too many tables are split between pages.");
                    document.LinkTargets?.ClearPositions();
                }
            }
            foreach (var page in pages) CheckItemsLast(page, o, cancellation);
            if (document.Structure is { } structure)
                foreach (var page in pages) page.Structure = structure;
            if (document.LinkTargets is { } targets)
                foreach (var page in pages) page.LinkTargets = targets;
            return pages;
        }
        finally
        {
            DocumentStructure.Active = previous;
            activeMarkerStyles = previousMarkerStyles;
        }
    }

    // Compatibility path for existing font/layout tests.
    public static List<LayoutPage> Layout(List<Paragraph> paragraphs, PdfOptions o, CancellationToken cancellation)
        => LayoutCore(paragraphs.Select(p => (BlockLayoutStep)new LayoutParagraph(p, o.MarginLeft,
            o.ContentWidth)), o, cancellation);

    /// <summary>The right-most x the pages paint anything at: text, boxes, images and list markers.</summary>
    internal static double OverflowRight(List<LayoutPage> pages)
    {
        var right = double.NegativeInfinity;
        foreach (var page in pages)
        {
            // Blocks inside a transform or a clipping box are not recorded (RecordLayoutRight).
            if (page.Effects.Exists(region => region.Transform is not null)) right = Math.Max(right, page.LayoutRight);
            if (page.Effects.Exists(region => region.Transform is not null))
            {
                // Content a transform moves overflows where it is painted, which layout checked
                // (CheckTransformed) to stay inside the page area; its untransformed place does not count.
                static bool Moved(LayoutPage target, int index, Func<EffectRegion, (int Start, int End)> range)
                {
                    foreach (var region in target.Effects)
                    {
                        if (region.Transform is null) continue;
                        var (start, end) = range(region);
                        if (index >= start && index < end) return true;
                    }
                    return false;
                }
                for (var i = 0; i < page.Runs.Count; i++)
                    if (!Moved(page, i, r => (r.RunStart, r.RunEnd))) right = Math.Max(right, page.Runs[i].X + page.Runs[i].Width);
                for (var i = 0; i < page.PaintBoxes.Count; i++)
                    if (page.PaintBoxes[i] is { Width: > 0, Height: > 0 } box && !Moved(page, i, r => (r.BoxStart, r.BoxEnd)))
                        right = Math.Max(right, box.X + box.Width);
                for (var i = 0; i < page.Images.Count; i++)
                    if (!Moved(page, i, r => (r.ImageStart, r.ImageEnd))) right = Math.Max(right, page.Images[i].X + page.Images[i].Width);
                for (var i = 0; i < page.Discs.Count; i++)
                    if (!Moved(page, i, r => (r.DiscStart, r.DiscEnd))) right = Math.Max(right, page.Discs[i].X + page.Discs[i].Radius);
                continue;
            }
            right = Math.Max(right, page.LayoutRight);
            foreach (var run in page.Runs) right = Math.Max(right, run.X + run.Width);
            foreach (var box in page.PaintBoxes) if (box.Width > 0 && box.Height > 0) right = Math.Max(right, box.X + box.Width);
            foreach (var image in page.Images) right = Math.Max(right, image.X + image.Width);
            foreach (var disc in page.Discs) right = Math.Max(right, disc.X + disc.Radius);
        }
        return right;
    }

    /// <summary>The left-most x the pages paint anything at.</summary>
    internal static double OverflowLeft(List<LayoutPage> pages)
    {
        var left = double.PositiveInfinity;
        foreach (var page in pages)
        {
            foreach (var run in page.Runs) left = Math.Min(left, run.X);
            foreach (var box in page.PaintBoxes) if (box.Width > 0 && box.Height > 0) left = Math.Min(left, box.X);
            foreach (var image in page.Images) left = Math.Min(left, image.X);
            foreach (var disc in page.Discs) left = Math.Min(left, disc.X - disc.Radius);
        }
        return left;
    }

    // Forced row breaks of a measured table: whether one falls between two body rows, and whether
    // the first body row breaks before itself or the last row after itself.
    private static (bool Inner, bool First, bool Last) RowBreaks(MeasuredTable table)
    {
        var firstBody = table.BodyStart;
        var bodyEnd = table.BodyEnd;
        var inner = false;
        for (var i = firstBody; i < bodyEnd; i++)
            if (i > firstBody && table.Rows[i].BreakBefore || i < bodyEnd - 1 && table.Rows[i].BreakAfter) inner = true;
        return (inner, firstBody < bodyEnd && table.Rows[firstBody].BreakBefore,
            bodyEnd > firstBody && table.Rows[bodyEnd - 1].BreakAfter);
    }

    // The element a unit's failures name.
    private static int UnitOffset(BlockLayoutStep step) => step switch
    {
        LayoutParagraph paragraph => paragraph.Paragraph.SourceOffset,
        LayoutImage image => image.Node.SourceOffset,
        LayoutTable table => table.Node.SourceOffset,
        LayoutFlexLine line => line.Container.SourceOffset,
        LayoutColumns columns => columns.Container.SourceOffset,
        LayoutGrid grid => grid.Container.SourceOffset,
        _ => -1
    };

    // The element whose line height is largest on the line is the one to change.
    private static int TallestGlyphOffset(TextLines.Line line, int fallback)
    {
        var offset = fallback;
        var tallest = double.NegativeInfinity;
        var glyphs = line.Glyphs;
        for (var i = 0; i < glyphs.Count; i++)
        {
            var style = glyphs[i].Style;
            var height = style.AbsoluteLineHeight ?? style.FontSize * (style.HasNormalLineHeight ? 1.2 : style.LineHeight);
            if (height > tallest && glyphs[i].SourceOffset >= 0) { tallest = height; offset = glyphs[i].SourceOffset; }
        }
        // An inline image taller than every line-height is the element to change.
        if (line.Atoms is { } atoms)
            foreach (var atom in atoms)
                if (atom.Geometry.MarginHeight > tallest) { tallest = atom.Geometry.MarginHeight; offset = atom.SourceOffset; }
        return offset;
    }

    // Lays out a self-contained fragment (a flex or grid item, or the content of a multi-column
    // container) on the pages of the given options, sharing the caller's font cache and
    // display-command budget; end receives where the fragment ends. pageOffset (see LayoutCore)
    // shortens chosen pages from the top.
    internal static List<LayoutPage> LayoutFragment(DocumentRoot fragment, PdfOptions o,
        Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved, LayoutBudget budget,
        FragmentEnd end, CancellationToken cancellation, Func<int, double>? pageOffset = null)
    {
        if (fragment.MarkerStyles is null && activeMarkerStyles is not null)
            fragment.MarkerStyles = activeMarkerStyles;
        var avoidBreaks = fragment.HasBreakAvoid || HasAvoidBreak(fragment.Children);
        return LayoutCore(BlockLayout.Steps(fragment, o, cancellation, ListLayout.Prepare(fragment, o, cancellation), resolved, fragment: true),
            o, cancellation, resolved, budget, end, avoidBreaks: avoidBreaks, pageOffset: pageOffset);
    }

    private static bool HoldsBlocks(TableNode table, int rowOffset)
    {
        foreach (var row in table.Rows)
            if (row.SourceOffset == rowOffset) return TableCellBlocks.Has(row);
        return false;
    }

    private static bool HasAvoidBreak(BlockChildList children)
    {
        for (var i = 0; i < children.Count; i++)
        {
            switch (children[i])
            {
                case BlockNode block:
                    if (block.BoxStyle.AvoidBreakBefore || block.BoxStyle.AvoidBreakAfter
                        || HasAvoidBreak(block.Children))
                        return true;
                    break;
                case TableNode table:
                    if (table.BoxStyle.AvoidBreakBefore || table.BoxStyle.AvoidBreakAfter)
                        return true;
                    break;
            }
        }
        return false;
    }

    // pageOffset, the per-page content height primitive: page i's content starts pageOffset(i) below
    // the top margin, so the page holds that much less (a fragment that starts part-way down an outer
    // page, or a column shorter than the others). Such a page counts as occupied, so content that
    // does not fit it moves to the next page as it would below earlier content. Only the cursor's
    // starting position changes: continuation slices of boxes still start at the top margin, and
    // the caller clips them to the offset when it maps the pages back.
    private static List<LayoutPage> LayoutCore(IEnumerable<BlockLayoutStep> steps, PdfOptions o, CancellationToken cancellation,
        Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)>? resolved = null,
        LayoutBudget? budget = null, FragmentEnd? end = null, LinkTargets? targets = null,
        bool avoidBreaks = false, Func<int, double>? pageOffset = null, AbsoluteBoxes? absolutes = null)
    {
        var pages = new List<LayoutPage> { new() };
        resolved ??= new Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)>();
        // strut is the collapsible margin adjoining the cursor: the largest of the adjoining margins
        // (CSS 2 section 8.3.1), so siblings, a parent and its first or last child and an empty block
        // all share one. Padding and borders separate margins: a margin that padding or a border
        // keeps from collapsing with the next one is committed into the pending padding sums.
        // The top of the content on page i (the top margin unless pageOffset shortens the page).
        double PageTop(int index) => pageOffset is null ? o.MarginTop : o.MarginTop + Math.Max(0, pageOffset(index));
        var y = PageTop(0); var strut = 0d; var breakNext = false;
        // dip is the most negative of the adjoining margins (zero without one), which strut includes: adjoining
        // margins collapse to the largest positive one plus the most negative one (CSS 2.1 section 8.3.1).
        var dip = 0d;
        // How many negative margins have been joined.
        var dipped = 0;
        // Where a negative margin was joined: the page, how many boxes and images it held, the cursor and the margin.
        // Content pulled above that cursor must paint nothing but text, which is on top in any paint order.
        List<(int Page, int Boxes, int Images, int Runs, double Y, double Dip)>? pulls = null;
        // The cursor is at the top of a page an unforced break started and nothing, not even padding,
        // has been placed yet: the margins that would collapse there adjoin the break and are truncated.
        var breakTop = false;
        // Chrome's quirks mode. quirkStart: the cursor is at the start of the body or of a table cell, where
        // nothing has been placed yet and no padding or border beyond the container's own (quirkPadding)
        // lies above it; a user-agent top margin there is dropped. plainStrut is the strut without a
        // paragraph's user-agent bottom margin, which is dropped at the end of a cell.
        var quirkStart = o.QuirksMode && (end is null || end.QuirkContainer);
        var quirkPadding = 0d;
        var plainStrut = 0d;
        // The last placed text was a break-after:avoid heading. A break before the paragraph that
        // follows it would violate that avoid, which Chrome ranks below breaking its orphans.
        var followsKeptHeading = false;
        var violatedOrphansWidows = false;
        // Every line height of the current paragraph, measured before its first break is chosen.
        // One list per layout, reused by every paragraph.
        var heights = new List<double>();
        // Retain pending top padding only for still-open blocks. Closed empty
        // predecessors contribute trailing spacing; a spanning box receives
        // page-local decoration slices rather than repeating its top padding.
        var pendingTopPadding = 0d; var pendingClosedPadding = 0d;
        // A closed but still-deferred unpainted box can occupy real height
        // (minimum height/padding/margins) without advancing y or emitting a
        // drawing command. Keep this separate from an unconsumed opening
        // margin on a still-open ancestor; only the former justifies a page.
        var closedBoxOccupied = false;
        var opened = new List<OpenBlock>();
        // The page name of the content most recently placed; page:name forces a break when it changes.
        var currentPageName = "auto";
        // break-inside:avoid boxes are laid out where they stand and rolled back to move whole to the
        // next page when a break the browser may not make inside them happens first. Created on the
        // first such box, so documents without one allocate nothing for it.
        Stack<BlockLayoutStep>? replay = null; Stack<AvoidProbe>? probes = null; List<bool>? breakForced = null;
        BlockLayoutStep? probeStart = null; var limitWasForced = false;
        // break-before/break-after:avoid (only when the document has one): the boundaries armed since
        // the last page break, the steps processed since (to lay them out again when a unit moves), the
        // boundary probes not yet resolved, the headings the bounded heading keep handles itself, and
        // the line count of the last paragraph.
        List<AvoidProbe>? armed = null; List<BlockLayoutStep>? journal = null; List<AvoidProbe>? boundaries = null;
        List<BoxStyle>? keptHeadingBoxes = null; List<BlockLayoutStep>? look = null;
        var captureSerial = 0; var lastParagraphLines = 0;
        var contentEpoch = 0; var paintOrder = 0;
        // One delegate per layout; inline-block effects request their paint order only when they exist.
        Func<int> allocatePaintOrder = () => paintOrder++;
        // The relatively positioned boxes laid out so far and their page fragments, checked once the
        // pages are complete (CheckPositioned). Created by the first such box.
        List<PositionedRegion>? regions = null; List<RegionFragment>? fragments = null;
        // What the elements painted in layers of their own put on each page (AbsoluteBoxes.Layers).
        List<LayerFragment>? layers = null;
        budget ??= new LayoutBudget();
        void EnsureDisplayCommands(int count, int sourceOffset)
        {
            if (count > o.MaxDisplayCommands - budget.DisplayCommands)
                throw new FactsPdfException("FPDF1401", "PDF display command limit exceeded.", sourceOffset);
        }
        void ChargeDisplayCommands(int count, int sourceOffset = -1)
        {
            // Charge before retaining output, across all pages and both layout
            // entry points. Subtraction avoids overflowing at an int.MaxValue
            // limit; zero-area fragments retain their existing zero cost.
            EnsureDisplayCommands(count, sourceOffset);
            budget.DisplayCommands += count;
        }
        // One delegate per layout, not one per placed line or block.
        Action<int, int> chargeDisplayCommands = ChargeDisplayCommands;
        Action<int, int> ensureDisplayCommands = EnsureDisplayCommands;
        void PlaceLine(Line line, double x, double baseline, int sourceOffset = -1, RunKind kind = RunKind.Content)
            => AppendLine(line, x, baseline, pages[^1].Runs, chargeDisplayCommands, cancellation, sourceOffset,
                pages[^1].Images, o.PageHeight, kind, pages[^1].Discs, pages[^1], allocatePaintOrder, targets, pages.Count - 1);
        var bottom = o.PageHeight - o.MarginBottom;
        // The page limit names the element whose content needed the extra page.
        void NewPage(int sourceOffset, bool forced = false)
        {
            // Where a negative margin meets a page break Chrome's placement is not modelled.
            if (dip < 0 || dipped > 0 && forced)
                throw new FactsPdfException("FPDF1302", "A negative vertical margin next to a page break is not supported.", sourceOffset);
            if (armed is { Count: > 0 })
            {
                // Only the innermost boundary can still be untouched: any outer one has the units after
                // it on this page. A forced break is honoured over an avoid.
                if (!forced && Untouched(armed[^1])) throw new BoundaryViolation(armed[^1]);
                foreach (var done in armed) boundaries!.Remove(done);
                armed.Clear();
            }
            if (journal is not null && (probes?.Count ?? 0) == 0 && (boundaries?.Count ?? 0) == 0) journal.Clear();
            if (pages.Count >= o.MaxPages)
            {
                limitWasForced = forced;
                throw new FactsPdfException("FPDF1303", "Page limit exceeded.", sourceOffset);
            }
            breakForced?.Add(forced);
            pages.Add(new()); y = PageTop(pages.Count - 1); strut = dip = 0; closedBoxOccupied = false;
        }
        // Deferred margins on still-open ancestors must not count as page
        // content for a second explicit break on an otherwise empty page.
        // Closed empty boxes do occupy the current page even without ink.
        bool HasRetainedPageContent() => y > o.MarginTop + 0.000001
            || closedBoxOccupied
            || pages[^1].Runs.Count > 0
            || pages[^1].Discs.Count > 0
            || pages[^1].Images.Count > 0
            || pages[^1].PaintBoxes.Any(box => box.CommandCount > 0);

        bool CurrentPageOccupied() => HasRetainedPageContent()
            || pendingClosedPadding > 0;

        // The space an open block's content would start after: padding, borders, committed margins and
        // the collapsible margin.
        double Gap() => pendingTopPadding + pendingClosedPadding + strut;
        // Where the floats end that reach below the boxes they end, and the page count then.
        (double Y, int Page)? floatFloor = null;

        // Whether a margin added now would adjoin an unforced page break, where browsers truncate it.
        bool AdjoinsBreak() => breakTop && pendingTopPadding == 0 && pendingClosedPadding == 0;

        void AddMargin(double margin)
        {
            if (AdjoinsBreak()) return;
            if (margin < 0)
            {
                dipped++;
                if (pages.Count > 1 && end is null)
                    throw new FactsPdfException("FPDF1302", "A negative vertical margin after a page break is not supported.");
                (pulls ??= []).Add((pages.Count - 1, pages[^1].PaintBoxes.Count, pages[^1].Images.Count, pages[^1].Runs.Count, y, margin));
                var deeper = Math.Min(dip, margin);
                strut += deeper - dip; plainStrut += deeper - dip; dip = deeper;
            }
            else { strut = Joined(margin); plainStrut = Math.Max(plainStrut - dip, margin) + dip; }
        }
        // The pending margin joined with a margin that is not negative.
        double Joined(double margin) => Math.Max(strut - dip, margin) + dip;

        bool AtQuirkStart() => quirkStart && pendingTopPadding <= quirkPadding + 0.000001 && pendingClosedPadding == 0;

        // The top margin of a paragraph about to be placed, with the break truncation applied. A paragraph
        // with its own padding sits inside that padding, so only what lies above its box counts.
        double BeforeMargin(double margin)
        {
            var own = opened.Count > 0 && opened[^1].IsParagraph && opened[^1].ContentEpoch == contentEpoch
                && !opened[^1].TopPending;
            var ownLead = own ? opened[^1].Top + opened[^1].CommittedStrut : 0;
            return breakTop && pendingTopPadding - ownLead <= 0 && pendingClosedPadding == 0 ? 0 : margin;
        }

        // Open blocks with no padding or border above their content share the margin that collapses
        // through their top edge, so their border boxes start where that margin ends.
        void ResolveOpenTops(double top)
        {
            for (var i = 0; i < opened.Count; i++)
                if (opened[i].TopPending) opened[i] = opened[i] with { StartY = top, TopPending = false };
        }

        // A break moves the still-unplaced open blocks to the new page. Margins adjoining an unforced
        // break are truncated; after a forced break (forced: break-before or break-after) the opening
        // margins of those blocks stay, as in a browser.
        double MoveUnconsumedBlocksToNewPage(bool forced = false, bool apply = true)
        {
            // Recompute leading space from its owning scopes, not the old
            // page's aggregate. A continued painted box (and consumed scopes
            // within it) has already used its top padding on the first page.
            // A genuinely new child still moves with its own leading space.
            var leading = 0d;
            var keptStrut = 0d;
            var continuedPanel = false;
            // The margins inside a formatting-context root that moves whole do not adjoin the break.
            var insideRoot = false;
            for (var i = 0; i < opened.Count; i++)
            {
                var scope = opened[i];
                var hasText = scope.ContentEpoch != contentEpoch;
                // A minimum already occupying this page cannot restart at
                // the next paragraph's explicit break merely because the
                // containing panel is unpainted. Its occupied descendants
                // must also retain consumed top padding across the break.
                var retainOrigin = scope.HasOccupiedDescendant &&
                    (scope.Style.HasLayoutPaint || scope.MinimumOuterHeight > 0 || scope.FixedOuterHeight.HasValue || continuedPanel);
                if ((scope.Style.HasLayoutPaint || scope.MinimumOuterHeight > 0 || scope.FixedOuterHeight.HasValue) &&
                    (hasText || scope.TopConsumed || scope.HasOccupiedDescendant))
                    continuedPanel = true;
                if (hasText || scope.TopConsumed) continue;
                if (retainOrigin)
                {
                    // Remember consumption even if this page contains only
                    // an empty paragraph: EndBlock must not re-add this top.
                    if (apply) opened[i] = scope with { TopConsumed = true };
                    continue;
                }
                // Preserve M6's first-text leading-space behavior for purely
                // unpainted scopes outside any continuing painted ancestor.
                // An unconsumed first fragment retains its outside top margin
                // when moving to a fresh page; a continued fragment never does.
                var firstMargin = (forced || leading > 0 || insideRoot) && !scope.HasOccupiedDescendant ? scope.MarginTop : 0;
                keptStrut = Math.Max(keptStrut, firstMargin);
                // An empty padded descendant may occupy deferred space without
                // consuming this ancestor's own first-fragment top. Only a
                // genuinely reserved minimum (marked TopConsumed at closure)
                // or actual laid-out content can consume that opening top.
                var firstPadding = scope.Top;
                var commits = firstPadding > 0 || scope.ClosesEdges;
                if (apply) opened[i] = scope with
                {
                    CommittedStrut = commits ? keptStrut : 0,
                    StartPage = pages.Count - 1,
                    // The block now starts a fresh page: nothing on it precedes the block.
                    RunStart = 0, DiscStart = 0, ImageStart = 0, BoxStart = 0, ClipStart = 0,
                    StartY = PageTop(pages.Count - 1) + leading + keptStrut,
                    // StartPage can be rebased for an unpainted continuation.
                    // Already occupied opening margins/padding belong to their
                    // original page, even when the box has not emitted text.
                    OpeningMarginPage = scope.HasOccupiedDescendant
                        ? scope.OpeningMarginPage : pages.Count - 1,
                    // Still-unconsumed top padding moves even if a prior
                    // empty child already occupied its own box geometry.
                    OpeningPaddingPage = pages.Count - 1
                };
                // Only padding and borders separate a margin from the next one.
                if (commits)
                {
                    leading += keptStrut + firstPadding;
                    keptStrut = 0;
                    insideRoot |= scope.ClosesEdges;
                }
            }
            if (apply)
            {
                pendingTopPadding = leading;
                pendingClosedPadding = 0;
                strut = plainStrut = keptStrut; dip = 0;
                breakTop = !forced && !insideRoot;
            }
            return leading + keptStrut;
        }
        // Places one measured flex line or grid row at the cursor, after rowGap from the previous
        // row of the same container (dropped when the row starts a new page). A row of short items
        // that does not fit moves whole to the next page; any other row that does not fit is split
        // between pages as a browser fragments its items (MeasuredFlex.Split), when it can be.
        void PlaceItemRow(MeasuredFlex measured, int sourceOffset, double rowGap)
        {
            // A container without items has no line; its box keeps any minimum height.
            if (measured.Height == 0 && measured.Runs.Count == 0 && measured.PaintBoxes.Count == 0 &&
                measured.Images.Count == 0 && measured.Discs.Count == 0 && measured.Holds is null)
                return;
            if (breakNext)
            {
                if (HasRetainedPageContent())
                {
                    NewPage(sourceOffset, forced: true);
                    MoveUnconsumedBlocksToNewPage(forced: true);
                }
            }
            breakNext = false;
            var rowLead = Gap() + rowGap;
            if (y + rowLead + measured.Height > bottom + 0.000001 && CurrentPageOccupied()
                && (measured.KeepWhole || measured.Split is null))
            {
                if (!measured.KeepWhole && measured.Height <= bottom - o.MarginTop + 0.000001)
                    throw new FactsPdfException("FPDF1302",
                        "A flex or grid row that does not fit the rest of the page would be split by a browser; FactsPDF splits only rows of block and text items with start or stretch alignment, and moves rows of single short items to the next page.",
                        sourceOffset);
                NewPage(sourceOffset);
                MoveUnconsumedBlocksToNewPage();
                rowLead = Gap();
            }
            if (y + rowLead + measured.Height > bottom + 0.000001)
            {
                if (measured.Split is not { } split)
                    throw new FactsPdfException("FPDF1302",
                        "A flex or grid row and its required leading decoration cannot fit on one page, and its items cannot be split across pages.",
                        sourceOffset);
                var slices = split(Math.Max(0, bottom - y - rowLead), bottom - o.MarginTop);
                // A fixed-height box does not fragment here, so a row holding one may still not fit.
                if (y + rowLead + slices[0].Height > bottom + 0.000001)
                    throw new FactsPdfException("FPDF1302",
                        "A flex or grid row split between pages holds a box that cannot be split (a fixed height taller than the space left).",
                        sourceOffset);
                PlaceItemSlice(slices[0], rowLead);
                for (var s = 1; s < slices.Count; s++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    NewPage(sourceOffset);
                    MoveUnconsumedBlocksToNewPage();
                    var lead = Gap();
                    if (y + lead + slices[s].Height > bottom + 0.000001)
                        throw new FactsPdfException("FPDF1302",
                            "A split flex or grid row and the decoration repeated above it cannot fit on a page.", sourceOffset);
                    PlaceItemSlice(slices[s], lead);
                }
                return;
            }
            PlaceItemSlice(measured, rowLead);
        }

        // Places one row (or one page slice of a split row) at the cursor after lead.
        void PlaceItemSlice(MeasuredFlex measured, double rowLead)
        {
            ResolveOpenTops(y + rowLead);
            y += rowLead;
            breakTop = quirkStart = false;
            RecordLayoutRight(measured.LayoutRight);
            var page = pages[^1];
            var runBase = page.Runs.Count;
            var discBase = page.Discs.Count;
            var imageBase = page.Images.Count;
            var clipBase = page.Clips.Count;
            if (measured.Regions is { } itemRegions)
            {
                var effectBase = page.Effects.Count;
                foreach (var region in itemRegions)
                    page.WritableEffects.Add(region with
                    {
                        Order = region.Parent == 0 ? paintOrder++ : region.Order, Parent = region.Parent == 0 ? 0 : region.Parent + effectBase,
                        RunStart = region.RunStart + runBase, RunEnd = region.RunEnd + runBase,
                        DiscStart = region.DiscStart + discBase, DiscEnd = region.DiscEnd + discBase,
                        ImageStart = region.ImageStart + imageBase, ImageEnd = region.ImageEnd + imageBase,
                        BoxStart = region.BoxStart + page.PaintBoxes.Count, BoxEnd = region.BoxEnd + page.PaintBoxes.Count,
                        ClipStart = region.ClipStart + clipBase, ClipCount = region.ClipCount + clipBase,
                    });
            }
            foreach (var run in measured.Runs)
            {
                cancellation.ThrowIfCancellationRequested();
                page.Runs.Add(run with { Baseline = o.PageHeight - y + run.Baseline });
            }
            if (end is not null)
            {
                // A flex container's own first baseline is not always its topmost text's.
                var before = end.FirstLineBaseline;
                RecordPageRuns(runBase);
                if (!double.IsNaN(measured.FirstBaseline))
                    end.FirstLineBaseline = double.IsNaN(before) ? y + measured.FirstBaseline : before;
            }
            foreach (var box in measured.PaintBoxes)
            {
                cancellation.ThrowIfCancellationRequested();
                page.PaintBoxes.Add(box with { Top = y + box.Top, Order = paintOrder++,
                    Clip = box.Clip > 0 ? box.Clip + clipBase : 0, InItem = true });
            }
            foreach (var rowImage in measured.Images)
            {
                cancellation.ThrowIfCancellationRequested();
                page.Images.Add(rowImage with { Top = y + rowImage.Top });
            }
            foreach (var disc in measured.Discs)
            {
                cancellation.ThrowIfCancellationRequested();
                page.Discs.Add(disc with { Y = o.PageHeight - y + disc.Y });
            }
            if (measured.Clips is { Count: > 0 } measuredClips)
            {
                var clips = page.WritableClips;
                foreach (var clip in measuredClips)
                    clips.Add(FlexLayout.ShiftClip(clip, 0, y, clampTop: false,
                        runBase, discBase, imageBase, clipBase));
            }
            if (measured.Holds is { } holds)
            {
                if (end is not null) (page.Holds ??= new()).Add(holds, 0, y);
                else
                {
                    foreach (var layer in holds.Layers)
                        (layers ??= []).Add(new(layer.Layers, -1, pages.Count - 1, Area: new(layer.Left, layer.Top + y, layer.Right, layer.Bottom + y)));
                    foreach (var hold in holds.Boxes) PlaceHold(hold, pages.Count - 1, 0, y, InsideClip(), []);
                }
            }
            y += measured.Height;
            pendingTopPadding = pendingClosedPadding = strut = dip = 0;
            contentEpoch++;
            for (var i = 0; i < opened.Count; i++)
                opened[i] = opened[i] with { HasOccupiedDescendant = true };
        }
        void RecordLineBaseline(double belowTop)
        {
            if (end is null) return;
            if (double.IsNaN(end.FirstLineBaseline)) end.FirstLineBaseline = belowTop;
            end.LastLineBaseline = belowTop;
        }
        void RecordPageRuns(int fromRun)
        {
            if (end is null) return;
            var runs = pages[^1].Runs;
            for (var r = fromRun; r < runs.Count; r++)
            {
                var belowTop = o.PageHeight - runs[r].Baseline;
                if (double.IsNaN(end.FirstLineBaseline) || belowTop < end.FirstLineBaseline) end.FirstLineBaseline = belowTop;
                if (double.IsNaN(end.LastLineBaseline) || belowTop > end.LastLineBaseline) end.LastLineBaseline = belowTop;
            }
        }
        bool InsideClip()
        {
            for (var i = 0; i < opened.Count; i++) if (opened[i].ClipX && opened[i].ClipY) return true;
            return false;
        }
        // Lays out and places a box that waited for its containing block to land on the page, at dx and dy from
        // where it was held. around: the clips around the part it was held in.
        void PlaceHold(AbsoluteHold hold, int pageIndex, double dx, double dy, bool clips, ClipRegion[] around)
        {
            cancellation.ThrowIfCancellationRequested();
            var box = FlexLayout.MeasureAbsolute(hold.Box, hold.Width, hold.Height, hold.ContentLeft, hold.ContentWidth, o, resolved, budget, cancellation);
            ClipRegion[] inside = hold.Clips is { } own ? [.. Array.ConvertAll(own, clip => clip with { X = clip.X + dx, Top = clip.Top + dy }), .. around] : around;
            PlaceAbsolute(hold.Box, box, pageIndex, hold.X + dx, hold.Top + dy, clips, inside);
        }
        // Places a laid-out absolutely positioned box on a page, its containing block's padding box at x and top, as a
        // region painted above the in-flow content. clips: whether an open or closing box cuts off what overflows it.
        // around: the clips of the boxes already closed around it, innermost first.
        void PlaceAbsolute(AbsoluteBox absolute, PlacedAbsolute box, int pageIndex, double x, double areaTop, bool clips, ClipRegion[] around)
        {
            var page = pages[pageIndex];
            var (unit, top) = (box.Unit, areaTop + box.Top);
            clips |= Array.Exists(around, clip => clip.ClipX && clip.ClipY);
            if (unit.Runs.Count + unit.PaintBoxes.Count + unit.Images.Count + unit.Discs.Count == 0)
            {
                PlaceInner();
                return;
            }
            if (!clips && !box.Effects.HasTransform)
            {
                var ink = Ink.Empty;
                foreach (var run in unit.Runs) ink = ink.Union(RunInk(run, 0));
                foreach (var part in unit.PaintBoxes) ink = ink.Union(new(part.X, part.Top, part.X + part.Width, part.Top + part.Height));
                foreach (var image in unit.Images) ink = ink.Union(ImageInk(image));
                foreach (var disc in unit.Discs) ink = ink.Union(DiscInk(disc, 0));
                if (!ink.IsEmpty && top + ink.Bottom > bottom + 0.01)
                    throw new FactsPdfException("FPDF1302",
                        "An absolutely positioned box that reaches past the bottom edge of the page area is not supported.", absolute.SourceOffset);
                // Past the right edge it is layout overflow like any block's: Chrome shrinks the page to fit it.
                // A fixed box, or ink past the box's own edge (a shadow is not layout overflow, overflowing text is), is not modelled.
                var (edge, reach) = (o.MarginLeft + o.ContentWidth + 0.01, x + box.Left + box.Width);
                if (!ink.IsEmpty && x + ink.Right > edge && (absolute.Fixed || x + ink.Right > reach + 0.01))
                    throw new FactsPdfException("FPDF1302",
                        "An absolutely positioned box whose content reaches past the right edge of the page area is not supported.", absolute.SourceOffset);
                if (reach > edge && !absolute.Fixed && reach > page.LayoutRight) page.LayoutRight = reach;
            }
            var (runBase, discBase, imageBase, boxBase, clipBase) =
                (page.Runs.Count, page.Discs.Count, page.Images.Count, page.PaintBoxes.Count, page.Clips.Count);
            foreach (var run in unit.Runs) page.Runs.Add(run with { X = run.X + x, Baseline = o.PageHeight - top + run.Baseline });
            foreach (var part in unit.PaintBoxes)
                page.PaintBoxes.Add(part with { X = part.X + x, Top = part.Top + top, Order = paintOrder++, Clip = part.Clip > 0 ? part.Clip + clipBase : 0, InItem = true });
            foreach (var image in unit.Images) page.Images.Add(image with { X = image.X + x, Top = image.Top + top });
            foreach (var disc in unit.Discs) page.Discs.Add(disc with { X = disc.X + x, Y = o.PageHeight - top + disc.Y });
            if (unit.Clips is { Count: > 0 } unitClips)
                foreach (var clip in unitClips)
                    page.WritableClips.Add(FlexLayout.ShiftClip(clip, x, top, clampTop: false, runBase, discBase, imageBase, clipBase));
            PdfMatrix? matrix = null;
            if (box.Effects.HasTransform)
            {
                var (topDown, pdf) = CssEffects.Resolve(box.Effects, x + box.Left, areaTop + box.BorderTop, box.Width, box.Height, o.PageHeight, absolute.SourceOffset);
                matrix = pdf;
                CheckTransformed(page, topDown, runBase, discBase, imageBase, boxBase, absolute.SourceOffset);
            }
            page.WritableEffects.Add(new(box.Effects.Alpha, matrix, AbsoluteOrder + absolute.Rank, absolute.SourceOffset, runBase, page.Runs.Count,
                discBase, page.Discs.Count, imageBase, page.Images.Count, boxBase, page.PaintBoxes.Count, page.Clips.Count)
                { ClipStart = clipBase, Absolute = absolute });
            var id = page.Effects.Count;
            foreach (var region in unit.Regions ?? [])
                page.WritableEffects.Add(region with
                {
                    Parent = region.Parent + id,
                    RunStart = region.RunStart + runBase, RunEnd = region.RunEnd + runBase,
                    DiscStart = region.DiscStart + discBase, DiscEnd = region.DiscEnd + discBase,
                    ImageStart = region.ImageStart + imageBase, ImageEnd = region.ImageEnd + imageBase,
                    BoxStart = region.BoxStart + boxBase, BoxEnd = region.BoxEnd + boxBase,
                    ClipStart = region.ClipStart + clipBase, ClipCount = region.ClipCount + clipBase,
                });
            foreach (var clip in around)
            {
                var clipId = page.Clips.Count + 1;
                for (var c = clipBase; c < page.Clips.Count; c++)
                    if (page.Clips[c].Parent == 0) page.Clips[c].Parent = clipId;
                page.WritableClips.Add(new(clip.X, clip.Top, clip.Width, clip.Height, clip.ClipX, clip.ClipY,
                    runBase, page.Runs.Count, discBase, page.Discs.Count, imageBase, page.Images.Count, clip.Radii, clip.Outline));
                for (var b = boxBase; b < page.PaintBoxes.Count; b++)
                    if (page.PaintBoxes[b].Clip == 0) page.PaintBoxes[b] = page.PaintBoxes[b] with { Clip = clipId };
            }
            PlaceInner();

            // The boxes whose containing block is, or lies in, this one.
            void PlaceInner()
            {
                foreach (var hold in unit.Holds?.Boxes ?? []) PlaceHold(hold, pageIndex, x, top, clips, around);
            }
        }
        // The absolutely positioned boxes of a closing block, which its finished padding box places.
        void PlaceAbsolutes(OpenBlock scope, List<AbsoluteBox> boxes, double paddingBottom, double minimumExtra, bool emptyMargins)
        {
            if (scope.StartPage != pages.Count - 1)
                throw new FactsPdfException("FPDF1202",
                    "An absolutely positioned box whose containing block spans pages is not supported; keep the containing block on one page (break-inside:avoid).",
                    boxes[0].SourceOffset);
            // Its margins collapse with those of what follows, which moves it.
            if (emptyMargins)
                throw new FactsPdfException("FPDF1202",
                    "An absolutely positioned box in an empty containing block without a height, padding or border is not supported; give the containing block a height.",
                    boxes[0].SourceOffset);
            var style = scope.Style;
            var (left, right) = (style.BorderLeft.EffectiveWidth, style.BorderRight.EffectiveWidth);
            var top = scope.StartY + style.BorderTop.EffectiveWidth;
            var finish = Math.Max(scope.StartY + scope.Top, y + pendingTopPadding + pendingClosedPadding) + paddingBottom + minimumExtra;
            if (scope.FixedOuterHeight is { } fixedHeight) finish = Math.Max(finish, scope.StartY + fixedHeight);
            var width = Math.Max(0, scope.Width - left - right);
            var height = Math.Max(0, finish - style.BorderBottom.EffectiveWidth - top);
            var percent = style.PaddingLeft.IsPercent || style.PaddingRight.IsPercent;
            var clips = scope.ClipX && scope.ClipY || InsideClip();
            foreach (var absolute in boxes)
            {
                var hold = new AbsoluteHold(absolute, scope.X + left, top, width, height, percent ? double.NaN : style.PaddingLeft.Value,
                    percent ? width : Math.Max(0, width - style.PaddingLeft.Value - style.PaddingRight.Value));
                if (end is not null) (pages[^1].Holds ??= new()).Boxes.Add(hold);
                else PlaceHold(hold, pages.Count - 1, 0, 0, clips, []);
            }
        }
        // Those placed in the page area, once every page is laid out: on the first page, or on each one if fixed.
        void PlacePageAbsolutes(AbsoluteBoxes boxes)
        {
            // The initial containing block is the page area cut down to whole CSS pixels, where the flow's is rounded up.
            var width = Math.Floor((o.ContentWidth - o.AreaRounding.Width) / 0.75 + 0.001) * 0.75;
            var height = Math.Floor((o.ContentHeight - o.AreaRounding.Height) / 0.75 + 0.001) * 0.75;
            foreach (var absolute in boxes.OnPage)
            {
                var box = FlexLayout.MeasureAbsolute(absolute, width, height, 0, o.ContentWidth, o, resolved, budget, cancellation);
                for (var p = 0; p < (absolute.Fixed ? pages.Count : 1); p++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    // Every page keeps a copy of the box, with the parts that paint nothing.
                    var unit = box.Unit;
                    if (p > 0) ChargeDisplayCommands(Math.Max(unit.Charged, 1 + unit.Runs.Count + unit.PaintBoxes.Count + unit.Images.Count
                        + unit.Discs.Count + (unit.Clips?.Count ?? 0) + (unit.Regions?.Count ?? 0)), absolute.SourceOffset);
                    PlaceAbsolute(absolute, box, p, o.MarginLeft, o.MarginTop, clips: false, []);
                }
            }
        }
        // The innermost room the paragraph's lines may use before a clipping fixed-height ancestor cuts them off.
        double ClipBottomLimit()
        {
            var limit = double.PositiveInfinity;
            for (var i = 0; i < opened.Count; i++)
                if (opened[i].ClipY && (opened[i].FixedOuterHeight ?? opened[i].MaximumCap) is { } height && !opened[i].TopPending)
                {
                    // overflow-clip-margin moves the bottom clip edge of an overflow:clip axis (see ClipShape).
                    var style = opened[i].Style;
                    var margin = style.OverflowClipMargin;
                    var bottomBorder = style.BorderBottom.EffectiveWidth;
                    var extension = style.OverflowY != OverflowKind.Clip ? 0 : margin.Box switch
                    {
                        ClipMarginBox.BorderBox => bottomBorder,
                        ClipMarginBox.ContentBox => -Math.Max(0, opened[i].BottomEdges - bottomBorder),
                        _ => 0
                    } + margin.Length;
                    limit = Math.Min(limit, opened[i].StartY + height - opened[i].BottomEdges + extension);
                }
            return limit;
        }
        // A marker belongs to its list item, not to a box of the item that opened before the marker hung on the box's
        // first line: such a box neither clips nor moves it, so what it holds starts after the marker.
        void ReleaseMarkers(ListMarker marker, int runStart, int discStart)
        {
            var innermost = marker.SourceOffset;
            for (var i = 0; i < opened.Count; i++)
            {
                var scope = opened[i];
                if (scope.SourceOffset <= innermost || scope.StartPage != pages.Count - 1
                    || scope.RunStart != runStart || scope.DiscStart != discStart) continue;
                opened[i] = scope with { RunStart = pages[^1].Runs.Count, DiscStart = pages[^1].Discs.Count };
            }
        }
        // Clips what a closing overflow box holds to its padding box, one region per page it spans.
        void ApplyClip(OpenBlock scope, double paddingBottom, double minimumExtra)
        {
            var finalPage = pages.Count - 1;
            var minimumEnd = scope.StartPage == finalPage ? scope.StartY + scope.Top : o.MarginTop;
            var finish = Math.Max(minimumEnd, y + pendingTopPadding + pendingClosedPadding) + paddingBottom + minimumExtra;
            if (scope.FixedOuterHeight is { } fixedHeight && scope.StartPage == finalPage) finish = Math.Max(finish, scope.StartY + fixedHeight);
            var style = scope.Style;
            var borderLeft = style.BorderLeft.EffectiveWidth; var borderRight = style.BorderRight.EffectiveWidth;
            for (var p = scope.StartPage; p <= finalPage; p++)
            {
                var first = p == scope.StartPage; var last = p == finalPage;
                var page = pages[p];
                var top = (first ? scope.StartY + style.BorderTop.EffectiveWidth : o.MarginTop);
                var end = (last ? finish - style.BorderBottom.EffectiveWidth : bottom);
                var x = scope.X + borderLeft; var width = Math.Max(0, scope.Width - borderLeft - borderRight);
                var runStart = first ? scope.RunStart : 0; var discStart = first ? scope.DiscStart : 0;
                var imageStart = first ? scope.ImageStart : 0; var boxStart = first ? scope.BoxStart : 0;
                var empty = page.Runs.Count == runStart && page.Discs.Count == discStart && page.Images.Count == imageStart
                    && page.PaintBoxes.Count == boxStart;
                if (empty && page.Holds is null) continue;
                var (clipX, clipTop, clipWidth, clipEnd, radii) = ClipShape(scope, x, top, width, end, first, last);
                var region = new ClipRegion(clipX, clipTop, clipWidth, Math.Max(0, clipEnd - clipTop), scope.ClipX, scope.ClipY,
                    runStart, page.Runs.Count, discStart, page.Discs.Count, imageStart, page.Images.Count, radii);
                page.Holds?.Clip(region, scope.SourceOffset);
                if (empty) continue;
                var id = page.Clips.Count + 1;
                var clipStart = first ? scope.ClipStart : 0;
                for (var c = clipStart; c < page.Clips.Count; c++)
                    if (page.Clips[c].Parent == 0) page.Clips[c].Parent = id;
                page.WritableClips.Add(region);
                for (var b = boxStart; b < page.PaintBoxes.Count; b++)
                    if (page.PaintBoxes[b].Clip == 0) page.PaintBoxes[b] = page.PaintBoxes[b] with { Clip = id };
                // An axis that computes to auto draws a scrollbar once its content overflows.
                if (scope.AutoX)
                {
                    for (var r = runStart; r < page.Runs.Count; r++)
                        if (page.Runs[r].X + page.Runs[r].Width > x + width + 0.01)
                            throw new FactsPdfException("FPDF1201", "A box that scrolls (overflow:auto, or hidden beside a visible axis) prints a scrollbar when its content overflows; not supported.", scope.SourceOffset);
                    for (var b = boxStart; b < page.PaintBoxes.Count; b++)
                        if (page.PaintBoxes[b].X + page.PaintBoxes[b].Width > x + width + 0.01)
                            throw new FactsPdfException("FPDF1201", "A box that scrolls (overflow:auto, or hidden beside a visible axis) prints a scrollbar when its content overflows; not supported.", scope.SourceOffset);
                }
            }
        }
        // The clip rectangle of one page fragment of an overflow box (Chrome reference pack c11): the padding box,
        // moved to the box overflow-clip-margin names and outset by its length on each axis that computes to clip
        // (hidden ignores it), with the border radii of that box when both axes clip (one clipping axis clips
        // to straight edges). Only the first fragment has the top corners and only the last the bottom ones.
        (double X, double Top, double Width, double End, CornerRadii Radii) ClipShape(OpenBlock scope,
            double x, double top, double width, double end, bool first, bool last)
        {
            var style = scope.Style;
            double bLeft = style.BorderLeft.EffectiveWidth, bRight = style.BorderRight.EffectiveWidth;
            double bTop = style.BorderTop.EffectiveWidth, bBottom = style.BorderBottom.EffectiveWidth;
            double pTop = Math.Max(0, scope.Top - bTop), pBottom = Math.Max(0, scope.BottomEdges - bBottom);
            var margin = style.OverflowClipMargin;
            var marginX = style.OverflowX == OverflowKind.Clip;
            var marginY = style.OverflowY == OverflowKind.Clip;
            var applies = marginX || marginY;
            double pLeft = 0, pRight = 0;
            if (applies && margin.Box == ClipMarginBox.ContentBox)
            {
                if (style.PaddingLeft.IsPercent || style.PaddingRight.IsPercent)
                    throw new FactsPdfException("FPDF1201",
                        "overflow-clip-margin:content-box with a percentage horizontal padding is not supported.", scope.SourceOffset);
                pLeft = style.PaddingLeft.Value; pRight = style.PaddingRight.Value;
            }
            // How far the reference box lies outside the padding box on each side, plus the length.
            double Side(double border, double padding) => !applies ? 0 : margin.Box switch
            {
                ClipMarginBox.BorderBox => border,
                ClipMarginBox.ContentBox => -padding,
                _ => 0
            } + margin.Length;
            double left = marginX ? Side(bLeft, pLeft) : 0, right = marginX ? Side(bRight, pRight) : 0;
            double above = marginY && first ? Side(bTop, pTop) : 0, below = marginY && last ? Side(bBottom, pBottom) : 0;
            var radii = default(CornerRadii);
            if (scope.ClipX && scope.ClipY && style.HasRoundedCorners)
            {
                if (style.Corners!.HasPercent && !(first && last)) throw PdfRoundedBox.PercentAcrossPages(scope.SourceOffset);
                // The outer radius less the border (padding box), and less the padding too (content box), then
                // plus the margin length; never negative.
                double borderBoxWidth = width + bLeft + bRight, borderBoxHeight = end - top + (first ? bTop : 0) + (last ? bBottom : 0);
                var outer = style.Corners.Resolve(borderBoxWidth, borderBoxHeight).Keep(true, first, true, last).Fit(borderBoxWidth, borderBoxHeight);
                var shift = applies ? margin.Length : 0;
                double Inner(double radius, double border, double padding) => Math.Max(0, radius - (!applies || margin.Box == ClipMarginBox.PaddingBox
                    ? border : margin.Box == ClipMarginBox.ContentBox ? border + padding : 0) + (radius > 0 ? shift : 0));
                radii = new(
                    Inner(outer.TopLeftX, bLeft, pLeft), Inner(outer.TopLeftY, bTop, pTop),
                    Inner(outer.TopRightX, bRight, pRight), Inner(outer.TopRightY, bTop, pTop),
                    Inner(outer.BottomRightX, bRight, pRight), Inner(outer.BottomRightY, bBottom, pBottom),
                    Inner(outer.BottomLeftX, bLeft, pLeft), Inner(outer.BottomLeftY, bBottom, pBottom));
            }
            return (x - left, top - above, Math.Max(0, width + left + right), end + below, radii);
        }
        // Records the stacking context of a closing box with opacity below 1 or a transform: one region per
        // page it spans, holding everything the box painted there (see EffectRegion). A transform applies to
        // the whole border box, so a transformed box must sit on one page.
        void AddEffectRegions(OpenBlock scope, double paddingBottom, double minimumExtra)
        {
            var effects = scope.Style.Effects;
            var finalPage = pages.Count - 1;
            if (effects.HasTransform && scope.StartPage != finalPage)
                throw new FactsPdfException("FPDF1302",
                    "A transformed box cannot span pages: Chrome transforms the box's page fragments, which is not supported; keep it on one page (break-inside:avoid).",
                    scope.SourceOffset);
            var minimumEnd = scope.StartPage == finalPage ? scope.StartY + scope.Top : o.MarginTop;
            var finish = Math.Max(minimumEnd, y + pendingTopPadding + pendingClosedPadding) + paddingBottom + minimumExtra;
            for (var p = scope.StartPage; p <= finalPage; p++)
            {
                var first = p == scope.StartPage; var last = p == finalPage;
                var page = pages[p];
                var runStart = first ? scope.RunStart : 0; var discStart = first ? scope.DiscStart : 0;
                var imageStart = first ? scope.ImageStart : 0; var boxStart = first ? scope.BoxStart : 0;
                if (page.Runs.Count == runStart && page.Discs.Count == discStart && page.Images.Count == imageStart
                    && page.PaintBoxes.Count == boxStart) continue;
                PdfMatrix? matrix = null;
                if (effects.HasTransform)
                {
                    var top = first ? scope.StartY : o.MarginTop;
                    var end = last ? finish : bottom;
                    // A relatively positioned box has already been moved by its offset (PlaceRelative), and
                    // its transform origin moves with it, as in Chrome.
                    var (dx, dy) = scope.Relative is { Moves: true } shift ? (shift.Dx, shift.Dy) : (0d, 0d);
                    var (topDown, pdf) = CssEffects.Resolve(effects, scope.X + dx, top + dy, scope.Width, Math.Max(0, end - top), o.PageHeight, scope.SourceOffset);
                    matrix = pdf;
                    CheckTransformed(page, topDown, runStart, discStart, imageStart, boxStart, scope.SourceOffset);
                }
                var region = new EffectRegion(effects.Alpha, matrix, scope.Order, scope.SourceOffset,
                    runStart, page.Runs.Count, discStart, page.Discs.Count, imageStart, page.Images.Count,
                    boxStart, page.PaintBoxes.Count, page.Clips.Count) { ClipStart = first ? scope.ClipStart : 0 };
                var id = page.Effects.Count + 1;
                foreach (var inner in page.Effects)
                    if (inner.Parent == 0 && inner.RunStart >= runStart && inner.DiscStart >= discStart
                        && inner.ImageStart >= imageStart && inner.BoxStart >= boxStart)
                        inner.Parent = id;
                page.WritableEffects.Add(region);
            }
        }
        // A transformed box's links would need transformed annotation rectangles, and content it moves off
        // the sheet or past the right edge of the page area (where Chrome would print the page scaled down)
        // is not supported. Text extends from a font size above its baseline to a third of it below.
        void CheckTransformed(LayoutPage page, PdfMatrix m, int runStart, int discStart, int imageStart, int boxStart, int sourceOffset)
        {
            var (minX, minY, maxX, maxY) = (double.PositiveInfinity, double.PositiveInfinity, double.NegativeInfinity, double.NegativeInfinity);
            void Corner(double px, double py)
            {
                var (tx, ty) = m.Apply(px, py);
                minX = Math.Min(minX, tx); maxX = Math.Max(maxX, tx);
                minY = Math.Min(minY, ty); maxY = Math.Max(maxY, ty);
            }
            void Include(double left, double top, double width, double height)
            {
                Corner(left, top); Corner(left + width, top);
                Corner(left, top + height); Corner(left + width, top + height);
            }
            for (var i = runStart; i < page.Runs.Count; i++)
            {
                var run = page.Runs[i];
                if (run.Style.LinkUri is not null)
                    throw new FactsPdfException("FPDF1201", "Links inside a transformed box are not supported.", sourceOffset);
                var size = run.Style.FontSize;
                Include(run.X, o.PageHeight - run.Baseline - size, run.Width, size * 4 / 3);
            }
            for (var i = discStart; i < page.Discs.Count; i++)
            {
                var disc = page.Discs[i];
                Include(disc.X - disc.Radius, o.PageHeight - disc.Y - disc.Radius, 2 * disc.Radius, 2 * disc.Radius);
            }
            for (var i = imageStart; i < page.Images.Count; i++)
            {
                var image = page.Images[i];
                if (image.LinkUri is not null)
                    throw new FactsPdfException("FPDF1201", "Links inside a transformed box are not supported.", sourceOffset);
                Include(image.X, image.Top, image.Width, image.Height);
            }
            for (var i = boxStart; i < page.PaintBoxes.Count; i++)
            {
                var box = page.PaintBoxes[i];
                if (box.Width > 0 && box.Height > 0) Include(box.X, box.Top, box.Width, box.Height);
            }
            if (double.IsPositiveInfinity(minX)) return;
            if (minX < -0.01 || minY < -0.01 || maxY > o.PageHeight + 0.01)
                throw new FactsPdfException("FPDF1302", "A transform moves content off the PDF page.", sourceOffset);
            if (maxX > o.PageWidth - o.MarginRight + 0.01)
                throw new FactsPdfException("FPDF1302",
                    "A transform moves content past the right edge of the page area, where Chrome prints the page scaled down; not supported.", sourceOffset);
        }
        // Clips everything a box paints (its own background and border, its descendants' ink and its runs,
        // discs and images) to its resolved CSS clip-path basic shape. The active shapes are supported on a
        // single page-flow box; a spanning box needs per-fragment clip coordinates that are not modelled.
        void ApplyClipPath(OpenBlock scope, double paddingBottom, double minimumExtra)
        {
            if (scope.Style.ClipPath is not { } spec) return;
            var finalPage = pages.Count - 1;
            if (scope.StartPage != finalPage)
                throw new FactsPdfException("FPDF1201",
                    "clip-path on a box spanning pages is not supported; keep the clipped box on one page.", scope.SourceOffset);
            var page = pages[finalPage];
            var empty = page.Runs.Count == scope.RunStart && page.Discs.Count == scope.DiscStart
                && page.Images.Count == scope.ImageStart && page.PaintBoxes.Count == scope.BoxStart;
            if (empty && page.Holds is null) return;
            var minimumEnd = scope.StartY + scope.Top;
            var finish = Math.Max(minimumEnd, y + pendingTopPadding + pendingClosedPadding) + paddingBottom + minimumExtra;
            if (scope.FixedOuterHeight is { } fixedHeight) finish = Math.Max(finish, scope.StartY + fixedHeight);
            var height = Math.Max(0, finish - scope.StartY);
            if (CssClipPath.ResolveOutline(spec, scope.Style, scope.Width, height) is not { } outline) return;
            var region = new ClipRegion(scope.X, scope.StartY, scope.Width, height, true, true,
                scope.RunStart, page.Runs.Count, scope.DiscStart, page.Discs.Count,
                scope.ImageStart, page.Images.Count, default, outline);
            page.Holds?.Clip(region, scope.SourceOffset);
            if (empty) return;
            var id = page.Clips.Count + 1;
            for (var c = scope.ClipStart; c < page.Clips.Count; c++)
                if (page.Clips[c].Parent == 0) page.Clips[c].Parent = id;
            page.WritableClips.Add(region);
            for (var b = scope.BoxStart; b < page.PaintBoxes.Count; b++)
                if (page.PaintBoxes[b].Clip == 0) page.PaintBoxes[b] = page.PaintBoxes[b] with { Clip = id };
        }
        // A closing position:relative box (CSS 2.1 section 9.4.3): laid out where it stands, then
        // everything it painted (its text, markers, images, boxes and clip regions) moves by its offset,
        // leaving the flow around it as it was. Its page fragments are recorded for CheckPositioned.
        void PlaceRelative(OpenBlock scope, RelativeShift relative)
        {
            var finalPage = pages.Count - 1;
            if (relative.Moves)
            {
                if (scope.StartPage != finalPage)
                    throw new FactsPdfException("FPDF1201",
                        "A relatively positioned box with a nonzero offset must fit on one page; offsetting each page fragment is not supported.",
                        scope.SourceOffset);
                var page = pages[finalPage];
                var dx = relative.Dx; var dy = relative.Dy;
                // Text baselines and marker centres are in PDF space (y up); boxes, images and clips top-down.
                for (var i = scope.RunStart; i < page.Runs.Count; i++)
                    page.Runs[i] = page.Runs[i] with { X = page.Runs[i].X + dx, Baseline = page.Runs[i].Baseline - dy };
                for (var i = scope.DiscStart; i < page.Discs.Count; i++)
                    page.Discs[i] = page.Discs[i] with { X = page.Discs[i].X + dx, Y = page.Discs[i].Y - dy };
                for (var i = scope.ImageStart; i < page.Images.Count; i++)
                    page.Images[i] = page.Images[i] with { X = page.Images[i].X + dx, Top = page.Images[i].Top + dy };
                for (var i = scope.BoxStart; i < page.PaintBoxes.Count; i++)
                    page.PaintBoxes[i] = page.PaintBoxes[i] with { X = page.PaintBoxes[i].X + dx, Top = page.PaintBoxes[i].Top + dy };
                for (var i = scope.ClipStart; i < page.Clips.Count; i++)
                    page.WritableClips[i] = page.Clips[i] with { X = page.Clips[i].X + dx, Top = page.Clips[i].Top + dy };
                for (var i = scope.LayerStart; i < (layers?.Count ?? 0); i++)
                    if (layers![i].Area is { } area)
                        layers[i] = layers[i] with { Area = new(area.Left + dx, area.Top + dy, area.Right + dx, area.Bottom + dy) };
            }
            regions ??= [];
            fragments ??= [];
            var id = regions.Count;
            regions.Add(new PositionedRegion(scope.Order, relative.NegativeZ, relative.Moves, scope.SourceOffset));
            // The positioned boxes recorded since this one opened lie inside it.
            for (var i = scope.RegionStart; i < id; i++)
                if (regions[i].Parent < 0) regions[i].Parent = id;
            for (var p = scope.StartPage; p <= finalPage; p++)
            {
                var page = pages[p];
                var first = p == scope.StartPage;
                fragments.Add(new(id, p, first ? scope.RunStart : 0, page.Runs.Count, first ? scope.DiscStart : 0, page.Discs.Count,
                    first ? scope.ImageStart : 0, page.Images.Count, first ? scope.BoxStart : 0, page.PaintBoxes.Count));
            }
        }
        // Chrome shrinks a page whose layout overflow passes the page area, painted or not: every block's
        // border box counts (not its margin), except inside a box that clips or transforms its content
        // (measured: an unpainted 400pt-wide div on a 260pt area prints scaled like a painted one;
        // width:240pt;margin-right:60pt does not shrink; overflow:hidden around it does not).
        void RecordLayoutRight(double right)
        {
            for (var i = 0; i < opened.Count; i++)
                if (opened[i].ClipX || opened[i].Style.Effects.HasTransform) return;
            if (right > pages[^1].LayoutRight) pages[^1].LayoutRight = right;
        }
        void Process(BlockLayoutStep step)
        {
            cancellation.ThrowIfCancellationRequested();
            if (step is LayoutHeadingGroup group)
            {
                if (avoidBreaks)
                    for (var i = group.Start; i < group.End; i++)
                        if (group.Children[i] is BlockNode { Name: "h1" or "h2" or "h3" or "h4" or "h5" or "h6" } heading)
                            (keptHeadingBoxes ??= []).Add(heading.BoxStyle);
                var first = (BlockNode)group.Children[group.Start];
                if (!breakNext && !first.Style.BreakBefore && CurrentPageOccupied() &&
                    HeadingKeep.ShouldMove(group, o, bottom - y, strut, pendingTopPadding, pendingClosedPadding,
                        resolved, ensureDisplayCommands, cancellation))
                {
                    NewPage(first.SourceOffset);
                    MoveUnconsumedBlocksToNewPage();
                }
                return;
            }
            if (step is BeginBlock begin)
            {
                // A previous break-after must precede a painted or
                // minimum-height successor, even when it has no text leaf.
                // Otherwise an unpainted minimum is reserved on the old page
                // and lost when the next paragraph consumes the delayed break.
                // Other unpainted containers retain paragraph-only behavior.
                // A forced section break applies to the section's first
                // border-box fragment, even when it is empty or unpainted.
                // Only real prior page content warrants an extra page: deferred
                // top margins alone cannot produce a phantom leading page.
                RecordLayoutRight(begin.X + begin.OuterWidth);
                // Named pages: a block with page:<ident> starts a new page when the current page has
                // content under another name, and the following auto sibling starts another.
                var pageName = begin.Style.PageName ?? (opened.Count > 0 ? opened[^1].PageName : "auto");
                if (!string.Equals(pageName, currentPageName, StringComparison.Ordinal))
                {
                    if (CurrentPageOccupied())
                    {
                        NewPage(begin.SourceOffset, forced: true);
                        MoveUnconsumedBlocksToNewPage(forced: true);
                    }
                    currentPageName = pageName;
                }
                var forcePanelBreak = begin.Style.BreakBefore;
                if (forcePanelBreak || breakNext && (begin.Style.HasLayoutPaint ||
                    begin.MinimumOuterHeight > 0 || begin.FixedOuterHeight.HasValue || begin.PaddingTop > 0 ||
                    begin.MarginTop > 0 || begin.TrailingSpace > 0))
                {
                    // A deferred break must precede an empty box that reserves
                    // space only through its top/bottom padding or margins.
                    // An open ancestor's unconsumed margin alone, however,
                    // does not justify an otherwise blank leading PDF page.
                    if (HasRetainedPageContent())
                    {
                        NewPage(begin.SourceOffset, forced: true);
                        MoveUnconsumedBlocksToNewPage(forced: true);
                    }
                    // If the break is suppressed on an empty page, still-open
                    // ancestor margins stay with the first visible box and its paint.
                    breakNext = false;
                }
                // A void rule or other empty decorated box must fit in one
                // page fragment. Move it with its outside top margin before
                // opening it, rather than discovering an overflow at closure.
                // Blank paragraph spacing shares the deferred preceding gap.
                // Discount only that overlap, never a fixed/minimum box height.
                double ResolveRequiredHeight() => Math.Max(Math.Max(
                    begin.RequiredRuleHeight - Math.Min(strut, begin.DeferredBlankParagraphMargin),
                    begin.MinimumOuterHeight), begin.FixedOuterHeight ?? 0);
                var requiredHeight = ResolveRequiredHeight();
                // An empty percentage-margin panel must keep its closing
                // outside margin with the same page-local box, even when
                // the box has no paint or minimum height. Otherwise it can
                // fit its opening but silently lose its trailing gap at a break.
                var completeEmptyFootprint = requiredHeight +
                    (begin.IndivisibleEmptyClosingMargin ?? 0);
                if (requiredHeight > 0 || begin.IndivisibleEmptyClosingMargin.HasValue)
                {
                    // Match the established paint-budget precedence before
                    // rejecting an oversized empty box. A zero-width/zero-paint
                    // preview must not manufacture a display command.
                    if (budget.DisplayCommands == o.MaxDisplayCommands)
                    {
                        var preview = new PaintedBox(begin.X, o.MarginTop, begin.OuterWidth,
                            requiredHeight, begin.Style, begin.TextColor, paintOrder);
                        EnsureDisplayCommands(preview.CommandCount, begin.SourceOffset);
                    }
                    var ruleGap = pendingTopPadding + pendingClosedPadding + Joined(begin.MarginTop);
                    if (y + ruleGap + completeEmptyFootprint > bottom + 0.000001 &&
                        CurrentPageOccupied())
                    {
                        NewPage(begin.SourceOffset);
                        MoveUnconsumedBlocksToNewPage();
                        ruleGap = Gap();
                        // NewPage clears the preceding gap, so its overlap no
                        // longer reduces the blank panel's fresh-page footprint.
                        requiredHeight = ResolveRequiredHeight();
                        completeEmptyFootprint = requiredHeight +
                            (begin.IndivisibleEmptyClosingMargin ?? 0);
                        if (budget.DisplayCommands == o.MaxDisplayCommands)
                        {
                            var preview = new PaintedBox(begin.X, o.MarginTop, begin.OuterWidth,
                                requiredHeight, begin.Style, begin.TextColor, paintOrder);
                            EnsureDisplayCommands(preview.CommandCount, begin.SourceOffset);
                        }
                    }
                    if (y + ruleGap + completeEmptyFootprint > bottom + 0.000001)
                        throw new FactsPdfException("FPDF1302",
                            "Empty report box and its outside spacing cannot fit on a page.", begin.SourceOffset);
                }
                // Even an empty paragraph has a bottom margin that belongs to
                // its containing block's content height, not its own border.
                if (begin.IsParagraph)
                    for (var i = 0; i < opened.Count; i++)
                        opened[i] = opened[i] with { HasParagraphDescendant = true };
                // A formatting-context root (a flex or grid container, a box with overflow:hidden or auto, or the root of a flex item's own
                // layout) keeps its children's margins inside, and so does padding or a border.
                var closesEdges = begin.Style.HasItems || begin.Style.IsScrollContainer && !begin.IsParagraph || end is not null && opened.Count == 0;
                // A flex or grid item is laid out on its own and copied into its row, which would lose
                // the record of where its relatively positioned boxes paint.
                // One that neither moves nor has a negative z-index stays where it is, and is checked
                // against the rest of its own item only (CheckPositioned runs on the item's layout).
                if (begin.Relative is { } inItem && end is not null && (inItem.Moves || inItem.NegativeZ))
                    throw new FactsPdfException("FPDF1201",
                        "position:relative with an offset or a negative z-index inside a flex or grid item is not supported.", begin.SourceOffset);
                var closesTop = begin.PaddingTop > 0 || closesEdges;
                AddMargin(begin.Style.QuirkyMarginTop && AtQuirkStart() ? 0 : begin.MarginTop);
                var start = y + pendingTopPadding + pendingClosedPadding + strut;
                var committedStrut = closesTop ? strut : 0;
                opened.Add(new(begin.PaddingTop, contentEpoch, begin.Style,
                    begin.X, begin.OuterWidth, begin.TextColor, begin.SourceOffset,
                    pages.Count - 1, start, paintOrder++, begin.IsParagraph,
                    MarginTop: begin.MarginTop, MinimumOuterHeight: begin.MinimumOuterHeight,
                    OpeningMarginPage: pages.Count - 1,
                    OpeningPaddingPage: pages.Count - 1,
                    FixedOuterHeight: begin.FixedOuterHeight,
                    TopPending: true, CommittedStrut: committedStrut,
                    ClosesEdges: closesEdges,
                    Visibility: begin.Visibility, BottomEdges: begin.BottomEdges,
                    RunStart: pages[^1].Runs.Count, DiscStart: pages[^1].Discs.Count,
                    ImageStart: pages[^1].Images.Count, BoxStart: pages[^1].PaintBoxes.Count,
                    Relative: begin.Relative, ClipStart: pages[^1].Clips.Count, RegionStart: regions?.Count ?? 0, LayerStart: layers?.Count ?? 0,
                    MaximumOuterHeight: begin.MaximumOuterHeight, PageName: pageName));
                if (closesTop)
                {
                    // Padding, a border or a formatting-context edge keeps this margin from
                    // collapsing with the first child's: the box starts below it. Like the padding,
                    // the margin stays with the open box until its first content is placed.
                    ResolveOpenTops(start);
                    pendingTopPadding += strut;
                    strut = dip = 0;
                }
                if (closesEdges) breakTop = false;
                pendingTopPadding += begin.PaddingTop;
                if (begin.Style.QuirkContainer)
                {
                    quirkStart = true;
                    quirkPadding = pendingTopPadding;
                }
                return;
            }
            if (step is EndBlock closing)
            {
                var scope = opened[^1];
                opened.RemoveAt(opened.Count - 1);
                // The margin that collapsed through an empty block's top edge lies above its box. A block
                // keeps its last child's bottom margin inside only when bottom padding, a border, a
                // height or a formatting-context edge separates the two; otherwise that margin
                // collapses out through the block's bottom edge.
                var edgeTop = y + Gap();
                var emptyMargins = scope.TopPending;
                if (scope.TopPending) scope = scope with { StartY = edgeTop, TopPending = false };
                // The target of an in-document link: Chrome's named destination is the top-left corner of
                // the element's border box (its first fragment), where the block now sits for good.
                if (targets is not null && targets.IsTarget(scope.SourceOffset))
                    targets.Place(scope.SourceOffset, scope.StartPage, scope.X, scope.StartY);
                // A max-height box whose content is taller than its maximum ends at the maximum, exactly like a
                // fixed-height box: its content overflows (or is clipped) and what follows starts below the box.
                // Chrome caps such a box even when the cap falls on an earlier page than its content's end,
                // and lets the overflow run on over the next pages while the following content stays on the
                // earlier page; that needs placement on an earlier page, which is not supported.
                if (scope.MaximumCap is { } cap && !scope.FixedOuterHeight.HasValue)
                {
                    var lastPage = pages.Count - 1;
                    var contentEnd = Math.Max(scope.StartPage == lastPage ? scope.StartY + scope.Top : o.MarginTop,
                        y + pendingTopPadding + pendingClosedPadding) + closing.PaddingBottom;
                    var natural = scope.StartPage == lastPage ? contentEnd - scope.StartY
                        : bottom - scope.StartY + (lastPage - scope.StartPage - 1) * (bottom - o.MarginTop) + contentEnd - o.MarginTop;
                    if (natural > cap + 0.000001)
                    {
                        if (scope.StartPage != lastPage)
                            throw new FactsPdfException("FPDF1302",
                                "A max-height box whose content runs onto another page cannot be capped: Chrome ends the box at its maximum and continues the overflowing content on the next page while what follows stays on the earlier page, which is not supported.",
                                scope.SourceOffset);
                        scope = scope with { FixedOuterHeight = cap };
                    }
                }
                if (!scope.IsParagraph && (closing.PaddingBottom > 0 || scope.MinimumOuterHeight > 0 ||
                    scope.FixedOuterHeight.HasValue || scope.ClosesEdges))
                {
                    ResolveOpenTops(edgeTop);
                    // The end of a quirks-mode cell drops a paragraph's user-agent bottom margin.
                    pendingClosedPadding += end is { QuirkContainer: true } && opened.Count == 0 ? Math.Min(strut, plainStrut) : strut;
                    strut = dip = 0;
                }
                // Preflight moves a short minimum-height panel to a fresh
                // page before opening. A panel that actually spans pages has
                // already occupied the bounded single-page minimum.
                var minimumExtra = 0d;
                // Fixed-height report panels intentionally do not fragment.
                // Reject oversize content before PDF emission rather than clipping.
                if (scope.FixedOuterHeight.HasValue && scope.StartPage != pages.Count - 1)
                    throw new FactsPdfException("FPDF1302",
                        "Fixed-height report panel cannot span pages.", scope.SourceOffset);
                if ((scope.MinimumOuterHeight > 0 || scope.FixedOuterHeight.HasValue) &&
                    scope.StartPage == pages.Count - 1)
                {
                    // A deferred preceding margin must be counted only once,
                    // including the opening geometry of nested empty panels.
                    var naturalEnd = Math.Max(scope.StartY + scope.Top,
                        y + pendingTopPadding + pendingClosedPadding)
                        + closing.PaddingBottom;
                    var requiredOuterHeight = Math.Max(scope.MinimumOuterHeight, scope.FixedOuterHeight ?? 0);
                    if (scope.FixedOuterHeight.HasValue &&
                        naturalEnd > scope.StartY + requiredOuterHeight + 0.000001)
                    {
                        // Content taller than the box overflows it (or is clipped to it); what follows starts
                        // below the box, not below the content. A scrolling box would print a scrollbar.
                        if (scope.AutoY && scope.ClipY)
                            throw new FactsPdfException("FPDF1201", "A box that scrolls (overflow:auto, or hidden beside a visible axis) prints a scrollbar when its content overflows; not supported.", scope.SourceOffset);
                        y = scope.StartY + requiredOuterHeight - closing.PaddingBottom;
                        pendingTopPadding = pendingClosedPadding = 0;
                        naturalEnd = scope.StartY + requiredOuterHeight;
                    }
                    minimumExtra = Math.Max(0, scope.StartY + requiredOuterHeight - naturalEnd);
                }
                if (end is not null && opened.Count == 0)
                {
                    // The fragment's root box ends at its border-box bottom, painted or not,
                    // with the same geometry the paint below would use.
                    end.RootBlockEnd = Math.Max(scope.StartPage == pages.Count - 1 ? scope.StartY + scope.Top : o.MarginTop,
                        y + pendingTopPadding + pendingClosedPadding) + closing.PaddingBottom + minimumExtra;
                }
                if (minimumExtra > 0)
                {
                    // This empty minimum has reserved real space after the
                    // ancestors' opening padding. That opening geometry now
                    // belongs to this physical page, despite the absence of a
                    // text run; do not carry it into an empty continuation.
                    for (var i = 0; i < opened.Count; i++)
                        opened[i] = opened[i] with { TopConsumed = true };
                }
                if (closing.Absolutes is { } placed) PlaceAbsolutes(scope, placed, closing.PaddingBottom, minimumExtra, emptyMargins && closing.PaddingBottom + minimumExtra == 0);
                if (scope.ClipX || scope.ClipY) ApplyClip(scope, closing.PaddingBottom, minimumExtra);
                var emittedPaint = false;
                if (scope.Style.HasPaint)
                {
                    var finalPage = pages.Count - 1;
                    // A paint-only outline must not promote an otherwise valid
                    // empty/padded panel into an extra page. The unpainted panel
                    // can consume its deferred padding within the physical
                    // sheet's bottom margin (its outline is cut off at the sheet's
                    // edge, as Chrome prints it); ordinary filled/bordered boxes
                    // keep their stricter content-area bound, including all
                    // legacy failures.
                    var physicalPaintBottom = !scope.Style.HasLayoutPaint &&
                        scope.Style.Outline.EffectiveWidth > 0
                        ? o.PageHeight
                        : bottom;
                    // The first page's border-box origin and the last page's
                    // cursor use different page-local coordinate systems.
                    // Never use the first-page starting Y as a lower bound
                    // for the *last* fragment when this block spans pages.
                    var minimumEnd = scope.StartPage == finalPage
                        ? scope.StartY + scope.Top : o.MarginTop;
                    var finish = Math.Max(minimumEnd,
                        y + pendingTopPadding + pendingClosedPadding);
                    finish += closing.PaddingBottom + minimumExtra;
                    if (budget.DisplayCommands == o.MaxDisplayCommands)
                    {
                        // With no allowance left, a definitely nonzero paint
                        // command must fail before later geometry validation.
                        // Reuse actual clipped/zero-area accounting rather
                        // than treating HasPaint alone as a command. At most
                        // three shapes exist: first, last and a middle slice.
                        void CheckFragment(double top, double end, bool first, bool last)
                        {
                            var candidate = new PaintedBox(scope.X, top, scope.Width,
                                Math.Max(0, end - top), scope.Style, scope.TextColor, scope.Order,
                                IsFirstFragment: first, IsLastFragment: last);
                            ChargeDisplayCommands(candidate.CommandCount, scope.SourceOffset);
                        }
                        CheckFragment(scope.StartY, scope.StartPage == finalPage ? finish : bottom,
                            true, scope.StartPage == finalPage);
                        if (scope.StartPage < finalPage)
                            CheckFragment(o.MarginTop, finish, false, true);
                        if (finalPage - scope.StartPage > 1)
                            CheckFragment(o.MarginTop, bottom, false, false);
                    }
                    if (!double.IsFinite(finish) || finish > physicalPaintBottom + 0.000001 ||
                        // In a part laid out on its own a negative margin may pull a box above the part's top edge.
                        scope.StartY < o.MarginTop - 0.000001 && (end is null || dipped == 0) || scope.Width < 0 ||
                        scope.StartPage > finalPage || scope.StartY > bottom + 0.000001)
                        throw new FactsPdfException("FPDF1302",
                            "Decorated box fragment exceeds the usable page area.", scope.SourceOffset);

                    // The existing M7 single-page path retains exactly the
                    // same rectangle geometry and PDF bytes. Spanning boxes
                    // instead produce one bounded, page-local slice on each
                    // occupied page. No top/bottom padding or border is
                    // duplicated on continuation pages.
                    for (var pageIndex = scope.StartPage; pageIndex <= finalPage; pageIndex++)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        var isFirst = pageIndex == scope.StartPage;
                        var isLast = pageIndex == finalPage;
                        var fragmentTop = isFirst ? scope.StartY : o.MarginTop;
                        var fragmentEnd = isLast ? finish : bottom;
                        var height = Math.Max(0, fragmentEnd - fragmentTop);
                        var fragmentPaintBottom = physicalPaintBottom;
                        if (fragmentEnd < fragmentTop - 0.000001 ||
                            fragmentTop < o.MarginTop - 0.000001 && (end is null || dipped == 0) ||
                            fragmentEnd > fragmentPaintBottom + 0.000001)
                            throw new FactsPdfException("FPDF1302",
                                "Page fragment geometry exceeds the page margins.", scope.SourceOffset);
                        var painted = new PaintedBox(scope.X, fragmentTop, scope.Width, height,
                            scope.Style, scope.TextColor, scope.Order,
                            IsFirstFragment: isFirst, IsLastFragment: isLast, SourceOffset: scope.SourceOffset);
                        // Outlines are ink outside the measured box: Chrome paints one that reaches past
                        // the sheet's edge and the page cuts it off, as the PDF page does.
                        // visibility:hidden keeps the box's room but paints nothing.
                        if (scope.Visibility == TextVisibility.Visible)
                        {
                            ChargeDisplayCommands(painted.CommandCount, scope.SourceOffset);
                            pages[pageIndex].PaintBoxes.Add(painted);
                        }
                        // Only paint generated on this page can make this page
                        // occupied. An ancestor's earlier fragment cannot.
                        if (pageIndex == finalPage)
                            emittedPaint |= painted.CommandCount > 0;
                    }
                }
                if (scope.Style.ClipPath is not null)
                    ApplyClipPath(scope, closing.PaddingBottom, minimumExtra);
                if (scope.Relative is { } relative) PlaceRelative(scope, relative);
                if (scope.Style.Effects.CreatesStackingContext)
                    AddEffectRegions(scope, closing.PaddingBottom, minimumExtra);
                if (closing.Block?.Layers is { } own && end is not null)
                    for (var p = scope.StartPage; p < pages.Count; p++)
                    {
                        var (page, first, ink) = (pages[p], p == scope.StartPage, Ink.Empty);
                        for (var i = first ? scope.RunStart : 0; i < page.Runs.Count; i++) ink = ink.Union(RunInk(page.Runs[i], o.PageHeight));
                        for (var i = first ? scope.DiscStart : 0; i < page.Discs.Count; i++) ink = ink.Union(DiscInk(page.Discs[i], o.PageHeight));
                        for (var i = first ? scope.ImageStart : 0; i < page.Images.Count; i++) ink = ink.Union(ImageInk(page.Images[i]));
                        for (var i = first ? scope.BoxStart : 0; i < page.PaintBoxes.Count; i++) ink = ink.Union(BoxInk(page.PaintBoxes[i]));
                        if (!ink.IsEmpty) (page.Holds ??= new()).Layers.Add(new(own, ink.Left, ink.Top, ink.Right, ink.Bottom));
                    }
                if (absolutes is not null)
                {
                    if (closing.Block?.Layers is { } blockLayers) RecordLayers(blockLayers);
                    if (absolutes.Layers is { } layered && layered.TryGetValue(scope.SourceOffset, out var held)) RecordLayers(held);
                }
                void RecordLayers(List<(StackPlace Stack, int Offset)> painted)
                {
                    for (var p = scope.StartPage; p < pages.Count; p++)
                    {
                        var first = p == scope.StartPage;
                        (layers ??= []).Add(new(painted, scope.SourceOffset, p, first ? scope.RunStart : 0, pages[p].Runs.Count, first ? scope.DiscStart : 0, pages[p].Discs.Count,
                            first ? scope.ImageStart : 0, pages[p].Images.Count, first ? scope.BoxStart : 0, pages[p].PaintBoxes.Count));
                    }
                }
                if (scope.ContentEpoch == contentEpoch && !scope.TopConsumed)
                {
                    // No laid-out text or retained first fragment consumed
                    // this top padding. Closure now makes it trailing space.
                    pendingTopPadding = Math.Max(0, pendingTopPadding - scope.Top - scope.CommittedStrut);
                    pendingClosedPadding += scope.Top + scope.CommittedStrut;
                }
                pendingClosedPadding += closing.PaddingBottom + minimumExtra;
                var marginBeforeClosing = strut;
                AddMargin(closing.MarginBottom);
                // An unpainted empty child can still consume page geometry
                // through padding, borders or margins. If it has already
                // occupied space on a page, a painted ancestor cannot be
                // moved intact to another page before its first text line.
                // HasOccupiedDescendant is a lifetime fact used for continuation,
                // not proof of current-page occupancy after an empty page break.
                // Opening margins/padding belong only to their opening page;
                // closing padding/margins are genuinely on this page.
                var marginOnThisPage = scope.OpeningMarginPage == pages.Count - 1;
                var paddingOnThisPage = scope.OpeningPaddingPage == pages.Count - 1;
                var occupiesSpace = emittedPaint ||
                    (paddingOnThisPage && scope.Top > 0) ||
                    (marginOnThisPage && scope.MarginTop > 0) ||
                    closing.PaddingBottom > 0 || closing.MarginBottom > 0 ||
                    minimumExtra > 0 || (scope.IsParagraph && marginBeforeClosing > 0);
                if (occupiesSpace)
                {
                    closedBoxOccupied = true;
                    for (var i = 0; i < opened.Count; i++)
                        opened[i] = opened[i] with { HasOccupiedDescendant = true };
                }
                // Page break after a panel belongs after its last paint/padding
                // fragment; the next sibling consumes it exactly once.
                if (scope.Style.BreakAfter) breakNext = true;
                return;
            }
            if (step is LayoutImage image)
            {
                ChargeDisplayCommands(image.Node.CommandCount, image.Node.SourceOffset);
                if (breakNext)
                {
                    if (HasRetainedPageContent())
                    {
                        NewPage(image.Node.SourceOffset, forced: true);
                        MoveUnconsumedBlocksToNewPage(forced: true);
                    }
                }
                breakNext = false;
                AddMargin(image.MarginTop);
                var imageGap = Gap();
                if (y + imageGap + image.OuterHeight > bottom + 0.000001 && CurrentPageOccupied())
                {
                    NewPage(image.Node.SourceOffset);
                    MoveUnconsumedBlocksToNewPage();
                    AddMargin(image.MarginTop);
                    imageGap = Gap();
                }
                if (y + imageGap + image.OuterHeight > bottom + 0.000001)
                    throw new FactsPdfException("FPDF1302", "Image and required leading decoration cannot fit on a page.", image.Node.SourceOffset);
                ResolveOpenTops(y + imageGap);
                y += imageGap;
                breakTop = quirkStart = false;
                var painted = new PaintedBox(image.X, y, image.OuterWidth, image.OuterHeight,
                    image.Node.BoxStyle, image.Node.Style.Color, paintOrder++, SourceOffset: image.Node.SourceOffset);
                if (image.Node.Style.Visibility == TextVisibility.Visible)
                {
                    ChargeDisplayCommands(painted.CommandCount, image.Node.SourceOffset);
                    if (painted.CommandCount > 0) pages[^1].PaintBoxes.Add(painted);
                    if (image.Width > 0 && image.Height > 0)
                        pages[^1].Images.Add(new PlacedImage(image.Node.Image, image.ContentX, y + image.ContentTop, image.Width, image.Height, image.Node.Vector, Placement: image.Node.Placement)
                            .In(image.Node.BoxStyle, image.ContentX - image.X, image.ContentTop, image.OuterWidth, image.OuterHeight));
                }
                y += image.OuterHeight;
                pendingTopPadding = pendingClosedPadding = 0;
                strut = plainStrut = image.MarginBottom; dip = 0;
                contentEpoch++;
                followsKeptHeading = false;
                for (var i = 0; i < opened.Count; i++)
                    opened[i] = opened[i] with { HasOccupiedDescendant = true };
                return;
            }
            if (step is LayoutBarrier barrier)
            {
                // A box without height that is not collapsed through: the margins before it are placed
                // and the ones after it start anew, and its parent is no longer empty.
                var barrierGap = Gap();
                if (y + barrierGap > bottom + 0.000001 && CurrentPageOccupied())
                {
                    NewPage(barrier.SourceOffset);
                    MoveUnconsumedBlocksToNewPage();
                    barrierGap = Gap();
                }
                ResolveOpenTops(y + barrierGap);
                y += barrierGap;
                breakTop = quirkStart = false;
                pendingTopPadding = pendingClosedPadding = 0;
                strut = plainStrut = dip = 0;
                contentEpoch++;
                for (var i = 0; i < opened.Count; i++)
                    opened[i] = opened[i] with { HasOccupiedDescendant = true };
                return;
            }
            if (step is FloatFloor)
            {
                // Floats that reach below the boxes they end (CSS 2 section 10.6.3): the box around those ends
                // below the floats. On a later page the boxes have passed them.
                if (floatFloor is { } floor && floor.Page == pages.Count && floor.Y > y + Gap())
                {
                    y = floor.Y;
                    pendingTopPadding = pendingClosedPadding = strut = plainStrut = dip = 0;
                    breakTop = quirkStart = false;
                }
                floatFloor = null;
                return;
            }
            if (step is LayoutFlexLine flex)
            {
                // Flex lines (or column items) are placed unit by unit; the gap between two units
                // also stands for any empty unit between them.
                var units = FlexLayout.Measure(flex, o, resolved, budget, cancellation, out var unitGap);
                FlexLayout.OrderUnits(units, unitGap, flex.Container.SourceOffset, cancellation);
                var lead = 0d;
                // Floats that reach below the boxes they end take no room in them: the boxes end as if the floats
                // were not there, and FloatFloor tells where the floats end.
                var flow = (Y: y, Strut: strut, Dip: dip, Plain: plainStrut, Top: pendingTopPadding, Closed: pendingClosedPadding, BreakTop: breakTop, Quirk: quirkStart,
                    Epoch: contentEpoch, Page: pages.Count, Opened: flex.Below ? opened.ToArray() : null);
                for (var i = 0; i < units.Count; i++)
                {
                    if (i > 0) lead += unitGap;
                    if (FlexLayout.IsEmpty(units[i])) continue;
                    PlaceItemRow(units[i], flex.Container.SourceOffset, lead);
                    lead = 0;
                }
                if (flow.Opened is { } before)
                {
                    if (flow.Page != pages.Count)
                        throw new FactsPdfException("FPDF1302",
                            "Floats that reach below the box they end do not fit the rest of the page.", flex.Container.SourceOffset);
                    floatFloor = (y, pages.Count);
                    (y, strut, dip, plainStrut, pendingTopPadding, pendingClosedPadding, breakTop, quirkStart, contentEpoch) =
                        (flow.Y, flow.Strut, flow.Dip, flow.Plain, flow.Top, flow.Closed, flow.BreakTop, flow.Quirk, flow.Epoch);
                    for (var i = 0; i < before.Length && i < opened.Count; i++)
                        opened[i] = opened[i] with { HasOccupiedDescendant = before[i].HasOccupiedDescendant };
                }
                return;
            }
            if (step is LayoutColumns multiColumn)
            {
                // Column rows and spanners, each placed (and split between pages) like a flex line.
                foreach (var unit in FlexLayout.MeasureColumns(multiColumn, o, resolved, budget, cancellation))
                    PlaceItemRow(unit, multiColumn.Container.SourceOffset, 0);
                return;
            }
            if (step is LayoutGrid grid)
            {
                var rows = FlexLayout.MeasureGrid(grid, o, resolved, budget, cancellation, out var rowGap);
                FlexLayout.OrderUnits(rows, rowGap, grid.Container.SourceOffset, cancellation);
                var lead = 0d;
                for (var i = 0; i < rows.Count; i++)
                {
                    if (i > 0) lead += rowGap;
                    if (FlexLayout.IsEmpty(rows[i])) continue;
                    PlaceItemRow(rows[i], grid.Container.SourceOffset, lead);
                    lead = 0;
                }
                return;
            }
            if (step is LayoutTable table)
            {
                var freshSpace = new TableFreshSpace(bottom - o.MarginTop, MoveUnconsumedBlocksToNewPage(apply: false));
                MeasuredTable measured;
                try
                {
                    measured = TableLayout.Measure(table, o, resolved,
                        chargeDisplayCommands, ensureDisplayCommands, cancellation, freshSpace);
                }
                catch (FactsPdfException error)
                {
                    // Throws for a new layout when the table can be laid out as blocks instead.
                    TableAsBlocks.Request(error, table.Node, o);
                    throw;
                }
                // Auto horizontal margins take the room the table's used width leaves in its containing block.
                if (table.AutoLeftShare > 0 && table.AvailableWidth - measured.Width is > 0.000001 and var free)
                    table = table with { X = table.X + free * table.AutoLeftShare };
                if (table.RightToLeft && measured.Width > table.AvailableWidth + 0.01) throw new FactsPdfException("FPDF1201",
                    "A table wider than the right-to-left block around it overflows to the left, which is not supported.", table.Node.SourceOffset);
                // Chrome's print shrink-to-fit sees every laid-out table border box, painted or not.
                RecordLayoutRight(table.X + measured.Width);
                // The room of a hidden table is kept, but its cells' backgrounds and borders would still be painted.
                if (table.Node.Style.Visibility != TextVisibility.Visible && measured.PaintBoxes.Count > 0)
                    throw new FactsPdfException("FPDF1201",
                        "visibility:hidden on a table whose cells have backgrounds or borders is not supported.", table.Node.SourceOffset);
                // A validated but invisible table does not occupy page space.
                // Leave deferred breaks and ancestor decoration for the next
                // visible content, just as an empty undecorated block does.
                if (measured.Height == 0 && measured.Runs.Count == 0 && measured.PaintBoxes.Count == 0 && measured.Images.Count == 0)
                    return;
                // A forced break before the first body row is a break before the table, and one after
                // the last row a break after it (CSS Fragmentation 3: breaks propagate to the table's edges).
                var (rowBreaks, firstRowBreak, lastRowBreak) = RowBreaks(measured);
                if (firstRowBreak) breakNext = true;
                if (breakNext)
                {
                    if (HasRetainedPageContent())
                    {
                        NewPage(table.Node.SourceOffset, forced: true);
                        MoveUnconsumedBlocksToNewPage(forced: true);
                    }
                }
                breakNext = false;
                AddMargin(table.MarginTop);
                var tableGap = Gap();
                // A table breaks between its rows wherever the page ends: one that is shorter than a page but
                // does not fit the room left on this one keeps the rows that fit here, as in Chrome.
                if (measured.Height > bottom - o.MarginTop + 0.000001 || rowBreaks
                    || measured.CaptionBelowHeight == 0 && !table.Node.BoxStyle.AvoidBreakInside && y + tableGap + measured.Height > bottom + 0.000001 && CurrentPageOccupied())
                {
                    // Every fragment paints its own part of the table's box.
                    if (measured.HasTableBox) measured.PaintBoxes.RemoveAt(0);
                    var headerRows = measured.HeaderRows;
                    var bodyEnd = measured.BodyEnd;
                    var rowIndex = headerRows;
                    var first = true;
                    var affected = measured.Rows.Any(row => row.CanSplit || row.Cut is { Blocked: false });
                    var cursor = new TableCursor(rowIndex);
                    // How much of each rowspan cell cut by a page break the pages so far hold.
                    var rowSpans = measured.RowSpans is null ? null : new Dictionary<MeasuredRowSpan, RowSpanProgress>();
                    while (rowIndex < bodyEnd)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        var fit = TablePagination.FitRows(measured, cursor, rowSpans, affected, bottom - y - tableGap,
                            freshSpace, first, !first || !CurrentPageOccupied(), cancellation);
                        // Chrome splits a row with block content where this page ends; a row is only moved whole here.
                        // So a break before such a row has the table laid out as blocks, when it is one they reproduce.
                        var nextRow = fit.Progress ? fit.Fragment.EndRow : rowIndex;
                        if ((!fit.Progress && CurrentPageOccupied() || fit.Progress && nextRow < bodyEnd && fit.Plan?.Next.Continuation is null)
                            && HoldsBlocks(table.Node, measured.Rows[nextRow].SourceOffset))
                            TableAsBlocks.Request(table.Node, o);
                        if (!fit.Progress && CurrentPageOccupied())
                        {
                            NewPage(table.Node.SourceOffset);
                            MoveUnconsumedBlocksToNewPage();
                            if (first) AddMargin(table.MarginTop);
                            tableGap = Gap();
                            fit = TablePagination.FitRows(measured, cursor, rowSpans, affected, bottom - y - tableGap,
                                freshSpace, first, true, cancellation);
                        }
                        var (fragment, plan, pieces, progress, spanLead, footerGap) = fit;
                        if (!progress)
                            throw new FactsPdfException("FPDF1302",
                                "Table row, repeated header and required decoration cannot fit on a page.",
                                measured.Rows[rowIndex].SourceOffset);
                        ResolveOpenTops(y + tableGap);
                        y += tableGap;
                        breakTop = quirkStart = false;
                        var last = fragment.EndRow == bodyEnd;
                        // A top caption stays with the first fragment, above the table box; a bottom
                        // caption with the last, below it.
                        var captionHeight = first ? measured.CaptionHeight : 0;
                        var captionBelow = last ? measured.CaptionBelowHeight : 0;
                        var tableBoxBase = pages[^1].PaintBoxes.Count;
                        var tableBox = new PaintedBox(table.X, y + captionHeight, measured.Width,
                            (last ? fragment.Height - captionBelow : bottom - y) - captionHeight, table.Node.LayoutBox, table.Node.Style.Color,
                            paintOrder++, IsFirstFragment: first, IsLastFragment: last,
                            SourceOffset: table.Node.SourceOffset);
                        ChargeDisplayCommands(tableBox.CommandCount, table.Node.SourceOffset);
                        if (tableBox.CommandCount > 0) pages[^1].PaintBoxes.Add(tableBox);
                        if (first && measured.CaptionBelowHeight == 0)
                        {
                            // Charged when the table was measured, like its rows.
                            for (var j = 0; j < measured.CaptionRunCount; j++)
                            {
                                cancellation.ThrowIfCancellationRequested();
                                var run = measured.Runs[j];
                                pages[^1].Runs.Add(run with { X = table.X + run.X, Baseline = o.PageHeight - y + run.Baseline });
                            }
                            for (var j = 0; j < measured.CaptionBoxCount; j++)
                            {
                                var box = measured.PaintBoxes[j];
                                pages[^1].PaintBoxes.Add(box with { X = table.X + box.X, Top = y + box.Top, Order = paintOrder++ });
                            }
                        }
                        var rowTop = y + (first ? measured.Top : 0);
                        // Whether a row is already on this fragment (or the table's top edge, on the
                        // first one): only the first row of a continuation drops its border-spacing.
                        var placedAny = first;
                        // clipTop: the first row of a continuation without a repeated header, whose
                        // collapsed top border shows only below the fragment's top edge, as in Chrome.
                        void PlaceRow(MeasuredTableRow row, bool repeat, bool clipTop = false)
                        {
                            if (placedAny) rowTop += measured.Spacing;
                            placedAny = true;
                            var cuts = TableRowSpans.CutIn(pieces, measured, row);
                            var clipBase = pages[^1].Clips.Count;
                            TableRowClips rowClips = default;
                            var listedClips = measured.RowClips?.TryGetValue(row, out rowClips) == true;
                            if (rowClips.ClipCount > 0)
                            {
                                var clips = pages[^1].WritableClips;
                                for (var j = rowClips.ClipStart; j < rowClips.ClipStart + rowClips.ClipCount; j++)
                                {
                                    cancellation.ThrowIfCancellationRequested();
                                    if (repeat) ChargeDisplayCommands(1, row.SourceOffset);
                                    var clip = measured.Clips![j];
                                    if (cuts?.Find(cut => cut.Span.OwnClip == j) is { } clipped)
                                        clip = clip with { Height = Math.Max(0, clipped.Height - clipped.Span.Cell.BoxStyle.BorderTop.EffectiveWidth) };
                                    clips.Add(FlexLayout.ShiftClip(clip, table.X,
                                        rowTop - row.Top - (TableRowSpans.CutAt(cuts, RowSpanContent.Clips, j)?.Shift ?? 0), clampTop: false,
                                        pages[^1].Runs.Count - row.RunStart - TableRowSpans.LeftOut(cuts, RowSpanContent.Runs, clip.RunStart),
                                        pages[^1].Discs.Count - rowClips.DiscStart,
                                        pages[^1].Images.Count - row.ImageStart - TableRowSpans.LeftOut(cuts, RowSpanContent.Images, clip.ImageStart),
                                        clipBase - rowClips.ClipStart));
                                }
                            }
                            for (var j = row.RunStart; j < row.RunStart + row.RunCount; j++)
                            {
                                cancellation.ThrowIfCancellationRequested();
                                if (repeat) ChargeDisplayCommands(1, row.SourceOffset);
                                var cut = TableRowSpans.CutAt(cuts, RowSpanContent.Runs, j);
                                if (cut is { Whole: false }) continue;
                                var run = measured.Runs[j];
                                pages[^1].Runs.Add(run with { X = table.X + run.X,
                                    Baseline = o.PageHeight - rowTop + row.Top + run.Baseline + (cut?.Shift ?? 0) });
                            }
                            for (var j = row.BoxStart; j < row.BoxStart + row.BoxCount; j++)
                            {
                                cancellation.ThrowIfCancellationRequested();
                                var box = measured.PaintBoxes[j];
                                if (repeat) ChargeDisplayCommands(box.CommandCount, row.SourceOffset);
                                if (cuts is not null)
                                {
                                    var cut = TableRowSpans.CutAt(cuts, RowSpanContent.ImageBoxes, j);
                                    if (cut is { Whole: false }) continue;
                                    if (cut is not null) box = box with { Top = box.Top - cut.Shift };
                                    else if (cuts.Find(cut => cut.Span.BoxIndex == j) is { } own)
                                        box = box with { Height = own.Height, IsLastFragment = own.Aligned };
                                }
                                if (clipTop && box.Top < row.Top)
                                {
                                    // The continuation shows the same share of the line as the fragment before it.
                                    var cut = 2 * (row.Top - box.Top) - UpperShare(2 * (row.Top - box.Top));
                                    if (box.Height <= cut + 0.000001) continue;
                                    box = box with { Top = row.Top, Height = box.Height - cut };
                                }
                                pages[^1].PaintBoxes.Add(box with { X = table.X + box.X,
                                    Top = rowTop + box.Top - row.Top, Order = paintOrder++,
                                    Clip = box.Clip > 0 ? box.Clip - rowClips.ClipStart + clipBase : 0 });
                            }
                            for (var j = row.ImageStart; j < row.ImageStart + row.ImageCount; j++)
                            {
                                cancellation.ThrowIfCancellationRequested();
                                if (repeat) ChargeDisplayCommands(1, row.SourceOffset);
                                var cut = TableRowSpans.CutAt(cuts, RowSpanContent.Images, j);
                                if (cut is { Whole: false }) continue;
                                var cellImage = measured.Images[j];
                                pages[^1].Images.Add(cellImage with { X = table.X + cellImage.X,
                                    Top = rowTop + cellImage.Top - row.Top - (cut?.Shift ?? 0) });
                            }
                            // List markers of cells with lists: the discs whose centre lies in this row.
                            if (measured.Discs is { } tableDiscs)
                                for (var discIndex = 0; discIndex < tableDiscs.Count; discIndex++)
                                {
                                    cancellation.ThrowIfCancellationRequested();
                                    var disc = tableDiscs[discIndex];
                                    var discTop = -disc.Y;
                                    // A row with listed ranges keeps exactly its own markers, which the regions count.
                                    if (listedClips
                                        ? discIndex < rowClips.DiscStart || discIndex >= rowClips.DiscStart + rowClips.DiscCount
                                        : discTop < row.Top - 0.000001 || discTop >= row.Top + row.Height - 0.000001) continue;
                                    if (repeat) ChargeDisplayCommands(1, row.SourceOffset);
                                    pages[^1].Discs.Add(disc with { X = table.X + disc.X,
                                        Y = o.PageHeight - rowTop + row.Top + disc.Y
                                            + (TableRowSpans.CutAt(cuts, RowSpanContent.Discs, discIndex)?.Shift ?? 0) });
                                }
                            if (cuts is not null)
                                foreach (var cut in cuts)
                                    if (!cut.Whole) PlaceUnits(cut.Span.Cell, cut.StartUnit, cut.EndUnit, rowTop + cut.ContentTop, 0, cut.Shift);
                            rowTop += row.Height;
                            RecordTableBaseline(row);
                        }
                        // The rest of a rowspan cell that an earlier page cut.
                        void PlaceContinuedCell(RowSpanPiece piece)
                        {
                            var cell = piece.Span.Cell;
                            var box = new PaintedBox(table.X + cell.X, y + piece.Top, cell.Width, piece.Height, cell.BoxStyle,
                                cell.TextColor, paintOrder++, IsFirstFragment: false, IsLastFragment: piece.IsLast, SourceOffset: cell.SourceOffset);
                            ChargeDisplayCommands(box.CommandCount, cell.SourceOffset);
                            if (box.CommandCount > 0) pages[^1].PaintBoxes.Add(box);
                            PlaceUnits(cell, piece.StartUnit, piece.EndUnit, y + piece.Top + piece.ContentTop, 0, piece.Span.Shift);
                        }
                        // Lines and images [start, end) of a cell, the first at contentTop. shift: how far
                        // vertical-align moved the measured content, which a cut cell loses.
                        void PlaceUnits(MeasuredTableCell cell, int start, int end, double contentTop, int clip, double shift)
                        {
                            for (var i = start; i < end; i++)
                            {
                                cancellation.ThrowIfCancellationRequested();
                                var unit = cell.Units[i];
                                var unitTop = contentTop + unit.Top - cell.Units[start].Top;
                                for (var j = unit.RunStart; j < unit.RunStart + unit.RunCount; j++)
                                {
                                    cancellation.ThrowIfCancellationRequested();
                                    var run = measured.Runs[j];
                                    pages[^1].Runs.Add(run with { X = table.X + run.X,
                                        Baseline = run.Baseline + o.PageHeight - unitTop + unit.Top + shift });
                                }
                                for (var j = unit.LineImageStart; j < unit.LineImageStart + unit.LineImageCount; j++)
                                {
                                    cancellation.ThrowIfCancellationRequested();
                                    var inline = measured.Images[j];
                                    pages[^1].Images.Add(inline with { X = table.X + inline.X,
                                        Top = inline.Top + unitTop - unit.Top - shift });
                                }
                                if (unit.Kind != TableCellUnitKind.Image) continue;
                                for (var j = unit.ImageBoxStart; j < unit.ImageBoxStart + unit.ImageBoxCount; j++)
                                {
                                    cancellation.ThrowIfCancellationRequested();
                                    var imageBox = measured.PaintBoxes[j];
                                    pages[^1].PaintBoxes.Add(imageBox with { X = table.X + imageBox.X,
                                        Top = imageBox.Top + unitTop - unit.Top - shift, Order = paintOrder++, Clip = clip });
                                }
                                var image = measured.Images[unit.ImageIndex];
                                pages[^1].Images.Add(image with { X = table.X + image.X,
                                    Top = image.Top + unitTop - unit.Top - shift });
                            }
                        }
                        void RecordTableBaseline(MeasuredTableRow row)
                        {
                            if (end is null || !double.IsNaN(end.TableBaseline) || row.Cells.Length == 0) return;
                            var edge = double.MaxValue;
                            foreach (var cell in row.Cells) edge = Math.Min(edge, cell.BottomEdge);
                            end.TableBaseline = rowTop - edge;
                        }
                        void PlaceSlice(MeasuredTableRow row, RowFragment slice)
                        {
                            if (placedAny) rowTop += measured.Spacing;
                            placedAny = true;
                            // All shared-height cell slices precede every image
                            // decoration, even when short cells are exhausted.
                            foreach (var cell in row.Cells)
                            {
                                cancellation.ThrowIfCancellationRequested();
                                var commands = PaintedBox.CountCommands(cell.Width, slice.Height, cell.BoxStyle,
                                    slice.IsFirst, slice.IsLast);
                                var order = paintOrder++;
                                ChargeDisplayCommands(commands, cell.SourceOffset);
                                if (commands > 0)
                                    pages[^1].PaintBoxes.Add(new PaintedBox(table.X + cell.X, rowTop, cell.Width,
                                        slice.Height, cell.BoxStyle, cell.TextColor, order, slice.IsFirst, slice.IsLast,
                                        SourceOffset: cell.SourceOffset));
                            }
                            foreach (var selected in slice.Cells)
                            {
                                cancellation.ThrowIfCancellationRequested();
                                var cell = row.Cells[selected.CellIndex];
                                if (selected.StartUnit == selected.EndUnit) continue;
                                // Each fragment of a split cell clips to its own padding box.
                                var sliceClip = 0;
                                int sliceRuns = pages[^1].Runs.Count, sliceImages = pages[^1].Images.Count;
                                if (TableLayout.CellClips(cell.BoxStyle, cell.SourceOffset))
                                {
                                    pages[^1].WritableClips.Add(null!);
                                    sliceClip = pages[^1].Clips.Count;
                                }
                                PlaceUnits(cell, selected.StartUnit, selected.EndUnit, rowTop + selected.ContentTop, sliceClip, selected.Shift);
                                if (sliceClip == 0) continue;
                                var cellBox = cell.BoxStyle;
                                var clipTopEdge = slice.IsFirst ? cellBox.BorderTop.EffectiveWidth : 0;
                                var clipBottomEdge = slice.IsLast ? cellBox.BorderBottom.EffectiveWidth : 0;
                                pages[^1].WritableClips[sliceClip - 1] = new(table.X + cell.X + cellBox.BorderLeft.EffectiveWidth, rowTop + clipTopEdge,
                                    Math.Max(0, cell.Width - cellBox.BorderLeft.EffectiveWidth - cellBox.BorderRight.EffectiveWidth),
                                    Math.Max(0, slice.Height - clipTopEdge - clipBottomEdge), cellBox.ClipsX, cellBox.ClipsY,
                                    sliceRuns, pages[^1].Runs.Count, 0, 0, sliceImages, pages[^1].Images.Count);
                            }
                            rowTop += slice.Height;
                            RecordTableBaseline(row);
                        }
                        for (var h = 0; h < headerRows; h++) PlaceRow(measured.Rows[h], !first);
                        rowTop += spanLead;
                        if (pieces is not null)
                            foreach (var piece in pieces)
                            {
                                if (!piece.IsFirst) PlaceContinuedCell(piece);
                                rowSpans![piece.Span] = piece.Next(piece.IsFirst ? default : rowSpans[piece.Span]);
                            }
                        if (affected)
                        {
                            foreach (var part in plan!.Parts)
                            {
                                cancellation.ThrowIfCancellationRequested();
                                if (part.Slice is { } slice) PlaceSlice(measured.Rows[part.RowIndex], slice);
                                else PlaceRow(measured.Rows[part.RowIndex], false);
                            }
                            cursor = plan.Next;
                            rowIndex = cursor.RowIndex;
                        }
                        else
                        {
                            var fragmentStart = rowIndex;
                            for (; rowIndex < fragment.EndRow; rowIndex++)
                                PlaceRow(measured.Rows[rowIndex], false,
                                    clipTop: !first && headerRows == 0 && rowIndex == fragmentStart);
                            cursor = new(rowIndex);
                        }
                        // The repeated footer closes every fragment; its measured commands pay for the
                        // last placement, the earlier ones are charged here.
                        rowTop += footerGap;
                        for (var f = bodyEnd; f < measured.Rows.Count; f++) PlaceRow(measured.Rows[f], !last);
                        if (last && captionBelow > 0)
                        {
                            // The bottom caption below the last fragment's table box, charged when measured.
                            var captionTop = y + fragment.Height - captionBelow;
                            var tableBottom = measured.Height - measured.CaptionBelowHeight;
                            for (var j = 0; j < measured.CaptionRunCount; j++)
                            {
                                cancellation.ThrowIfCancellationRequested();
                                var run = measured.Runs[j];
                                pages[^1].Runs.Add(run with { X = table.X + run.X,
                                    Baseline = o.PageHeight - (captionTop - tableBottom) + run.Baseline });
                            }
                            for (var j = 0; j < measured.CaptionBoxCount; j++)
                            {
                                var box = measured.PaintBoxes[j];
                                pages[^1].PaintBoxes.Add(box with { X = table.X + box.X,
                                    Top = captionTop + box.Top - tableBottom, Order = paintOrder++ });
                            }
                        }
                        // Like Chrome, a collapsed table fragment that ends between rows paints the
                        // upper share of the grid line below its last row; the next fragment paints
                        // the rest under its repeated header or from its top edge. Chrome splits a
                        // collapsed border in whole CSS pixels and gives the odd one to both fragments, so
                        // a 1px line is whole at the end of one page and again at the start of the next.
                        static double UpperShare(double height) => Math.Min(height, Math.Ceiling(height / 0.75 / 2 - 0.000001) * 0.75);
                        if (!last && !affected && measured.CollapsedLines is { } collapsedLines)
                            foreach (var segment in collapsedLines[fragment.EndRow])
                            {
                                cancellation.ThrowIfCancellationRequested();
                                var half = segment with { X = table.X + segment.X,
                                    Top = rowTop + segment.Top - measured.Rows[fragment.EndRow].Top,
                                    Height = UpperShare(segment.Height), Order = paintOrder++ };
                                ChargeDisplayCommands(half.CommandCount, table.Node.SourceOffset);
                                if (half.CommandCount > 0) pages[^1].PaintBoxes.Add(half);
                            }
                        CollapsedPaintOrder.Apply(pages[^1].PaintBoxes, tableBoxBase, table.Node);
                        y += fragment.Height;
                        pendingTopPadding = pendingClosedPadding = strut = dip = 0;
                        contentEpoch++;
                        followsKeptHeading = false;
                        for (var i = 0; i < opened.Count; i++)
                            opened[i] = opened[i] with { HasOccupiedDescendant = true };
                        first = false;
                        if (!last)
                        {
                            // A fragment that ends at a row's forced break starts the next page by force.
                            var forcedRowBreak = measured.Rows[fragment.EndRow].BreakBefore
                                || fragment.EndRow > 0 && measured.Rows[fragment.EndRow - 1].BreakAfter;
                            NewPage(table.Node.SourceOffset, forced: forcedRowBreak);
                            MoveUnconsumedBlocksToNewPage(forced: forcedRowBreak);
                            tableGap = Gap();
                        }
                    }
                    strut = plainStrut = table.MarginBottom; dip = 0;
                    if (lastRowBreak) breakNext = true;
                    return;
                }
                if (y + tableGap + measured.Height > bottom + 0.000001 && CurrentPageOccupied())
                {
                    // Chrome may break between a table and its bottom caption instead of moving both.
                    if (measured.CaptionBelowHeight > 0 && y + tableGap + measured.Height - measured.CaptionBelowHeight <= bottom + 0.000001)
                        throw new FactsPdfException("FPDF1302",
                            "A caption-side:bottom caption that does not fit below its table on the page is not supported.", table.Node.SourceOffset);
                    NewPage(table.Node.SourceOffset);
                    MoveUnconsumedBlocksToNewPage();
                    AddMargin(table.MarginTop);
                    tableGap = Gap();
                }
                if (y + tableGap + measured.Height > bottom + 0.000001)
                    throw new FactsPdfException("FPDF1302", "Table and required leading decoration cannot fit on a page.", table.Node.SourceOffset);
                ResolveOpenTops(y + tableGap);
                y += tableGap;
                breakTop = quirkStart = false;
                if (end is not null && double.IsNaN(end.TableBaseline))
                    foreach (var row in measured.Rows)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        if (row.Cells.Length == 0) continue;
                        var edge = double.MaxValue;
                        foreach (var cell in row.Cells) edge = Math.Min(edge, cell.BottomEdge);
                        end.TableBaseline = y + row.Top + row.Height - edge;
                        break;
                    }
                var tableRunBase = pages[^1].Runs.Count;
                var tableClipBase = pages[^1].Clips.Count;
                if (measured.Clips is { } tableClips)
                {
                    var clips = pages[^1].WritableClips;
                    foreach (var clip in tableClips)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        clips.Add(FlexLayout.ShiftClip(clip, table.X, y, clampTop: false,
                            tableRunBase, pages[^1].Discs.Count, pages[^1].Images.Count, tableClipBase));
                    }
                }
                foreach (var run in measured.Runs)
                {
                    cancellation.ThrowIfCancellationRequested();
                    pages[^1].Runs.Add(run with { X = table.X + run.X, Baseline = o.PageHeight - y + run.Baseline });
                }
                if (end is not null) RecordPageRuns(tableRunBase);
                var tableBoxStart = pages[^1].PaintBoxes.Count;
                foreach (var box in measured.PaintBoxes)
                {
                    cancellation.ThrowIfCancellationRequested();
                    pages[^1].PaintBoxes.Add(box with { X = table.X + box.X, Top = y + box.Top, Order = paintOrder++,
                        Clip = box.Clip > 0 ? box.Clip + tableClipBase : 0 });
                }
                CollapsedPaintOrder.Apply(pages[^1].PaintBoxes, tableBoxStart, table.Node);
                foreach (var cellImage in measured.Images)
                {
                    cancellation.ThrowIfCancellationRequested();
                    pages[^1].Images.Add(cellImage with { X = table.X + cellImage.X, Top = y + cellImage.Top });
                }
                if (measured.Discs is { } cellDiscs)
                    foreach (var disc in cellDiscs)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        pages[^1].Discs.Add(disc with { X = table.X + disc.X, Y = o.PageHeight - y + disc.Y });
                    }
                y += measured.Height;
                pendingTopPadding = pendingClosedPadding = 0;
                strut = plainStrut = table.MarginBottom; dip = 0;
                contentEpoch++;
                followsKeptHeading = false;
                for (var i = 0; i < opened.Count; i++)
                    opened[i] = opened[i] with { HasOccupiedDescendant = true };
                if (lastRowBreak) breakNext = true;
                return;
            }
            var item = (LayoutParagraph)step;
            var paragraph = item.Paragraph;
            var marginBefore = paragraph.Style.QuirkyMarginBefore && AtQuirkStart() ? 0 : paragraph.Style.MarginBefore;
            // Fit failures name the list item or the paragraph's element.
            var paragraphOffset = item.Marker?.SourceOffset ?? paragraph.SourceOffset;
            // Do not allocate the next paragraph's glyph/line lists after an
            // earlier paragraph or box has used the exact command allowance.
            // Blank/whitespace/break-only paragraphs can still affect geometry
            // without emitting text commands and must retain that behavior.
            if (budget.DisplayCommands == o.MaxDisplayCommands && (item.Marker is not null || HasTextContent(paragraph, cancellation)))
                ChargeDisplayCommands(1, paragraphOffset);
            // An inside marker is the first inline content of the first line: its text with the suffix
            // space, or a symbol's advance.
            var insideMarkerInset = item.Marker is { Inside: true } inside ? inside.Lead : 0d;
            // orphans/widows (initial 2) need every line height before the first break is
            // chosen. A first wrap measures them without retaining glyphs and returns the pooled
            // wrapper before the placing wrap takes it again.
            heights.Clear();
            // Emphasis marks above the first line use the paragraph's own padding (not its border) and the margin above it, not the
            // padding of the boxes around it; what does not fit pushes the line down. A visible list marker carries
            // the emphasis too and adds the overflow a second time.
            double EmphasisRoom(double overflow, double margin)
            {
                if (overflow <= 0) return 0;
                // The box is the paragraph's own, or that of the element whose direct text this is.
                var own = opened.Count > 0 && opened[^1].ContentEpoch == contentEpoch && !opened[^1].TopPending
                    && (opened[^1].IsParagraph || opened[^1].SourceOffset == paragraph.SourceOffset);
                var room = own ? opened[^1].Top - opened[^1].Style.BorderTop.EffectiveWidth + Math.Max(opened[^1].CommittedStrut, margin) : Joined(margin);
                var extra = Math.Max(0, overflow - room);
                if (item.Marker is { } marker && marker.Text is not { Length: 0 } && marker.Style.Emphasis?.Mark is not null
                    && marker.Style.Visibility == TextVisibility.Visible)
                    extra += Math.Ceiling(overflow * PixelsPerPoint - 0.000001) / PixelsPerPoint;
                return extra;
            }
            var firstExtra = 0d; var firstOverflow = 0d;
            foreach (var measured in Wrap(paragraph, item.ContentWidth, o, resolved, cancellation,
                item.Marker, insideMarkerInset))
            {
                if (heights.Count == 0) firstExtra = EmphasisRoom(firstOverflow = EmphasisOverflow(measured), marginBefore);
                heights.Add(measured.Height + (heights.Count == 0 ? firstExtra : 0));
            }
            var control = LineBreakControl.Of(paragraph.Style);
            using var lines = Wrap(paragraph, item.ContentWidth, o, resolved, cancellation,
                item.Marker, insideMarkerInset).GetEnumerator();
            if (!lines.MoveNext())
            {
                // Empty painted/padded paragraphs still occupy box geometry
                // and can request page breaks, even without glyphs.
                if (breakNext || paragraph.Style.BreakBefore)
                {
                    if (HasRetainedPageContent())
                    {
                        NewPage(paragraphOffset, forced: true);
                        MoveUnconsumedBlocksToNewPage(forced: true);
                    }
                    // An empty paragraph consumes a preceding section boundary
                    // exactly once. Its own break-after is scheduled below.
                    breakNext = false;
                }
                marginBefore = BeforeMargin(marginBefore);
                if (opened.Count > 0 && opened[^1].IsParagraph &&
                    opened[^1].ContentEpoch == contentEpoch && !opened[^1].TopPending)
                {
                    // Padding or a border keeps this paragraph's margins from collapsing through it:
                    // its top margin only grows the one already committed above the padding.
                    var extra = Math.Max(0, marginBefore - opened[^1].CommittedStrut);
                    opened[^1] = opened[^1] with
                    {
                        StartY = opened[^1].StartY + extra, CommittedStrut = opened[^1].CommittedStrut + extra
                    };
                    pendingTopPadding += extra;
                    AddMargin(paragraph.Style.MarginAfter);
                }
                else
                {
                    // A blank, unpainted paragraph collapses through: its top and bottom margins
                    // join the neighbouring ones, so a percentage spacer loses neither.
                    AddMargin(Math.Max(marginBefore, paragraph.Style.MarginAfter));
                }
                breakNext |= paragraph.Style.BreakAfter;
                return;
            }
            if (breakNext || paragraph.Style.BreakBefore)
            {
                if (HasRetainedPageContent())
                {
                    NewPage(paragraphOffset, forced: true);
                    MoveUnconsumedBlocksToNewPage(forced: true);
                }
            }
            breakNext = false;
            // A margin adjoining an unforced page break is truncated; padding or a border above the
            // paragraph (an enclosing box's, or its own, whose margin lies outside that padding)
            // separates the two.
            marginBefore = BeforeMargin(marginBefore);
            // A paragraph with padding or a border above it keeps its margin outside that padding:
            // it only grows the margin committed there. Otherwise its margin collapses with the
            // adjoining one.
            var ownBox = opened.Count > 0 && opened[^1].IsParagraph && opened[^1].ContentEpoch == contentEpoch
                && !opened[^1].TopPending;
            var gap = ownBox
                ? Gap() + Math.Max(0, marginBefore - opened[^1].CommittedStrut)
                : pendingTopPadding + pendingClosedPadding + Joined(marginBefore);
            // A paragraph that cannot leave its orphans here moves whole, as when its first line
            // does not fit, unless the break before it would separate a kept heading.
            // The padding and border of the boxes that end with the paragraph stay with its last line, as in Chrome:
            // the line needs their room as well, unless even a fresh page could not give it.
            var closingEdges = item.ClosingEdges > 0 && heights[^1] + item.ClosingEdges <= bottom - o.MarginTop ? item.ClosingEdges : 0;
            heights[^1] += closingEdges;
            var firstNeeds = lines.Current.Height + (heights.Count == 1 ? closingEdges : 0);
            var breaksOrphans = !followsKeptHeading
                && y + gap + firstNeeds <= bottom + 0.000001
                && LineBreakControl.Fitting(heights, 0, y + gap, bottom) is var fitting
                && fitting < heights.Count && fitting < control.Orphans;
            if ((y + gap + firstNeeds > bottom + 0.000001 || breaksOrphans) && CurrentPageOccupied())
            {
                // Existing padded/painted scopes sometimes have deferred paint
                // even when no runs or boxes have been emitted yet. Preserve
                // their established move-to-fresh-page behaviour. Margins adjoining
                // this unforced break are truncated: the previous page keeps its
                // trailing margins and the new page starts with padding only.
                NewPage(paragraphOffset);
                MoveUnconsumedBlocksToNewPage();
                marginBefore = BeforeMargin(paragraph.Style.MarginBefore);
                gap = ownBox
                    ? Gap() + Math.Max(0, marginBefore - opened[^1].CommittedStrut)
                    : pendingTopPadding + pendingClosedPadding + Joined(marginBefore);
                // The break may have dropped the margin that held the marks.
                heights[0] -= firstExtra;
                firstExtra = EmphasisRoom(firstOverflow, marginBefore);
                heights[0] += firstExtra;
            }
            // A first line made taller than a page by an inline image names the image.
            if (lines.Current.Atoms is not null && lines.Current.Height > bottom - o.MarginTop)
                throw new FactsPdfException("FPDF1302", "Line height exceeds the usable page height.",
                    TallestGlyphOffset(lines.Current, paragraphOffset));
            if (gap + lines.Current.Height > bottom - o.MarginTop + 0.000001)
                throw new FactsPdfException("FPDF1302", "Paragraph margin, box padding and first line cannot fit on a page.",
                    paragraphOffset);
            if (ownBox && opened.Count > 0 && opened[^1].IsParagraph && opened[^1].ContentEpoch == contentEpoch)
                opened[^1] = opened[^1] with { StartY = y + gap - opened[^1].Top };
            ResolveOpenTops(y + gap);
            y += gap;
            breakTop = quirkStart = false;
            pendingTopPadding = 0;
            pendingClosedPadding = 0;
            contentEpoch++;
            var pendingMarker = item.Marker;
            var lineFragmentStart = 0;
            var lineIndex = 0;
            var lineFragmentEnd = LineBreakControl.FragmentEnd(heights, 0, y, bottom, control);
            var clipLimit = ClipBottomLimit();
            do
            {
                cancellation.ThrowIfCancellationRequested();
                var line = lines.Current;
                // Lines below a clipping fixed-height box are cut off, not carried onto another page.
                if (y >= clipLimit - 0.000001) break;
                if (item.Ellipsis && line.Width > item.ContentWidth - line.FirstLineIndent + 0.000001)
                    line = Ellipsize(line, item.ContentWidth - line.FirstLineIndent, o, resolved, paragraph.SourceOffset);
                if (lineIndex == 0 && firstExtra > 0)
                    line = line with { Height = line.Height + firstExtra, Ascent = line.Ascent + firstExtra };
                if (line.Height > bottom - o.MarginTop)
                    throw new FactsPdfException("FPDF1302", "Line height exceeds the usable page height.",
                        TallestGlyphOffset(line, paragraphOffset));
                if (lineIndex == lineFragmentEnd || y + line.Height > bottom + 0.000001)
                {
                    var placed = lineIndex - lineFragmentStart;
                    var remaining = heights.Count - lineIndex;
                    if ((lineFragmentStart == 0 && placed < control.Orphans) || (remaining > 0 && remaining < control.Widows))
                        violatedOrphansWidows = true;
                    NewPage(paragraphOffset);
                    lineFragmentStart = lineIndex;
                    lineFragmentEnd = LineBreakControl.FragmentEnd(heights, lineIndex, y, bottom, control);
                }
                var x = item.ContentX + LineStart(line, paragraph, item.ContentWidth);
                var baseline = o.PageHeight - y - line.Ascent;
                RecordLineBaseline(y + line.Ascent);
                // Inside markers consume first-line inline advance and end where its text starts; an
                // outside marker ends where its item's border box starts. An outer item's marker that
                // hangs on this first line of its nested list follows in the chain.
                var markerRuns = pages[^1].Runs.Count;
                var markerDiscs = pages[^1].Discs.Count;
                for (var marker = pendingMarker; marker is not null; marker = marker.Outer)
                {
                    var markerRightX = marker.Inside ? x : double.IsNaN(marker.RightX) ? item.MarkerRightX : marker.RightX;
                    var markerX = markerRightX - marker.Lead;
                    if (marker.Style.Visibility != TextVisibility.Visible || marker.Style.FontSize == 0 || marker.Text is { Length: 0 })
                    {
                        // visibility:hidden (and font-size:0, and a marker of spaces only) keeps the marker's room and paints nothing.
                    }
                    else if (marker.Text is not null)
                    {
                        // The marker string (suffix included) is one unbreakable line in its own measured
                        // box; its style already drops the item's first-line indent and text-transform.
                        var markerParagraph = new Paragraph(marker.Style, marker.SourceOffset);
                        markerParagraph.Runs.Add(new(marker.Text, marker.Style, SourceOffset: marker.SourceOffset));
                        using var markerLines = Wrap(markerParagraph, marker.Width, o, resolved, cancellation).GetEnumerator();
                        if (!markerLines.MoveNext()) throw new InvalidOperationException("Missing list marker line.");
                        PlaceLine(markerLines.Current, markerX, baseline, marker.SourceOffset, RunKind.Marker);
                    }
                    else
                    {
                        ChargeDisplayCommands(1, marker.SourceOffset);
                        var radius = marker.Width / 2;
                        pages[^1].Discs.Add(new(markerX + radius,
                            baseline + marker.Rise - radius, radius, marker.Style.TextFillColor ?? marker.Style.Color, marker.Kind, marker.SourceOffset));
                    }
                }
                if (pendingMarker is not null) ReleaseMarkers(pendingMarker, markerRuns, markerDiscs);
                pendingMarker = null;
                // Preserve the owning paragraph's source location when a
                // line exhausts the display-command budget after a vector
                // marker. Never mask the real FPDF1401 with unknown offset.
                PlaceLine(line, x, baseline, paragraph.SourceOffset);
                y += line.Height;
                lineIndex++;
            }
            while (lines.MoveNext());
            strut = paragraph.Style.MarginAfter; dip = 0; breakNext = paragraph.Style.BreakAfter;
            plainStrut = paragraph.Style.QuirkyMarginAfter ? 0 : strut;
            lastParagraphLines = lineIndex;
            followsKeptHeading = paragraph.Style.KeepWithNext;
        }

        using var source = steps.GetEnumerator();
        BlockLayoutStep? NextStep()
        {
            if (replay is { Count: > 0 }) return replay.Pop();
            return source.MoveNext() ? source.Current : null;
        }
        // A box and everything in it, up to its closing step.
        List<BlockLayoutStep> CollectBox(BlockLayoutStep first)
        {
            var group = new List<BlockLayoutStep> { first };
            var depth = first is BeginBlock ? 1 : 0;
            while (depth > 0)
            {
                var next = NextStep() ?? throw new InvalidOperationException("Unbalanced block layout steps.");
                group.Add(next);
                if (next is BeginBlock) depth++;
                else if (next is EndBlock) depth--;
            }
            return group;
        }
        AvoidProbe Capture(List<BlockLayoutStep> group, int sourceOffset)
        {
            // Pages before the outermost open block's first page are never written again.
            var firstPage = pages.Count - 1;
            for (var i = 0; i < opened.Count; i++) firstPage = Math.Min(firstPage, opened[i].StartPage);
            var counts = new int[(pages.Count - firstPage) * 5];
            for (var i = firstPage; i < pages.Count; i++)
            {
                var k = (i - firstPage) * 5;
                counts[k] = pages[i].Runs.Count; counts[k + 1] = pages[i].PaintBoxes.Count;
                counts[k + 2] = pages[i].Discs.Count; counts[k + 3] = pages[i].Images.Count;
                counts[k + 4] = pages[i].Clips.Count;
            }
            return new(group, sourceOffset)
            {
                Serial = ++captureSerial, JournalCount = journal?.Count ?? 0,
                Armed = armed is { Count: > 0 } ? armed.ToArray() : [],
                FirstPage = firstPage, Counts = counts, Opened = opened.ToArray(), PageName = currentPageName, BreakCount = breakForced!.Count,
                Commands = budget.DisplayCommands, RootBlockEnd = end?.RootBlockEnd ?? -1,
                FirstLineBaseline = end?.FirstLineBaseline ?? double.NaN,
                LastLineBaseline = end?.LastLineBaseline ?? double.NaN,
                TableBaseline = end?.TableBaseline ?? double.NaN,
                Y = y, Strut = strut, Dip = dip, PlainStrut = plainStrut, PendingTop = pendingTopPadding, PendingClosed = pendingClosedPadding,
                BreakNext = breakNext, BreakTop = breakTop, QuirkStart = quirkStart, FollowsKeptHeading = followsKeptHeading,
                ClosedBoxOccupied = closedBoxOccupied, ViolatedOrphansWidows = violatedOrphansWidows, ContentEpoch = contentEpoch, PaintOrder = paintOrder,
                Regions = regions?.Count ?? 0, Fragments = fragments?.Count ?? 0, Layers = layers?.Count ?? 0,
                Holds = CopyHolds()
            };
        }
        Holds?[]? CopyHolds()
        {
            Holds?[]? copies = null;
            for (var i = 0; i < pages.Count; i++)
                if (pages[i].Holds is { } holds) (copies ??= new Holds?[pages.Count])[i] = holds.Copy();
            return copies;
        }
        void Restore(AvoidProbe probe)
        {
            var count = probe.FirstPage + probe.Counts.Length / 5;
            pages.RemoveRange(count, pages.Count - count);
            for (var i = 0; i < count; i++) pages[i].Holds = probe.Holds?[i]?.Copy();
            for (var i = probe.FirstPage; i < count; i++)
            {
                var k = (i - probe.FirstPage) * 5;
                pages[i].Clips.RemoveRange(probe.Counts[k + 4], pages[i].Clips.Count - probe.Counts[k + 4]);
                // An effect region made since the capture holds something placed since then.
                if (pages[i].Effects.Count > 0)
                {
                    var effects = pages[i].WritableEffects;
                    for (var e = effects.Count - 1; e >= 0; e--)
                        if (effects[e].RunEnd > probe.Counts[k] || effects[e].BoxEnd > probe.Counts[k + 1]
                            || effects[e].DiscEnd > probe.Counts[k + 2] || effects[e].ImageEnd > probe.Counts[k + 3])
                            effects.RemoveAt(e);
                    foreach (var region in effects)
                        if (region.Parent > effects.Count) region.Parent = 0;
                }
                pages[i].Runs.RemoveRange(probe.Counts[k], pages[i].Runs.Count - probe.Counts[k]);
                pages[i].PaintBoxes.RemoveRange(probe.Counts[k + 1], pages[i].PaintBoxes.Count - probe.Counts[k + 1]);
                pages[i].Discs.RemoveRange(probe.Counts[k + 2], pages[i].Discs.Count - probe.Counts[k + 2]);
                pages[i].Images.RemoveRange(probe.Counts[k + 3], pages[i].Images.Count - probe.Counts[k + 3]);
            }
            opened.Clear(); opened.AddRange(probe.Opened); currentPageName = probe.PageName;
            if (breakForced!.Count > probe.BreakCount) breakForced.RemoveRange(probe.BreakCount, breakForced.Count - probe.BreakCount);
            // Boundaries taken after this capture describe a layout that no longer exists.
            if (boundaries is not null)
                for (var i = boundaries.Count - 1; i >= 0; i--)
                    if (boundaries[i].Serial > probe.Serial) { boundaries[i].Cancelled = true; boundaries.RemoveAt(i); }
            if (armed is not null) { armed.Clear(); armed.AddRange(probe.Armed); }
            if (journal is not null && journal.Count > probe.JournalCount) journal.RemoveRange(probe.JournalCount, journal.Count - probe.JournalCount);
            budget.DisplayCommands = probe.Commands;
            if (end is not null)
            {
                end.RootBlockEnd = probe.RootBlockEnd;
                end.FirstLineBaseline = probe.FirstLineBaseline;
                end.LastLineBaseline = probe.LastLineBaseline;
                end.TableBaseline = probe.TableBaseline;
            }
            y = probe.Y; strut = probe.Strut; dip = probe.Dip; plainStrut = probe.PlainStrut; pendingTopPadding = probe.PendingTop; pendingClosedPadding = probe.PendingClosed;
            breakNext = probe.BreakNext; breakTop = probe.BreakTop; quirkStart = probe.QuirkStart; followsKeptHeading = probe.FollowsKeptHeading;
            closedBoxOccupied = probe.ClosedBoxOccupied; violatedOrphansWidows = probe.ViolatedOrphansWidows; contentEpoch = probe.ContentEpoch; paintOrder = probe.PaintOrder;
            regions?.RemoveRange(probe.Regions, regions.Count - probe.Regions);
            fragments?.RemoveRange(probe.Fragments, fragments.Count - probe.Fragments);
            layers?.RemoveRange(probe.Layers, layers.Count - probe.Layers);
        }
        // The box does not stay where it is: it moves whole to the next page, where it is laid out
        // again and, if it is still too tall, breaks normally.
        void MoveBoxToNextPage(AvoidProbe probe)
        {
            Restore(probe);
            // Queued before the break: the break may unwind to an avoided boundary before the box
            // (BoundaryViolation), which then lays the box out again after the unit it moves.
            for (var i = probe.Group.Count - 1; i >= 0; i--) replay!.Push(probe.Group[i]);
            NewPage(probe.SourceOffset);
            MoveUnconsumedBlocksToNewPage();
        }
        // A break-inside:avoid box that is not the first thing on its page.
        static bool AvoidsBreak(BlockLayoutStep step) => step is BeginBlock { Style.AvoidBreakInside: true }
            or LayoutTable { Node.BoxStyle.AvoidBreakInside: true };
        // The steps a break may not fall right after: a leaf that lays out content of its own.
        static bool IsUnit(BlockLayoutStep step) => step is LayoutParagraph or LayoutImage or LayoutTable
            or LayoutFlexLine or LayoutColumns or LayoutGrid;
        // Whether nothing has been placed since the boundary was armed, on the page it was armed on.
        bool Untouched(AvoidProbe probe)
        {
            if (probe.BoundaryPage != pages.Count - 1) return false;
            var page = pages[^1];
            return page.Runs.Count == probe.BoundaryCounts[0] && page.PaintBoxes.Count == probe.BoundaryCounts[1]
                && page.Discs.Count == probe.BoundaryCounts[2] && page.Images.Count == probe.BoundaryCounts[3];
        }
        // Before laying out a unit, looks at the steps that follow it: the closings of the boxes it ends
        // and the openings of the boxes the next content starts. A break there is avoided when one of
        // the closing boxes has break-after:avoid or one of the opening boxes break-before:avoid (which
        // is how CSS Fragmentation 3 propagates a first child's break-before and a last child's
        // break-after to the parent's edges). Then the unit is captured and the boundary is marked.
        void WatchBoundary(BlockLayoutStep unit, int sourceOffset)
        {
            look ??= [];
            look.Clear();
            var avoid = false; var closing = 0; var trail = 0;
            while (NextStep() is { } next)
            {
                if (next is AvoidBoundary { Probe.Cancelled: true }) continue;
                if (next is EndBlock && closing < opened.Count)
                {
                    var scope = opened[opened.Count - 1 - closing++];
                    if (scope.Style.AvoidBreakAfter && !IsKeptHeading(scope.Style)) avoid = true;
                    look.Add(next); trail++;
                    continue;
                }
                // A box that ends here and keeps its inside together decides about itself first.
                if (next is AvoidEnd) { look.Add(next); trail++; continue; }
                look.Add(next);
                break;
            }
            // The lead: the boxes opening before the next content, and that content.
            replay ??= new();
            while (look.Count > trail && look[^1] is BeginBlock or LayoutHeadingGroup)
            {
                if (look[^1] is BeginBlock { Style.AvoidBreakBefore: true }) avoid = true;
                if (NextStep() is not { } next) break;
                if (next is AvoidEnd or AvoidBoundary) { replay.Push(next); break; }
                look.Add(next);
            }
            if (look.Count > trail && look[^1] is LayoutTable { Node.BoxStyle.AvoidBreakBefore: true }) avoid = true;
            if (!avoid)
            {
                for (var i = look.Count - 1; i >= 0; i--) replay.Push(look[i]);
                return;
            }
            breakForced ??= [];
            var group = new List<BlockLayoutStep>(trail + 1) { unit };
            for (var i = 0; i < trail; i++) group.Add(look[i]);
            var probe = Capture(group, sourceOffset);
            probe.Boundary = true; probe.Unit = unit;
            probe.Probes = probes is { Count: > 0 } ? probes.ToArray() : [];
            (boundaries ??= []).Add(probe);
            for (var i = look.Count - 1; i >= trail; i--) replay.Push(look[i]);
            replay.Push(new AvoidBoundary(probe));
            for (var i = trail - 1; i >= 0; i--) replay.Push(look[i]);
        }
        bool IsKeptHeading(BoxStyle style)
        {
            if (keptHeadingBoxes is null) return false;
            foreach (var kept in keptHeadingBoxes) if (ReferenceEquals(kept, style)) return true;
            return false;
        }
        // The unit and the closings after it are laid out: the boundary is reached.
        void Arm(AvoidProbe probe)
        {
            if (probe.Cancelled) return;
            var capturePage = probe.FirstPage + probe.Counts.Length / 5 - 1;
            if (pages.Count - 1 > capturePage)
            {
                var page = pages[capturePage]; var k = (capturePage - probe.FirstPage) * 5;
                // The unit moved whole to a new page: nothing of it precedes the boundary on the page it
                // started on, there is no earlier break to take, and the avoided one is the last resort.
                if (page.Runs.Count == probe.Counts[k] && page.PaintBoxes.Count == probe.Counts[k + 1]
                    && page.Discs.Count == probe.Counts[k + 2] && page.Images.Count == probe.Counts[k + 3])
                {
                    boundaries!.Remove(probe);
                    return;
                }
                probe.Split = true;
            }
            var current = pages[^1];
            probe.BoundaryPage = pages.Count - 1;
            probe.BoundaryCounts = [current.Runs.Count, current.PaintBoxes.Count, current.Discs.Count, current.Images.Count];
            probe.UnitLines = probe.Unit is LayoutParagraph ? lastParagraphLines : 0;
            probe.JournalStart = journal?.Count ?? 0;
            (armed ??= []).Add(probe);
        }
        // The break at an armed boundary is about to be taken. Chrome takes the last earlier break that
        // violates nothing instead (measured with avoid-after-single, avoid-after-panel and avoid-chain):
        // before the unit when the unit has no break of its own, a one-line block, an image or a paragraph
        // shorter than orphans + widows lines. A unit with breaks of its own (a longer paragraph, a unit
        // already split, a table, flex line or grid) would be broken inside, which is not modelled.
        void Resolve(AvoidProbe probe)
        {
            while (true)
            {
                try
                {
                    var control = probe.Unit is LayoutParagraph unitParagraph
                        ? LineBreakControl.Of(unitParagraph.Paragraph.Style) : default;
                    if (probe.Split || probe.Unit is LayoutTable or LayoutFlexLine or LayoutColumns or LayoutGrid
                        || probe.Unit is LayoutParagraph && probe.UnitLines >= control.Orphans + control.Widows)
                        throw new FactsPdfException("FPDF1302",
                            "break-before/break-after:avoid would move the page break inside the content before it (a paragraph of orphans + widows lines or more, a table, a flex or grid row, or content already split across pages), which is not supported; only a break before a short paragraph, an image or a one-line block is.",
                            probe.SourceOffset);
                    List<BlockLayoutStep> again = journal is null ? [] : journal.GetRange(probe.JournalStart, journal.Count - probe.JournalStart);
                    Restore(probe);
                    // The probes opened since the capture are gone with the layout they watched.
                    if (probes is not null)
                    {
                        foreach (var later in probes)
                            if (Array.IndexOf(probe.Probes, later) < 0) later.Cancelled = true;
                        probes.Clear();
                        for (var i = probe.Probes.Length - 1; i >= 0; i--) probes.Push(probe.Probes[i]);
                    }
                    boundaries!.Remove(probe);
                    probeStart = null;
                    replay ??= new();
                    for (var i = again.Count - 1; i >= 0; i--) replay.Push(again[i]);
                    for (var i = probe.Group.Count - 1; i >= 0; i--) replay.Push(probe.Group[i]);
                    NewPage(probe.SourceOffset);
                    MoveUnconsumedBlocksToNewPage();
                    return;
                }
                catch (BoundaryViolation outer) { probe = outer.Probe; }
            }
        }
        void Run(BlockLayoutStep step)
        {
            if (step is AvoidEnd avoidEnd)
            {
                var probe = avoidEnd.Probe;
                if (probe.Cancelled) return;
                probes!.Pop();
                // The first break inside the box decides: a forced one is honoured where it falls, an
                // unforced one (or a bottom edge that does not fit) is avoided by moving the box.
                var firstBreakAvoidable = breakForced!.Count > probe.BreakCount
                    ? !breakForced[probe.BreakCount]
                    : pendingClosedPadding > probe.PendingClosed && y + pendingClosedPadding > bottom + 0.000001;
                if (firstBreakAvoidable) MoveBoxToNextPage(probe);
                else if (probes.Count == 0) breakForced.Clear();
                return;
            }
            if (step is AvoidBoundary boundary)
            {
                Arm(boundary.Probe);
                return;
            }
            if (ReferenceEquals(step, probeStart)) probeStart = null;
            else if (AvoidsBreak(step) && CurrentPageOccupied())
            {
                var offset = step is BeginBlock avoidBox ? avoidBox.SourceOffset : ((LayoutTable)step).Node.SourceOffset;
                breakForced ??= [];
                var probe = Capture(CollectBox(step), offset);
                (probes ??= new()).Push(probe);
                (replay ??= new()).Push(new AvoidEnd(probe));
                for (var i = probe.Group.Count - 1; i >= 0; i--) replay.Push(probe.Group[i]);
                probeStart = step;
                return;
            }
            if (avoidBreaks)
            {
                if (IsUnit(step) && CurrentPageOccupied()) WatchBoundary(step, UnitOffset(step));
                (journal ??= []).Add(step);
            }
            try { Process(step); }
            catch (FactsPdfException failure) when (probes is { Count: > 0 }
                && (failure.Code == "FPDF1302" || failure.Code == "FPDF1303" && !limitWasForced))
            {
                // A geometry failure or the page limit inside an avoid box is a break the box can avoid
                // by moving (to a page that then names the box), unless a forced break came first.
                var probe = probes.Pop();
                if (breakForced!.Count > probe.BreakCount && breakForced[probe.BreakCount]) throw;
                while (replay!.Pop() is not AvoidEnd popped || !ReferenceEquals(popped.Probe, probe)) { }
                MoveBoxToNextPage(probe);
            }
        }
        while (NextStep() is { } step)
        {
            try { Run(step); }
            catch (BoundaryViolation violation) { Resolve(violation.Probe); }
        }
        if (end is not null)
        {
            end.EndY = y + pendingTopPadding + pendingClosedPadding + strut;
            end.ContentEndY = y + pendingTopPadding + pendingClosedPadding;
            end.ViolatedOrphansWidows = violatedOrphansWidows;
        }
        if (absolutes is not null)
        {
            PlacePageAbsolutes(absolutes);
            foreach (var page in pages)
                if (page.Effects.Count > 0) page.AbsoluteRegions = [.. page.Effects.Where(region => region.Absolute is not null)];
            CheckAbsolutes(pages, absolutes, layers, o, cancellation);
        }
        if (regions is not null) CheckPositioned(pages, regions, fragments!, o, cancellation);
        if (pulls is not null)
        {
            // The lowest edge of what was painted before each pull: boxes, images and text baselines, kept as the
            // scan moves forward so that it stays linear.
            var (at, boxAt, imageAt, runAt, inked) = (-1, 0, 0, 0, double.NegativeInfinity);
            for (var k = 0; k < pulls.Count; k++)
            {
                cancellation.ThrowIfCancellationRequested();
                var pull = pulls[k];
                if (pull.Page >= pages.Count) continue;
                var page = pages[pull.Page];
                if (pull.Page != at || pull.Boxes < boxAt || pull.Images < imageAt || pull.Runs < runAt)
                    (at, boxAt, imageAt, runAt, inked) = (pull.Page, 0, 0, 0, double.NegativeInfinity);
                for (; boxAt < Math.Min(pull.Boxes, page.PaintBoxes.Count); boxAt++)
                    inked = Math.Max(inked, page.PaintBoxes[boxAt].Top + page.PaintBoxes[boxAt].Height);
                for (; imageAt < Math.Min(pull.Images, page.Images.Count); imageAt++)
                    inked = Math.Max(inked, page.Images[imageAt].Top + page.Images[imageAt].Height);
                for (; runAt < Math.Min(pull.Runs, page.Runs.Count); runAt++)
                    inked = Math.Max(inked, o.PageHeight - page.Runs[runAt].Baseline);
                // What the next pull on this page placed is checked against that pull.
                var next = k + 1 < pulls.Count && pulls[k + 1].Page == pull.Page ? pulls[k + 1] : (pull.Page, page.PaintBoxes.Count, page.Images.Count, page.Runs.Count, 0d, 0d);
                // A box of this pull starts no higher than the margin reaches above what was painted.
                bool Pulled(double top) => top < inked - 0.01 && top >= inked + pull.Dip - 0.01;
                for (var i = pull.Boxes; i < Math.Min(next.Item2, page.PaintBoxes.Count); i++)
                    if (Pulled(page.PaintBoxes[i].Top))
                        throw new FactsPdfException("FPDF1302",
                            "A negative margin that pulls a background, a border or an image over the content before it is not supported.");
                for (var i = pull.Images; i < Math.Min(next.Item3, page.Images.Count); i++)
                    if (Pulled(page.Images[i].Top))
                        throw new FactsPdfException("FPDF1302",
                            "A negative margin that pulls a background, a border or an image over the content before it is not supported.");
                for (var i = pull.Runs; i < Math.Min(next.Item4, page.Runs.Count); i++)
                    if (o.PageHeight - page.Runs[i].Baseline < inked + 0.01)
                        throw new FactsPdfException("FPDF1302", "A negative margin that pulls text over the content before it is not supported.");
            }
        }
        return pages;
    }

    // A relatively positioned box: its paint order (OpenBlock.Order), whether it or its z-index is
    // negative, whether it moves, and the innermost positioned box it lies in (-1 for none).
    private sealed class PositionedRegion(int order, bool negativeZ, bool moves, int sourceOffset)
    {
        public readonly int Order = order;
        public readonly bool NegativeZ = negativeZ;
        public readonly bool Moves = moves;
        public readonly int SourceOffset = sourceOffset;
        public int Parent = -1;
    }

    // What a positioned box painted on one page: index ranges of the page's runs, markers, images and boxes.
    private readonly record struct RegionFragment(int Region, int Page, int RunStart, int RunEnd, int DiscStart, int DiscEnd,
        int ImageStart, int ImageEnd, int BoxStart, int BoxEnd);

    // An ink rectangle in top-down page points; Left > Right is empty.
    private readonly record struct Ink(double Left, double Top, double Right, double Bottom)
    {
        internal static readonly Ink Empty = new(double.PositiveInfinity, double.PositiveInfinity, double.NegativeInfinity, double.NegativeInfinity);
        internal bool IsEmpty => Left > Right || Top > Bottom;
        internal Ink Union(Ink other) => other.IsEmpty ? this : IsEmpty ? other
            : new(Math.Min(Left, other.Left), Math.Min(Top, other.Top), Math.Max(Right, other.Right), Math.Max(Bottom, other.Bottom));
        // Edges that only touch do not overlap.
        internal bool Overlaps(Ink other) => !IsEmpty && !other.IsEmpty
            && Left < other.Right - 0.01 && other.Left < Right - 0.01 && Top < other.Bottom - 0.01 && other.Top < Bottom - 0.01;
    }

    // A run's glyphs, from 0.8em above to 0.25em below its baseline; a run of spaces without a decoration has no ink.
    private static Ink RunInk(PlacedText run, double pageHeight)
    {
        if (run.Width <= 0 || run.Style.Decoration == TextDecoration.None && string.IsNullOrWhiteSpace(run.Text)) return Ink.Empty;
        var baseline = pageHeight - run.Baseline;
        return new(run.X, baseline - 0.8 * run.Style.FontSize, run.X + run.Width, baseline + 0.25 * run.Style.FontSize);
    }

    private static Ink DiscInk(PlacedDisc disc, double pageHeight) =>
        new(disc.X - disc.Radius, pageHeight - disc.Y - disc.Radius, disc.X + 2 * disc.Radius, pageHeight - disc.Y + disc.Radius);

    private static Ink ImageInk(PlacedImage image)
    {
        var ink = new Ink(image.X, image.Top, image.X + image.Width, image.Top + image.Height);
        return image.Decoration is { } box ? ink.Union(BoxInk(box with { X = image.X + box.X, Top = image.Top + box.Top })) : ink;
    }

    // A box's background, borders and outline; a box that paints nothing has no ink.
    private static Ink BoxInk(PaintedBox box)
    {
        if (box.CommandCount == 0) return Ink.Empty;
        var outline = box.Style.Outline.EffectiveWidth > 0 ? Math.Max(0, box.Style.OutlineOffset + box.Style.Outline.EffectiveWidth) : 0;
        return new(box.X - outline, box.Top - outline, box.X + box.Width + outline, box.Top + box.Height + outline);
    }

    // The items of a container that overlap are written after the rest of the page's content (EffectRegion);
    // Chrome paints them where they stand in it. Both agree unless something later overlaps them, or
    // something with an effect, which Chrome paints after them: that fails.
    private static void CheckItemsLast(LayoutPage page, PdfOptions o, CancellationToken cancellation)
    {
        var effects = page.Effects;
        for (var e = 0; e < effects.Count; e++)
        {
            var region = effects[e];
            if (!region.HoldsItems) continue;
            var boxes = Inks(region.BoxStart, region.BoxEnd, i => BoxInk(page.PaintBoxes[i]));
            var content = Inks(region.RunStart, region.RunEnd, i => RunInk(page.Runs[i], o.PageHeight));
            content.AddRange(Inks(region.DiscStart, region.DiscEnd, i => DiscInk(page.Discs[i], o.PageHeight)));
            content.AddRange(Inks(region.ImageStart, region.ImageEnd, i => ImageInk(page.Images[i])));
            var (boxBounds, contentBounds) = (Bounds(boxes), Bounds(content));
            // What lies outside the item the container is in is painted before or after that whole item.
            var around = region.Parent == 0 ? null : effects[region.Parent - 1];
            Check(region.RunStart, region.RunEnd, around?.RunStart ?? 0, around?.RunEnd ?? page.Runs.Count, r => (r.RunStart, r.RunEnd),
                i => RunInk(page.Runs[i], o.PageHeight), box: false);
            Check(region.DiscStart, region.DiscEnd, around?.DiscStart ?? 0, around?.DiscEnd ?? page.Discs.Count, r => (r.DiscStart, r.DiscEnd),
                i => DiscInk(page.Discs[i], o.PageHeight), box: false);
            Check(region.ImageStart, region.ImageEnd, around?.ImageStart ?? 0, around?.ImageEnd ?? page.Images.Count, r => (r.ImageStart, r.ImageEnd),
                i => ImageInk(page.Images[i]), box: false);
            Check(region.BoxStart, region.BoxEnd, around?.BoxStart ?? 0, around?.BoxEnd ?? page.PaintBoxes.Count, r => (r.BoxStart, r.BoxEnd),
                i => BoxInk(page.PaintBoxes[i]), box: true);

            void Check(int start, int end, int first, int last, Func<EffectRegion, (int Start, int End)> range, Func<int, Ink> inkOf, bool box)
            {
                // What lies in another region beside this one, read once an overlap is found: 1 an effect, 2 items painted later.
                byte[]? beside = null;
                for (var i = first; i < last; i++)
                {
                    if (i >= start && i < end) continue;
                    if ((i & 255) == 0) cancellation.ThrowIfCancellationRequested();
                    var ink = inkOf(i);
                    // Text on text shows the same in either order.
                    if (!(boxBounds.Overlaps(ink) && boxes.Exists(other => other.Overlaps(ink))
                        || box && contentBounds.Overlaps(ink) && content.Exists(other => other.Overlaps(ink)))) continue;
                    cancellation.ThrowIfCancellationRequested();
                    if (beside is null)
                    {
                        beside = new byte[last - first];
                        foreach (var other in effects)
                        {
                            if (other.Parent != region.Parent || !other.IsEffect && other.Absolute is null && !(other.HoldsItems && other.Order > region.Order)) continue;
                            var (from, to) = range(other);
                            if (to > from) beside.AsSpan(from - first, to - from).Fill(other.IsEffect && other.Absolute is null ? (byte)1 : (byte)2);
                        }
                    }
                    // A box around the container is recorded after it when it closes, and painted below it.
                    if (i < start || box && page.PaintBoxes[i].Order < region.Order)
                        if (beside[i - first] != 1) continue;
                    // The items of a later container (the next line of a wrapping one) follow in order.
                    if (beside[i - first] != 2)
                        throw new FactsPdfException("FPDF1201",
                            "Flex items, grid items or floats that overlap one another and also later content of the page are not supported. Give the content room, or clip it with overflow:hidden.",
                            region.SourceOffset);
                }
            }
        }

        static List<Ink> Inks(int start, int end, Func<int, Ink> inkOf)
        {
            var inks = new List<Ink>(end - start);
            for (var i = start; i < end; i++) if (inkOf(i) is { IsEmpty: false } ink) inks.Add(ink);
            return inks;
        }
        static Ink Bounds(List<Ink> inks)
        {
            var bounds = Ink.Empty;
            foreach (var ink in inks) bounds = bounds.Union(ink);
            return bounds;
        }
    }

    // Paint order of the regions of absolutely positioned boxes: above every order a layout counts to.
    private const int AbsoluteOrder = 1 << 29;

    // What the elements of a block that Chrome paints in layers of their own put on one page.
    private readonly record struct LayerFragment(List<(StackPlace Stack, int Offset)> Layers, int Block, int Page,
        int RunStart = 0, int RunEnd = 0, int DiscStart = 0, int DiscEnd = 0, int ImageStart = 0, int ImageEnd = 0, int BoxStart = 0, int BoxEnd = 0,
        Ink? Area = null);

    // Whether an item of the page (kind: 0 box, 1 marker, 2 image, 3 run) belongs to an absolutely positioned box.
    private static bool InAbsolute(LayoutPage page, int kind, int index)
    {
        // Each region holds what was placed after the one before it, so the first that ends past the item decides.
        var regions = page.AbsoluteRegions ?? [];
        var (low, high) = (0, regions.Length);
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (Range(regions[middle]).End > index) high = middle; else low = middle + 1;
        }
        return low < regions.Length && Range(regions[low]).Start <= index;

        (int Start, int End) Range(in EffectRegion region) => kind switch
        {
            0 => (region.BoxStart, region.BoxEnd), 1 => (region.DiscStart, region.DiscEnd),
            2 => (region.ImageStart, region.ImageEnd), _ => (region.RunStart, region.RunEnd)
        };
    }

    // An absolutely positioned box is painted above the whole page. In Chrome a positioned, translucent or transformed
    // element with a higher z-index, or the same one later in the document, covers it: that fails where they overlap.
    private static void CheckAbsolutes(List<LayoutPage> pages, AbsoluteBoxes absolutes, List<LayerFragment>? layers, PdfOptions o,
        CancellationToken cancellation)
    {
        const string message = "An absolutely positioned box that a later positioned, translucent or transformed element covers is not supported.";
        for (var p = 0; p < pages.Count; p++)
        {
            var page = pages[p];
            List<(AbsoluteBox Box, List<Ink> Ink)>? placed = null;
            foreach (var region in page.Effects)
            {
                if (region.Absolute is not { } absolute) continue;
                cancellation.ThrowIfCancellationRequested();
                var ink = new List<Ink>();
                Collect(ink, region.RunStart, region.RunEnd, region.DiscStart, region.DiscEnd, region.ImageStart, region.ImageEnd, region.BoxStart, region.BoxEnd, -1, false);
                if (region.Transform is { } matrix)
                    for (var i = 0; i < ink.Count; i++) ink[i] = Transformed(ink[i], matrix, o.PageHeight);
                foreach (var (other, theirs) in placed ?? [])
                    if ((other.HoldsLevels || absolute.HoldsLevels) && Meet(ink, theirs))
                        throw new FactsPdfException("FPDF1201",
                            "Overlapping absolutely positioned boxes of which one without a z-index holds a box with one are not supported.", absolute.SourceOffset);
                (placed ??= []).Add((absolute, ink));
            }
            if (placed is null) continue;
            if (absolutes.Layers is { } all && all.TryGetValue(-1, out var unknown))
                foreach (var (absolute, _) in placed)
                {
                    cancellation.ThrowIfCancellationRequested();
                    foreach (var layer in unknown)
                        if (!absolute.IsInside(layer.Offset) && layer.Stack.CompareTo(absolute.Stack) > 0)
                            throw new FactsPdfException("FPDF1201", message, absolute.SourceOffset);
                }
            foreach (var fragment in layers ?? [])
            {
                if (fragment.Page != p) continue;
                List<Ink>? ink = null;
                foreach (var (absolute, own) in placed)
                {
                    cancellation.ThrowIfCancellationRequested();
                    foreach (var layer in fragment.Layers)
                    {
                        if (absolute.IsInside(layer.Offset) || layer.Stack.CompareTo(absolute.Stack) < 0) continue;
                        if (ink is null && fragment.Area is { } area) ink = [area];
                        else if (ink is null)
                            Collect(ink = [], fragment.RunStart, fragment.RunEnd, fragment.DiscStart, fragment.DiscEnd, fragment.ImageStart, fragment.ImageEnd,
                                fragment.BoxStart, fragment.BoxEnd, layer.Offset == fragment.Block ? -1 : fragment.Block, true);
                        if (Meet(own, ink)) throw new FactsPdfException("FPDF1201", message, absolute.SourceOffset);
                    }
                }
            }

            void Collect(List<Ink> ink, int runStart, int runEnd, int discStart, int discEnd, int imageStart, int imageEnd,
                int boxStart, int boxEnd, int exceptBox, bool inFlow)
            {
                for (var i = runStart; i < runEnd; i++) if (!inFlow || !InAbsolute(page, 3, i)) Add(RunInk(page.Runs[i], o.PageHeight));
                for (var i = discStart; i < discEnd; i++) if (!inFlow || !InAbsolute(page, 1, i)) Add(DiscInk(page.Discs[i], o.PageHeight));
                for (var i = imageStart; i < imageEnd; i++) if (!inFlow || !InAbsolute(page, 2, i)) Add(ImageInk(page.Images[i]));
                for (var i = boxStart; i < boxEnd; i++)
                    if (page.PaintBoxes[i].SourceOffset != exceptBox && (!inFlow || !InAbsolute(page, 0, i))) Add(BoxInk(page.PaintBoxes[i]));
                void Add(Ink rect) { if (!rect.IsEmpty) ink.Add(rect); }
            }
        }

        // What a transform makes of the ink: the rectangle around its corners.
        static Ink Transformed(Ink ink, PdfMatrix matrix, double pageHeight)
        {
            var result = Ink.Empty;
            foreach (var (x, y) in new[] { (ink.Left, ink.Top), (ink.Right, ink.Top), (ink.Left, ink.Bottom), (ink.Right, ink.Bottom) })
            {
                var (px, py) = matrix.Apply(x, pageHeight - y);
                result = result.Union(new(px, pageHeight - py, px, pageHeight - py));
            }
            return result;
        }
        bool Meet(List<Ink> mine, List<Ink> theirs)
        {
            var (left, right) = (Bounds(mine), Bounds(theirs));
            if (!left.Overlaps(right)) return false;
            foreach (var ink in mine)
            {
                cancellation.ThrowIfCancellationRequested();
                if (ink.Overlaps(right) && theirs.Exists(ink.Overlaps)) return true;
            }
            return false;
        }
        static Ink Bounds(List<Ink> inks)
        {
            var bounds = Ink.Empty;
            foreach (var ink in inks) bounds = bounds.Union(ink);
            return bounds;
        }
    }

    // Chrome paints a relatively positioned box (z-index auto or not negative) after the in-flow content of
    // its stacking context, positioned boxes in tree order, and one with a negative z-index before it. A
    // FactsPDF page paints one layer in a fixed order: boxes (by paint order), list markers, images, then
    // text. Both agree where nothing the box paints overlaps anything else on the page, and where every
    // overlap already puts the positioned box on top (it paints later). Any other overlap fails; so does
    // an offset that moves the box's ink out of the page area, which Chrome would clip at the page edge.
    private static void CheckPositioned(List<LayoutPage> pages, List<PositionedRegion> regions, List<RegionFragment> fragments,
        PdfOptions o, CancellationToken cancellation)
    {
        foreach (var fragment in fragments)
        {
            cancellation.ThrowIfCancellationRequested();
            var region = regions[fragment.Region];
            var page = pages[fragment.Page];
            var ink = Ink.Empty;
            for (var i = fragment.RunStart; i < fragment.RunEnd; i++) if (!InAbsolute(page, 3, i)) ink = ink.Union(RunInk(page.Runs[i], o.PageHeight));
            for (var i = fragment.DiscStart; i < fragment.DiscEnd; i++) if (!InAbsolute(page, 1, i)) ink = ink.Union(DiscInk(page.Discs[i], o.PageHeight));
            for (var i = fragment.ImageStart; i < fragment.ImageEnd; i++) if (!InAbsolute(page, 2, i)) ink = ink.Union(ImageInk(page.Images[i]));
            for (var i = fragment.BoxStart; i < fragment.BoxEnd; i++) if (!InAbsolute(page, 0, i)) ink = ink.Union(BoxInk(page.PaintBoxes[i]));
            if (ink.IsEmpty) continue;
            if (region.Moves && (ink.Left < o.MarginLeft - 0.01 || ink.Right > o.MarginLeft + o.ContentWidth + 0.01
                || ink.Top < o.MarginTop - 0.01 || ink.Bottom > o.PageHeight - o.MarginBottom + 0.01))
                throw new FactsPdfException("FPDF1201",
                    "A relatively positioned box's offset moves its content outside the page area, which is not supported.",
                    region.SourceOffset);
            // A negative z-index on the box or on a positioned box it lies in paints it below in-flow content.
            var below = false;
            for (var r = fragment.Region; r >= 0 && !below; r = regions[r].Parent) below = regions[r].NegativeZ;
            for (var i = 0; i < page.Runs.Count; i++)
                if ((i < fragment.RunStart || i >= fragment.RunEnd) && !InAbsolute(page, 3, i) && RunInk(page.Runs[i], o.PageHeight) is var other && other.Overlaps(ink))
                    Check(other, 3, i, Owner(fragments, fragment.Page, 3, i));
            for (var i = 0; i < page.Discs.Count; i++)
                if ((i < fragment.DiscStart || i >= fragment.DiscEnd) && !InAbsolute(page, 1, i) && DiscInk(page.Discs[i], o.PageHeight) is var other && other.Overlaps(ink))
                    Check(other, 1, i, Owner(fragments, fragment.Page, 1, i));
            for (var i = 0; i < page.Images.Count; i++)
                if ((i < fragment.ImageStart || i >= fragment.ImageEnd) && !InAbsolute(page, 2, i) && ImageInk(page.Images[i]) is var other && other.Overlaps(ink))
                    Check(other, 2, i, Owner(fragments, fragment.Page, 2, i));
            for (var i = 0; i < page.PaintBoxes.Count; i++)
                if ((i < fragment.BoxStart || i >= fragment.BoxEnd) && !InAbsolute(page, 0, i) && BoxInk(page.PaintBoxes[i]) is var other && other.Overlaps(ink))
                    Check(other, 0, page.PaintBoxes[i].Order, Owner(fragments, fragment.Page, 0, i));

            // other overlaps the box's ink; layer and sequence give the order FactsPDF paints it in (0 boxes
            // by paint order, 1 markers, 2 images, 3 text, each by index) and owner the innermost positioned
            // box it belongs to.
            void Check(Ink other, int layer, int sequence, int owner)
            {
                cancellation.ThrowIfCancellationRequested();
                // Content of the stacking context outside every positioned box, or of a positioned box this
                // one lies in, is below this box in Chrome. Content of an unrelated positioned box or below
                // a negative z-index is ordered in a way the single layer cannot follow: any overlap fails.
                var related = owner < 0;
                for (var r = regions[fragment.Region].Parent; r >= 0 && !related; r = regions[r].Parent) related = r == owner;
                var anyOverlap = below || !related;
                for (var i = fragment.RunStart; i < fragment.RunEnd; i++)
                    if (!InAbsolute(page, 3, i)) Conflict(RunInk(page.Runs[i], o.PageHeight), 3, i);
                for (var i = fragment.DiscStart; i < fragment.DiscEnd; i++)
                    if (!InAbsolute(page, 1, i)) Conflict(DiscInk(page.Discs[i], o.PageHeight), 1, i);
                for (var i = fragment.ImageStart; i < fragment.ImageEnd; i++)
                    if (!InAbsolute(page, 2, i)) Conflict(ImageInk(page.Images[i]), 2, i);
                for (var i = fragment.BoxStart; i < fragment.BoxEnd; i++)
                    if (!InAbsolute(page, 0, i)) Conflict(BoxInk(page.PaintBoxes[i]), 0, page.PaintBoxes[i].Order);

                void Conflict(Ink mine, int myLayer, int mySequence)
                {
                    if (!mine.Overlaps(other)) return;
                    // FactsPDF paints this box's part first, so the other content would cover it.
                    if (anyOverlap || myLayer < layer || myLayer == layer && mySequence < sequence)
                        throw new FactsPdfException("FPDF1201",
                            "A relatively positioned box overlaps other content in a paint order a PDF page with one layer cannot reproduce (Chrome paints positioned boxes above in-flow content and orders them by z-index); move it so nothing overlaps.",
                            region.SourceOffset);
                }
            }
        }
    }

    // The innermost positioned box whose fragment on the page holds the item (kind: 0 box, 1 marker,
    // 2 image, 3 run), or -1. Positioned boxes nest, so the innermost is the one with the deepest nesting.
    private static int Owner(List<RegionFragment> fragments, int page, int kind, int index)
    {
        var owner = -1; var narrowest = int.MaxValue;
        foreach (var fragment in fragments)
        {
            if (fragment.Page != page) continue;
            var (start, end) = kind switch
            {
                0 => (fragment.BoxStart, fragment.BoxEnd), 1 => (fragment.DiscStart, fragment.DiscEnd),
                2 => (fragment.ImageStart, fragment.ImageEnd), _ => (fragment.RunStart, fragment.RunEnd)
            };
            // Nested fragments hold nested ranges of every kind: the narrowest one holding the item is innermost.
            var span = (fragment.RunEnd - fragment.RunStart) + (fragment.DiscEnd - fragment.DiscStart)
                + (fragment.ImageEnd - fragment.ImageStart) + (fragment.BoxEnd - fragment.BoxStart);
            if (index >= start && index < end && span < narrowest) { owner = fragment.Region; narrowest = span; }
        }
        return owner;
    }

}

/// <summary>The display commands charged so far in one conversion, shared with fragment layouts.</summary>
internal sealed class LayoutBudget
{
    public int DisplayCommands;

    internal void Charge(int count, int sourceOffset, PdfOptions options)
    {
        if (count > options.MaxDisplayCommands - DisplayCommands)
            throw new FactsPdfException("FPDF1401", "PDF display command limit exceeded.", sourceOffset);
        DisplayCommands += count;
    }
}

/// <summary>Where a fragment layout ended: its root box's border-box bottom, flow cursor, content cursor without trailing margin, line baselines, and orphans/widows violation state.</summary>
internal sealed class FragmentEnd
{
    public double RootBlockEnd = -1;
    public double EndY;
    public double ContentEndY;
    public double FirstLineBaseline = double.NaN;
    public double LastLineBaseline = double.NaN;
    /// <summary>The baseline of the fragment's first table: its first row's, which without a baseline-aligned
    /// cell is the lowest bottom content edge of the row's cells (an inline-table's baseline in Chrome).</summary>
    public double TableBaseline = double.NaN;
    public bool ViolatedOrphansWidows;
    /// <summary>The fragment is a table cell of a quirks-mode document (set by the caller).</summary>
    public bool QuirkContainer;
}
