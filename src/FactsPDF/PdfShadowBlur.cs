using System.IO.Compression;

namespace FactsPDF;

/// <summary>The size, blur radius, colour and corner radii of one blurred outer box-shadow, in points. Shadows that
/// agree on all of them share one PDF image; shadows that differ only in colour share its soft mask.</summary>
internal sealed record ShadowBlurKey(double Width, double Height, double Blur, Rgb Color, CornerRadii Radii = default)
{
    internal ShadowBlurKey Shape => this with { Color = default };
}

/// <summary>
/// A blurred outer box-shadow as Chrome prints it (CSS Backgrounds 3, section 7.2): the shadow rectangle
/// blurred with a standard deviation of half the blur radius. Chrome's PDF holds the shadow as a mask
/// rendered at 300 dpi, blurred by a true Gaussian below two mask pixels of deviation and by three box
/// filters above, which end sooner and are a little narrower than the Gaussian they stand for. The same
/// kernel is used here, so the shadow fades where Chrome's does. The blur of a rectangle is the product
/// of one profile along each axis; a rounded one is blurred along its rows and then down its columns. It is written as a one-pixel image of the colour with a grey soft mask
/// of the coverage, reaching as far past the rectangle as the kernel does. This type is that mask: its
/// size is known at once, and its samples are computed by <see cref="Build"/>.
/// </summary>
internal sealed class PdfShadowBlur
{
    // Three mask samples per CSS pixel, finer than the pixels of a 144 dpi rendering, so the steps of the
    // mask do not show; a larger shadow is sampled more coarsely to stay under this count.
    private const double MaxSamples = 8_000_000;
    private const double FinestStep = 0.25;

    /// <summary>How far the image reaches past the shadow rectangle on each side, in points.</summary>
    internal double Reach { get; }
    /// <summary>The painted width and height of the image, in points.</summary>
    internal double ImageWidth { get; }
    internal double ImageHeight { get; }
    internal int Columns { get; }
    internal int Rows { get; }
    /// <summary>The zlib-compressed coverage samples, one byte each, top row first; empty until built.</summary>
    internal byte[] Mask { get; private set; } = [];
    internal long Samples => (long)Columns * Rows;

    /// <summary>The largest blur radius drawn, in points; its kernel is about 12,000 mask pixels long.</summary>
    internal const double MaxBlur = 1000;

    private readonly ShadowBlurKey key;
    private readonly double step;

    // Mask pixels per point in Chrome's PDF.
    private const double MaskScale = 300d / 72;

    internal PdfShadowBlur(ShadowBlurKey key)
    {
        this.key = key;
        // Half the kernel, plus the pixel an antialiased edge spreads over.
        Reach = ((KernelLength(key.Blur / 2 * MaskScale) - 1) / 2d + 1) / MaskScale;
        var width = key.Width + 2 * Reach;
        var height = key.Height + 2 * Reach;
        // The columns of a rounded shadow are filtered on the mask's own pixels.
        step = Math.Max(key.Radii.Any ? 1 / MaskScale : FinestStep, Math.Sqrt(width * height / MaxSamples));
        Columns = Math.Max(1, (int)Math.Ceiling(width / step));
        Rows = Math.Max(1, (int)Math.Ceiling(height / step));
        ImageWidth = Columns * step;
        ImageHeight = Rows * step;
    }

    /// <summary>Computes and compresses the samples.</summary>
    internal void Build(CancellationToken cancellation)
    {
        var kernel = Kernel(key.Blur / 2 * MaskScale);
        if (key.Radii.Any)
        {
            BuildRounded(kernel, cancellation);
            return;
        }
        var across = Profile(Columns, step, key.Width, kernel, Reach);
        var down = Profile(Rows, step, key.Height, kernel, Reach);
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            var row = new byte[Columns];
            for (var y = 0; y < Rows; y++)
            {
                cancellation.ThrowIfCancellationRequested();
                for (var x = 0; x < Columns; x++) row[x] = (byte)Math.Round(255 * across[x] * down[y]);
                zlib.Write(row);
            }
        }
        Mask = compressed.ToArray();
    }

    /// <summary>The key of a shadow layer on a border box, or null when the layer has no blur to draw.</summary>
    internal static ShadowBlurKey? KeyOf(BoxShadow shadow, PaintedBox box)
    {
        if (shadow.Inset || shadow.Blur <= 0) return null;
        var width = box.Width + 2 * shadow.Spread;
        var height = box.Height + 2 * shadow.Spread;
        return width > 0 && height > 0 ? new ShadowBlurKey(width, height, shadow.Blur, new Rgb(shadow.Color.R, shadow.Color.G, shadow.Color.B),
            PdfRoundedBox.Radii(box).Grow(shadow.Spread, box.Width, box.Height)) : null;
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

    // The coverage along one axis at each sample centre: the antialiased box of the given length in
    // points, blurred by the kernel. The running sum of the kernel makes each sample two lookups.
    private static double[] Profile(int count, double step, double length, double[] kernel, double reach)
    {
        var sums = Sums(kernel);
        var profile = new double[count];
        for (var i = 0; i < count; i++)
        {
            var at = ((i + 0.5) * step - reach) * MaskScale;
            profile[i] = Math.Clamp(Integral(kernel, sums, at) - Integral(kernel, sums, at - length * MaskScale), 0, 1);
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

    // Rows of a corner are measured this many times across their height.
    private const int RowSlices = 4;

    // The blur of a rounded rectangle: every row of samples covers one span, blurred exactly along the row,
    // and each column of those is then blurred by running sums, so the cost does not grow with the blur.
    private void BuildRounded(double[] kernel, CancellationToken cancellation)
    {
        var r = key.Radii;
        var sums = Sums(kernel);
        var upper = Math.Max(r.TopLeftY, r.TopRightY);
        var lower = key.Height - Math.Max(r.BottomLeftY, r.BottomRightY);
        // Each slice: its row, its share of the row that the shape covers, and the ends of its span.
        List<(int Row, double Share, double Left, double Right)> slices = [];
        for (var y = 0; y < Rows; y++)
        {
            var from = y * step - Reach;
            var top = Math.Max(0, from);
            var bottom = Math.Min(key.Height, from + step);
            if (bottom <= top) continue;
            var count = bottom <= upper || top >= lower || top < upper || bottom > lower ? RowSlices : 1;
            for (var i = 0; i < count; i++)
            {
                var at = top + (bottom - top) * (i + 0.5) / count;
                var left = Math.Max(Cut(r.TopLeftX, r.TopLeftY, at), Cut(r.BottomLeftX, r.BottomLeftY, key.Height - at));
                var right = key.Width - Math.Max(Cut(r.TopRightX, r.TopRightY, at), Cut(r.BottomRightX, r.BottomRightY, key.Height - at));
                if (right > left) slices.Add((y, (bottom - top) / step / count, left, right));
            }
        }
        var samples = new byte[checked(Columns * Rows)];
        var column = new double[Rows];
        var work = new double[Rows + 1];
        // Between the corners every column is the same.
        var plainFrom = Math.Max(r.TopLeftX, r.BottomLeftX) + Reach;
        var plainTo = key.Width - Math.Max(r.TopRightX, r.BottomRightX) - Reach;
        var plain = -1;
        for (var x = 0; x < Columns; x++)
        {
            cancellation.ThrowIfCancellationRequested();
            var at = (x + 0.5) * step - Reach;
            var isPlain = at >= plainFrom && at <= plainTo;
            if (isPlain && plain >= 0)
            {
                for (var y = 0; y < Rows; y++) samples[y * Columns + x] = samples[y * Columns + plain];
                continue;
            }
            Array.Clear(column);
            foreach (var (row, share, left, right) in slices)
                column[row] += share * (Integral(kernel, sums, (at - left) * MaskScale) - Integral(kernel, sums, (at - right) * MaskScale));
            BlurColumn(column, work, kernel);
            for (var y = 0; y < Rows; y++) samples[y * Columns + x] = (byte)Math.Round(255 * Math.Clamp(column[y], 0, 1));
            if (isPlain) plain = x;
        }
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true)) zlib.Write(samples);
        Mask = compressed.ToArray();

        // How far a corner's curve cuts into the row at a depth below the corner's edge.
        static double Cut(double radiusX, double radiusY, double depth)
        {
            if (radiusX <= 0 || radiusY <= 0 || depth >= radiusY) return 0;
            var up = 1 - depth / radiusY;
            return radiusX * (1 - Math.Sqrt(Math.Max(0, 1 - up * up)));
        }
    }

    // The kernel applied to a column of samples in place.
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
