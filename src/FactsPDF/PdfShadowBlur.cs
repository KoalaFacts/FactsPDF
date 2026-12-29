using System.IO.Compression;

namespace FactsPDF;

/// <summary>The size, blur radius, colour and corner radii of one blurred box-shadow, in points. Shadows that
/// agree on all of them share one PDF image; shadows that differ only in colour share its soft mask. The shape of an
/// inset shadow is its hole, placed in the box it falls into; an SVG shadow has the outline of its shapes.</summary>
internal sealed record ShadowBlurKey(double Width, double Height, double Blur, Rgb Color, CornerRadii Radii = default,
    InsetHole? Hole = null, ShadowOutline? Outline = null)
{
    internal ShadowBlurKey Shape => this with { Color = default };
}

/// <summary>Where the hole of an inset shadow starts in the padding box, and the size of that box.</summary>
internal readonly record struct InsetHole(double X, double Y, double BoxWidth, double BoxHeight);

/// <summary>
/// A blurred box-shadow as Chrome prints it (CSS Backgrounds 3, section 7.2): the shadow rectangle
/// blurred with a standard deviation of half the blur radius. Chrome's PDF holds the shadow as a mask
/// rendered at 300 dpi, blurred by a true Gaussian below two mask pixels of deviation and by three box
/// filters above, which end sooner and are a little narrower than the Gaussian they stand for. The same
/// kernel is used here, so the shadow fades where Chrome's does. The blur of a rectangle is the product
/// of one profile along each axis; a rounded one is blurred along its rows and then down its columns. It is written as a one-pixel image of the colour with a grey soft mask
/// of the coverage, reaching as far past the rectangle as the kernel does. An inset shadow is the
/// blur of a frame around its hole and is sampled over the box alone; see <see cref="FrameReach"/>. This type is that mask: its
/// size is known at once, and its samples are computed by <see cref="Build"/>.
/// </summary>
internal sealed class PdfShadowBlur
{
    // Three mask samples per CSS pixel, finer than the pixels of a 144 dpi rendering, so the steps of the
    // mask do not show; a larger shadow is sampled more coarsely to stay under this count.
    private const double MaxSamples = 8_000_000;
    private const double FinestStep = 0.25;

    /// <summary>Where the shadow shape starts in the image, in points: past the reach of the kernel, or at an inset
    /// shadow's place in its box, which may be outside the image.</summary>
    internal double ShapeX { get; }
    internal double ShapeY { get; }
    /// <summary>The painted width and height of the image, in points.</summary>
    internal double ImageWidth { get; }
    internal double ImageHeight { get; }
    internal int Columns { get; }
    internal int Rows { get; }
    /// <summary>The zlib-compressed coverage samples, one byte each, top row first; empty until built.</summary>
    internal byte[] Mask { get; private set; } = [];
    /// <summary>The samples computed, with the rows past the image that a rounded inset shadow needs.</summary>
    internal long Samples => (long)Columns * (Rows + 2 * pad);

    /// <summary>The largest blur radius drawn, in points; its kernel is about 12,000 mask pixels long.</summary>
    internal const double MaxBlur = 1000;
    /// <summary>The largest blur radius of an inset shadow, in points; Chrome trims the frame of a wider one.</summary>
    internal const double MaxInsetBlur = 60;

    private readonly ShadowBlurKey key;
    private readonly double step;
    // Half the kernel, plus the pixel an antialiased edge spreads over, in points.
    private readonly double reach;
    // The hole of an inset shadow goes on past the image; the rows the kernel reaches there count too.
    private readonly int pad;

    // Mask pixels per point in Chrome's PDF.
    private const double MaskScale = 300d / 72;

    internal PdfShadowBlur(ShadowBlurKey key)
    {
        this.key = key;
        reach = ((KernelLength(key.Blur / 2 * MaskScale) - 1) / 2d + 1) / MaskScale;
        (ShapeX, ShapeY) = key.Hole is { } hole ? (hole.X, hole.Y) : (reach, reach);
        var width = key.Hole?.BoxWidth ?? key.Width + 2 * reach;
        var height = key.Hole?.BoxHeight ?? key.Height + 2 * reach;
        // The columns of a rounded shadow are filtered on the mask's own pixels.
        step = Math.Max(key.Radii.Any || key.Outline is not null ? 1 / MaskScale : FinestStep, Math.Sqrt(width * height / MaxSamples));
        Columns = Math.Max(1, (int)Math.Ceiling(width / step));
        Rows = Math.Max(1, (int)Math.Ceiling(height / step));
        pad = key.Hole is not null && key.Radii.Any ? (int)Math.Ceiling(reach / step) : 0;
        ImageWidth = Columns * step;
        ImageHeight = Rows * step;
    }

    /// <summary>Computes and compresses the samples.</summary>
    internal void Build(CancellationToken cancellation)
    {
        var kernel = Kernel(key.Blur / 2 * MaskScale);
        // The frame an inset shadow's hole is cut from.
        var frame = FrameReach(key.Blur);
        double[]? frameAcross = null, frameDown = null;
        if (key.Hole is { } hole)
        {
            frameAcross = Profile(Columns, -frame, hole.BoxWidth + frame, kernel);
            frameDown = Profile(Rows, -frame, hole.BoxHeight + frame, kernel);
        }
        if (key.Outline is { } outline)
        {
            BuildOutline(outline, kernel, cancellation);
            return;
        }
        if (key.Radii.Any)
        {
            BuildRounded(kernel, frame, frameAcross, frameDown, cancellation);
            return;
        }
        var (left, right) = Cut(ShapeX, key.Width, key.Hole?.BoxWidth, frame);
        var (top, bottom) = Cut(ShapeY, key.Height, key.Hole?.BoxHeight, frame);
        var across = Profile(Columns, left, right, kernel);
        var down = Profile(Rows, top, bottom, kernel);
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            var row = new byte[Columns];
            for (var y = 0; y < Rows; y++)
            {
                cancellation.ThrowIfCancellationRequested();
                for (var x = 0; x < Columns; x++) row[x] = Sample(across[x] * down[y], frameAcross, frameDown, x, y);
                zlib.Write(row);
            }
        }
        Mask = compressed.ToArray();
    }

    // Chrome fills the frame between the hole and a rectangle around the box, and blurs both edges of it, so the
    // shadow is lighter at the box's edge than a filled surround would leave it. This is how far outside the box the
    // blurred outer edge lies, fitted to Chrome's masks for blur radii of 2 to 60 CSS pixels (within 0.3 of a pixel).
    private static double FrameReach(double blur) => Math.Max(0, 0.45 * blur - 0.25 * 0.75);

    // One axis of the shape in the image; the part of a hole outside the frame cuts nothing.
    private static (double Start, double End) Cut(double start, double length, double? box, double frame) => box is { } size
        ? (Math.Clamp(start, -frame, size + frame), Math.Clamp(start + length, -frame, size + frame))
        : (start, start + length);

    private static byte Sample(double coverage, double[]? frameAcross, double[]? frameDown, int x, int y) =>
        (byte)Math.Round(255 * Math.Clamp(frameAcross is null ? coverage : frameAcross[x] * frameDown![y] - coverage, 0, 1));

    /// <summary>The key of a shadow layer on a box, or null when the layer has no blur to draw.</summary>
    internal static ShadowBlurKey? KeyOf(BoxShadow shadow, PaintedBox box)
    {
        if (shadow.Blur <= 0) return null;
        var (_, _, width, height, radii) = Edge(box, shadow.Inset);
        if (width <= 0 || height <= 0) return null;
        var grow = shadow.Inset ? -shadow.Spread : shadow.Spread;
        radii = radii.Grow(grow, width, height);
        width += 2 * grow;
        height += 2 * grow;
        if (width <= 0 || height <= 0 || shadow.Inset && radii.Consume(width, height)) return null;
        var color = new Rgb(shadow.Color.R, shadow.Color.G, shadow.Color.B);
        return shadow.Inset
            ? new(width, height, shadow.Blur, color, radii,
                new InsetHole(shadow.X + shadow.Spread, shadow.Y + shadow.Spread, width - 2 * grow, height - 2 * grow))
            : new(width, height, shadow.Blur, color, radii);
    }

    /// <summary>The box a shadow is cast by: the border box, or the padding box for an inset one.</summary>
    internal static (double Left, double Top, double Width, double Height, CornerRadii Radii) Edge(PaintedBox box, bool inset)
    {
        var radii = PdfRoundedBox.Radii(box);
        if (!inset) return (box.X, box.Top, box.Width, box.Height, radii);
        var s = box.Style;
        double left = s.BorderLeft.EffectiveWidth, top = s.BorderTop.EffectiveWidth, right = s.BorderRight.EffectiveWidth, bottom = s.BorderBottom.EffectiveWidth;
        return (box.X + left, box.Top + top, box.Width - left - right, box.Height - top - bottom, radii.Inset(left, top, right, bottom));
    }

    // Three passes of a box this wide; an even width takes one pass a pixel wider to stay centred.
    private static int Window(double sigma) => Math.Max(1, (int)Math.Floor(sigma * 3 * Math.Sqrt(2 * Math.PI) / 4 + 0.5));

    private static int KernelLength(double sigma)
    {
        if (sigma < 2) return 2 * Math.Max(1, (int)Math.Ceiling(3 * sigma)) + 1;
        var window = Window(sigma);
        return 3 * window - (window % 2 == 1 ? 2 : 1);
    }

    // The blur kernel over mask pixels, summing to one, with its centre in the middle.
    private static double[] Kernel(double sigma)
    {
        if (sigma < 2)
        {
            var radius = Math.Max(1, (int)Math.Ceiling(3 * sigma));
            var gauss = new double[2 * radius + 1];
            var total = 0d;
            for (var i = 0; i < gauss.Length; i++) total += gauss[i] = Math.Exp(-(i - radius) * (i - radius) / (2 * sigma * sigma));
            for (var i = 0; i < gauss.Length; i++) gauss[i] /= total;
            return gauss;
        }
        var window = Window(sigma);
        return Box(Box(Box([1d], window), window), window % 2 == 1 ? window : window + 1);

        // One box pass as a running sum, so the cost does not grow with the width of the box.
        static double[] Box(double[] source, int width)
        {
            var result = new double[source.Length + width - 1];
            var sum = 0d;
            for (var i = 0; i < result.Length; i++)
            {
                if (i < source.Length) sum += source[i];
                if (i >= width) sum -= source[i - width];
                result[i] = sum / width;
            }
            return result;
        }
    }

    // The coverage along one axis at each sample centre: the antialiased box between two points of the
    // image, blurred by the kernel. The running sum of the kernel makes each sample two lookups.
    private double[] Profile(int count, double start, double end, double[] kernel)
    {
        var sums = Sums(kernel);
        var profile = new double[count];
        for (var i = 0; i < count; i++)
        {
            var at = (i + 0.5) * step;
            profile[i] = Math.Clamp(Integral(kernel, sums, (at - start) * MaskScale) - Integral(kernel, sums, (at - end) * MaskScale), 0, 1);
        }
        return profile;
    }

    // sums[i] is the integral of the kernel, spread over one pixel each, up to i - 0.5 pixels from its start.
    private static double[] Sums(double[] kernel)
    {
        var sums = new double[kernel.Length + 2];
        for (var i = 0; i < kernel.Length; i++) sums[i + 1] = sums[i] + kernel[i];
        sums[^1] = sums[^2];
        return sums;
    }

    // The part of the kernel up to a distance in mask pixels from its centre.
    private static double Integral(double[] kernel, double[] sums, double pixels)
    {
        var at = pixels + kernel.Length / 2d;
        if (at <= 0) return 0;
        if (at >= kernel.Length) return 1;
        var whole = (int)at;
        return sums[whole] + (at - whole) * kernel[whole];
    }

    // The blur of any outline: what it covers, blurred along the rows and then down the columns.
    private void BuildOutline(ShadowOutline outline, double[] kernel, CancellationToken cancellation)
    {
        var covered = outline.Coverage(Columns, Rows, key.Width / outline.Width / step, ShapeX / step, cancellation);
        var row = new double[Columns];
        var column = new double[Rows];
        var work = new double[Math.Max(Columns, Rows) + 1];
        for (var y = 0; y < Rows; y++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (var x = 0; x < Columns; x++) row[x] = covered[y * Columns + x];
            BlurColumn(row, work, kernel);
            for (var x = 0; x < Columns; x++) covered[y * Columns + x] = (float)row[x];
        }
        var samples = new byte[covered.Length];
        for (var x = 0; x < Columns; x++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (var y = 0; y < Rows; y++) column[y] = covered[y * Columns + x];
            BlurColumn(column, work, kernel);
            for (var y = 0; y < Rows; y++) samples[y * Columns + x] = (byte)Math.Round(255 * Math.Clamp(column[y], 0, 1));
        }
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true)) zlib.Write(samples);
        Mask = compressed.ToArray();
    }

    // Rows of a corner are measured this many times across their height.
    private const int RowSlices = 4;

    // The blur of a rounded rectangle: every row of samples covers one span, blurred exactly along the row,
    // and each column of those is then blurred by running sums, so the cost does not grow with the blur.
    private void BuildRounded(double[] kernel, double frame, double[]? frameAcross, double[]? frameDown, CancellationToken cancellation)
    {
        var r = key.Radii;
        var sums = Sums(kernel);
        var upper = Math.Max(r.TopLeftY, r.TopRightY);
        var lower = key.Height - Math.Max(r.BottomLeftY, r.BottomRightY);
        // Each slice: its row, its share of the row that the shape covers, and the ends of its span.
        List<(int Row, double Share, double Left, double Right)> slices = [];
        var (firstX, lastX) = Cut(ShapeX, key.Width, key.Hole?.BoxWidth, frame);
        var (firstY, lastY) = Cut(ShapeY, key.Height, key.Hole?.BoxHeight, frame);
        for (var y = 0; y < Rows + 2 * pad; y++)
        {
            var from = (y - pad) * step - ShapeY;
            var top = Math.Max(firstY - ShapeY, from);
            var bottom = Math.Min(lastY - ShapeY, from + step);
            if (bottom <= top) continue;
            var count = bottom <= upper || top >= lower || top < upper || bottom > lower ? RowSlices : 1;
            for (var i = 0; i < count; i++)
            {
                var at = top + (bottom - top) * (i + 0.5) / count;
                var left = Math.Max(Corner(r.TopLeftX, r.TopLeftY, at), Corner(r.BottomLeftX, r.BottomLeftY, key.Height - at));
                var right = key.Width - Math.Max(Corner(r.TopRightX, r.TopRightY, at), Corner(r.BottomRightX, r.BottomRightY, key.Height - at));
                left = Math.Max(left, firstX - ShapeX);
                right = Math.Min(right, lastX - ShapeX);
                if (right > left) slices.Add((y, (bottom - top) / step / count, left, right));
            }
        }
        var samples = new byte[checked(Columns * Rows)];
        var column = new double[Rows + 2 * pad];
        var work = new double[column.Length + 1];
        // Between the corners every column is the same.
        var plainFrom = Math.Max(firstX - ShapeX, Math.Max(r.TopLeftX, r.BottomLeftX)) + reach;
        var plainTo = Math.Min(lastX - ShapeX, key.Width - Math.Max(r.TopRightX, r.BottomRightX)) - reach;
        var plain = false;
        for (var x = 0; x < Columns; x++)
        {
            cancellation.ThrowIfCancellationRequested();
            var at = (x + 0.5) * step - ShapeX;
            var isPlain = at >= plainFrom && at <= plainTo;
            if (!isPlain || !plain)
            {
                Array.Clear(column);
                foreach (var (row, share, left, right) in slices)
                    column[row] += share * (Integral(kernel, sums, (at - left) * MaskScale) - Integral(kernel, sums, (at - right) * MaskScale));
                BlurColumn(column, work, kernel);
            }
            plain = isPlain;
            for (var y = 0; y < Rows; y++) samples[y * Columns + x] = Sample(column[y + pad], frameAcross, frameDown, x, y);
        }
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true)) zlib.Write(samples);
        Mask = compressed.ToArray();

        // How far a corner's curve cuts into the row at a depth below the corner's edge.
        static double Corner(double radiusX, double radiusY, double depth)
        {
            if (radiusX <= 0 || radiusY <= 0 || depth >= radiusY) return 0;
            var up = 1 - depth / radiusY;
            return radiusX * (1 - Math.Sqrt(Math.Max(0, 1 - up * up)));
        }
    }

    // The kernel applied to a line of samples in place.
    private void BlurColumn(double[] column, double[] work, double[] kernel)
    {
        var perSample = step * MaskScale;
        var sigma = key.Blur / 2 * MaskScale;
        if (sigma < 2)
        {
            Array.Copy(column, work, column.Length);
            var half = (kernel.Length - 1) / 2;
            // Coarser samples than mask pixels are at least as wide as this kernel's deviation; they take the nearest one.
            for (var i = 0; i < column.Length; i++)
            {
                var sum = 0d;
                for (var k = 0; k < kernel.Length; k++)
                {
                    var from = i + (int)Math.Round((k - half) / perSample);
                    if (from >= 0 && from < column.Length) sum += kernel[k] * work[from];
                }
                column[i] = sum;
            }
            return;
        }
        // Three box passes. The first two of an even width are half a pixel off centre, in opposite directions.
        var window = Window(sigma);
        var even = window % 2 == 0;
        Pass(window, even ? 0.5 : 0);
        Pass(window, even ? -0.5 : 0);
        Pass(even ? window + 1 : window, 0);

        void Pass(int pixels, double shift)
        {
            var width = pixels / perSample;
            work[0] = 0;
            for (var i = 0; i < column.Length; i++) work[i + 1] = work[i] + column[i];
            for (var i = 0; i < column.Length; i++)
            {
                var centre = i + 0.5 + shift / perSample;
                column[i] = (Sum(centre + width / 2) - Sum(centre - width / 2)) / width;
            }
        }

        double Sum(double at)
        {
            if (at <= 0) return 0;
            if (at >= column.Length) return work[column.Length];
            var whole = (int)at;
            return work[whole] + (at - whole) * (work[whole + 1] - work[whole]);
        }
    }
}
