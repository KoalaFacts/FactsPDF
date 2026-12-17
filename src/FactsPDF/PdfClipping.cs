using System.Text;

namespace FactsPDF;

/// <summary>
/// Writes the clip paths of a page's <see cref="ClipRegion"/>s around the runs, list markers and images they
/// hold (by index range) and the paint boxes that name them. An unclipped axis gets a path far wider than any page.
/// </summary>
internal sealed class PdfClipping
{
    internal enum Kind { Runs, Discs, Images }

    private const string Number = "0.######";
    private const double Unbounded = 1_000_000;
    private readonly List<ClipRegion> regions;
    private readonly Kind kind;
    private readonly double pageHeight;
    private readonly List<int> pending = [];
    private readonly Stack<int> open = new();
    private int nextPending;

    internal PdfClipping(LayoutPage page, Kind kind, double pageHeight)
    {
        regions = page.Clips;
        this.kind = kind;
        this.pageHeight = pageHeight;
        for (var i = 0; i < regions.Count; i++)
            if (End(regions[i]) > Start(regions[i])) pending.Add(i);
        // Opened outermost first: by start, then the longer range before the shorter one it holds.
        pending.Sort((a, b) =>
        {
            var byStart = Start(regions[a]).CompareTo(Start(regions[b]));
            return byStart != 0 ? byStart : End(regions[b]).CompareTo(End(regions[a]));
        });
    }

    internal bool Any => pending.Count > 0;

    private int Start(ClipRegion region) => kind switch
    { Kind.Runs => region.RunStart, Kind.Discs => region.DiscStart, _ => region.ImageStart };

    private int End(ClipRegion region) => kind switch
    { Kind.Runs => region.RunEnd, Kind.Discs => region.DiscEnd, _ => region.ImageEnd };

    /// <summary>Closes the regions that ended before item <paramref name="index"/> and opens those that start there.</summary>
    internal void Enter(StringBuilder output, int index)
    {
        while (open.Count > 0 && End(regions[open.Peek()]) <= index)
        {
            open.Pop();
            output.Append("Q\n");
        }
        while (nextPending < pending.Count && Start(regions[pending[nextPending]]) <= index)
        {
            var id = pending[nextPending++];
            if (End(regions[id]) <= index) continue;
            open.Push(id);
            Path(output, regions[id], pageHeight);
        }
    }

    internal void Finish(StringBuilder output)
    {
        while (open.Count > 0)
        {
            open.Pop();
            output.Append("Q\n");
        }
    }

    /// <summary>Opens <c>q</c> and the clip path of one region.</summary>
    internal static void Path(StringBuilder output, ClipRegion region, double pageHeight)
    {
        if (region.Outline is { } outline)
        {
            output.Append("q ");
            OutlinePath(output, region, outline, pageHeight);
            output.Append(outline.EvenOdd ? "W* n\n" : "W n\n");
            return;
        }
        if (region.ClipX && region.ClipY && region.Radii.Any)
        {
            output.Append("q ");
            RoundedPath(output, region.X, region.Top, region.Width, region.Height, region.Radii, pageHeight);
            output.Append("W n\n");
            return;
        }
        var x = region.ClipX ? region.X : -Unbounded;
        var width = region.ClipX ? region.Width : 2 * Unbounded;
        var top = region.ClipY ? region.Top : -Unbounded;
        var height = region.ClipY ? region.Height : 2 * Unbounded;
        output.Append("q ").AppendInvariant(x, Number).Append(' ').AppendInvariant(pageHeight - top - height, Number).Append(' ')
            .AppendInvariant(width, Number).Append(' ').AppendInvariant(height, Number).Append(" re W n\n");
    }

    // A resolved clip-path basic shape, in top-down points relative to the region's border-box origin.
    private static void OutlinePath(StringBuilder output, ClipRegion region, ClipOutline outline, double pageHeight)
    {
        double ox = region.X, oy = region.Top;
        void Point(double x, double y) =>
            output.AppendInvariant(ox + x, Number).Append(' ').AppendInvariant(pageHeight - (oy + y), Number).Append(' ');
        switch (outline.Kind)
        {
            case ClipOutlineKind.Rectangle:
                if (outline.Width <= 0 || outline.Height <= 0)
                {
                    // An empty clip rectangle clips everything inside it.
                    output.Append("0 0 0 0 re ");
                    break;
                }
                output.AppendInvariant(ox + outline.X, Number).Append(' ')
                    .AppendInvariant(pageHeight - (oy + outline.Y + outline.Height), Number).Append(' ')
                    .AppendInvariant(outline.Width, Number).Append(' ').AppendInvariant(outline.Height, Number).Append(" re ");
                break;
            case ClipOutlineKind.Ellipse:
            {
                var cx = outline.X; var cy = outline.Y; var rx = outline.RadiusX; var ry = outline.RadiusY;
                if (rx <= 0 || ry <= 0) { output.Append("0 0 0 0 re "); break; }
                const double k = 0.5522847498;
                Point(cx + rx, cy); output.Append("m\n");
                Point(cx + rx, cy + k * ry); Point(cx + k * rx, cy + ry); Point(cx, cy + ry); output.Append("c\n");
                Point(cx - k * rx, cy + ry); Point(cx - rx, cy + k * ry); Point(cx - rx, cy); output.Append("c\n");
                Point(cx - rx, cy - k * ry); Point(cx - k * rx, cy - ry); Point(cx, cy - ry); output.Append("c\n");
                Point(cx + k * rx, cy - ry); Point(cx + rx, cy - k * ry); Point(cx + rx, cy); output.Append("c\nh ");
                break;
            }
            case ClipOutlineKind.Polygon:
            {
                var points = outline.Points;
                if (points is null || points.Length < 6) { output.Append("0 0 0 0 re "); break; }
                for (var i = 0; i + 1 < points.Length; i += 2)
                {
                    Point(points[i], points[i + 1]);
                    output.Append(i == 0 ? "m\n" : "l\n");
                }
                output.Append("h ");
                break;
            }
            case ClipOutlineKind.Path:
            {
                foreach (var segment in outline.Path!)
                {
                    switch (segment.Kind)
                    {
                        case SvgSegmentKind.Move:
                            Point(segment.X, segment.Y); output.Append("m\n"); break;
                        case SvgSegmentKind.Line:
                            Point(segment.X, segment.Y); output.Append("l\n"); break;
                        case SvgSegmentKind.Cubic:
                            Point(segment.X1, segment.Y1); Point(segment.X2, segment.Y2); Point(segment.X, segment.Y); output.Append("c\n"); break;
                        case SvgSegmentKind.Close:
                            output.Append("h\n"); break;
                    }
                }
                break;
            }
        }
    }

    // Kappa: the control point distance of a cubic Bezier quarter ellipse.
    private const double Kappa = 0.5522847498;

    /// <summary>
    /// Appends a closed rounded rectangle (top-down box coordinates, PDF output y-up) whose elliptical corners
    /// are scaled down together when adjacent radii exceed a side (CSS Backgrounds 3, section 5.5).
    /// </summary>
    internal static void RoundedPath(StringBuilder output, double x, double top, double width, double height,
        CornerRadii radii, double pageHeight)
    {
        var scale = 1d;
        void Fit(double sum, double side) { if (sum > side && sum > 0) scale = Math.Min(scale, side / sum); }
        Fit(radii.TopLeftX + radii.TopRightX, width);
        Fit(radii.BottomLeftX + radii.BottomRightX, width);
        Fit(radii.TopLeftY + radii.BottomLeftY, height);
        Fit(radii.TopRightY + radii.BottomRightY, height);
        double tlx = radii.TopLeftX * scale, tly = radii.TopLeftY * scale, trx = radii.TopRightX * scale, tr_y = radii.TopRightY * scale;
        double brx = radii.BottomRightX * scale, bry = radii.BottomRightY * scale, blx = radii.BottomLeftX * scale, bly = radii.BottomLeftY * scale;
        double x0 = x, x1 = x + width, y0 = top, y1 = top + height;
        void Point(double px, double py) =>
            output.AppendInvariant(px, Number).Append(' ').AppendInvariant(pageHeight - py, Number).Append(' ');
        void Curve(double ax, double ay, double bx, double by, double cx, double cy)
        {
            Point(ax, ay); Point(bx, by); Point(cx, cy); output.Append("c\n");
        }
        Point(x0 + tlx, y0); output.Append("m\n");
        Point(x1 - trx, y0); output.Append("l\n");
        if (trx > 0 && tr_y > 0) Curve(x1 - trx + Kappa * trx, y0, x1, y0 + tr_y - Kappa * tr_y, x1, y0 + tr_y);
        Point(x1, y1 - bry); output.Append("l\n");
        if (brx > 0 && bry > 0) Curve(x1, y1 - bry + Kappa * bry, x1 - brx + Kappa * brx, y1, x1 - brx, y1);
        Point(x0 + blx, y1); output.Append("l\n");
        if (blx > 0 && bly > 0) Curve(x0 + blx - Kappa * blx, y1, x0, y1 - bly + Kappa * bly, x0, y1 - bly);
        Point(x0, y0 + tly); output.Append("l\n");
        if (tlx > 0 && tly > 0) Curve(x0, y0 + tly - Kappa * tly, x0 + tlx - Kappa * tlx, y0, x0 + tlx, y0);
        output.Append("h ");
    }

    /// <summary>Moves the open clips of a paint box sequence from the current region to <paramref name="target"/> (0 for none).</summary>
    internal static void MoveBoxClip(StringBuilder output, IReadOnlyList<ClipRegion> clips, List<int> chain, int target, double pageHeight)
    {
        var wanted = new List<int>();
        for (var id = target; id != 0; id = clips[id - 1].Parent) wanted.Insert(0, id);
        var common = 0;
        while (common < chain.Count && common < wanted.Count && chain[common] == wanted[common]) common++;
        for (var i = chain.Count - 1; i >= common; i--) { output.Append("Q\n"); chain.RemoveAt(i); }
        for (var i = common; i < wanted.Count; i++)
        {
            Path(output, clips[wanted[i] - 1], pageHeight);
            chain.Add(wanted[i]);
        }
    }
}
