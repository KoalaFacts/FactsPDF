using System.IO.Compression;

namespace FactsPDF;

/// <summary>The size, blur radius and colour of one blurred outer box-shadow, in points. Shadows that
/// agree on all of them share one PDF image; shadows that differ only in colour share its soft mask.</summary>
internal readonly record struct ShadowBlurKey(double Width, double Height, double Blur, Rgb Color)
{
    internal ShadowBlurKey Shape => this with { Color = default };
}

/// <summary>
/// A blurred outer box-shadow as Chrome prints it (CSS Backgrounds 3, section 7.2): the shadow rectangle
/// blurred with a standard deviation of half the blur radius. Chrome's PDF holds the shadow as a mask
/// rendered at 300 dpi, blurred by a true Gaussian below two mask pixels of deviation and by three box
/// filters above, which end sooner and are a little narrower than the Gaussian they stand for. The same
/// kernel is used here, so the shadow fades where Chrome's does. The blur of a rectangle is the product
/// of one profile along each axis. It is written as a one-pixel image of the colour with a grey soft mask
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
        step = Math.Max(FinestStep, Math.Sqrt(width * height / MaxSamples));
        Columns = Math.Max(1, (int)Math.Ceiling(width / step));
        Rows = Math.Max(1, (int)Math.Ceiling(height / step));
        ImageWidth = Columns * step;
        ImageHeight = Rows * step;
    }

    /// <summary>Computes and compresses the samples.</summary>
    internal void Build(CancellationToken cancellation)
    {
        var kernel = Kernel(key.Blur / 2 * MaskScale);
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
    internal static ShadowBlurKey? KeyOf(BoxShadow shadow, double boxWidth, double boxHeight)
    {
        if (shadow.Inset || shadow.Blur <= 0) return null;
        var width = boxWidth + 2 * shadow.Spread;
        var height = boxHeight + 2 * shadow.Spread;
        return width > 0 && height > 0 ? new ShadowBlurKey(width, height, shadow.Blur, new Rgb(shadow.Color.R, shadow.Color.G, shadow.Color.B)) : null;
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
        // sums[i] is the integral of the kernel, spread over one pixel each, up to i - 0.5 pixels from its start.
        var sums = new double[kernel.Length + 2];
        for (var i = 0; i < kernel.Length; i++) sums[i + 1] = sums[i] + kernel[i];
        sums[^1] = sums[^2];
        var half = (kernel.Length - 1) / 2d;
        double Integral(double pixels)
        {
            var at = pixels + half + 0.5;
            if (at <= 0) return 0;
            if (at >= kernel.Length) return 1;
            var whole = (int)at;
            return sums[whole] + (at - whole) * kernel[whole];
        }
        var profile = new double[count];
        for (var i = 0; i < count; i++)
        {
            var at = ((i + 0.5) * step - reach) * MaskScale;
            profile[i] = Math.Clamp(Integral(at) - Integral(at - length * MaskScale), 0, 1);
        }
        return profile;
    }
}
