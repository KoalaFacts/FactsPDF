namespace FactsPDF;

/// <summary>Shared image content and outer-box geometry; all percentages use containing width.</summary>
internal static class ImageLayout
{
    internal readonly record struct Geometry(double Left, double Top, double Width, double Height,
        double OuterWidth, double OuterHeight)
    {
        /// <summary>The margins of an inline image, which its line is laid out with; a block image's are its container's.</summary>
        internal (double Left, double Top, double Right, double Bottom) Margin { get; init; }
        internal double MarginWidth => OuterWidth + Margin.Left + Margin.Right;
        internal double MarginHeight => OuterHeight + Margin.Top + Margin.Bottom;
    }

    /// <summary>The corners of an image's content box: its border-radius less the border and padding around it.</summary>
    internal static CornerRadii ContentRadii(BoxStyle style, double left, double top, double width, double height,
        double outerWidth, double outerHeight) =>
        style.Corners is { } corners
            ? corners.Resolve(outerWidth, outerHeight).Fit(outerWidth, outerHeight)
                .Inset(left, top, outerWidth - left - width, outerHeight - top - height)
            : default;

    /// <summary>The geometry of an inline image with its margins; automatic ones are zero (CSS 2.1 section 10.3.2).</summary>
    internal static Geometry ResolveInline(ImageNode image, double containingWidth)
    {
        var style = image.BoxStyle;
        double Margin(CssLength length) => Checked(length.Resolve(containingWidth), image.SourceOffset);
        // A negative vertical margin pulls the image over its line; the line still needs a box with a height.
        double Pull(CssLength length) => length.Value < 0 ? -Margin(length with { Value = -length.Value }) : Margin(length);
        var placed = Resolve(image, containingWidth) with
        {
            Margin = (style.MarginLeftAuto ? 0 : Margin(style.MarginLeft), Pull(style.MarginTop),
                style.MarginRightAuto ? 0 : Margin(style.MarginRight), Pull(style.MarginBottom))
        };
        if (placed.MarginHeight < 0)
            throw new FactsPdfException("FPDF1201", "Negative vertical margins larger than the image are not supported.", image.SourceOffset);
        return placed;
    }

    /// <summary>What <see cref="IntrinsicWidths"/> gives with the margins of an inline image; a percentage margin counts as zero.</summary>
    internal static (double Min, double Max) InlineIntrinsicWidths(ImageNode image)
    {
        var style = image.BoxStyle;
        var margins = (style.MarginLeftAuto || style.MarginLeft.IsPercent ? 0 : style.MarginLeft.Value)
            + (style.MarginRightAuto || style.MarginRight.IsPercent ? 0 : style.MarginRight.Value);
        var (min, max) = IntrinsicWidths(image);
        return (min + margins, max + margins);
    }

    internal static Geometry Resolve(ImageNode image, double containingWidth)
    {
        var style = image.BoxStyle;
        double Resolve(CssLength length) => Checked(length.Resolve(containingWidth), image.SourceOffset);
        var left = Resolve(style.PaddingLeft) + style.BorderLeft.EffectiveWidth;
        var right = Resolve(style.PaddingRight) + style.BorderRight.EffectiveWidth;
        var top = Resolve(style.PaddingTop) + style.BorderTop.EffectiveWidth;
        var bottom = Resolve(style.PaddingBottom) + style.BorderBottom.EffectiveWidth;
        // A direct image retains its pixel aspect ratio. The used width is first
        // chosen from its natural or specified measure, then bounded in the
        // declared box-sizing space. min-width wins over max-width, as for
        // report panels. Percentages always use the actual containing width,
        // including the combined track width for a colspan image cell.
        var edges = Checked(left + right, image.SourceOffset);
        var verticalEdges = Checked(top + bottom, image.SourceOffset);
        // A physical CSS height is an actual image-matrix dimension, not a
        // syntactic hint. With auto width, derive width from the pixel ratio;
        // with two explicit dimensions, the PDF image is deliberately stretched.
        // Width bounds remain independent when height is explicitly fixed.
        var fixedHeight = style.Height is { } specifiedHeight
            ? Checked(Resolve(specifiedHeight) - (style.BorderBoxSizing ? verticalEdges : 0),
                image.SourceOffset)
            : (double?)null;
        var width = style.Width is { } specified
            ? Resolve(specified) - (style.BorderBoxSizing ? edges : 0)
            : fixedHeight is { } h
                ? h * image.RatioWidth / image.RatioHeight // clamp after min/max-width
                : image.NaturalWidth;
        var measure = style.BorderBoxSizing ? width + edges : width;
        if (style.MaxWidth is { } max) measure = Math.Min(measure, Resolve(max));
        if (style.MinWidth is { } min) measure = Math.Max(measure, Resolve(min));
        width = Checked(measure - (style.BorderBoxSizing ? edges : 0), image.SourceOffset);
        // A vertical limit measures the same content-box/border-box space as
        // height. With auto height, limit the PDF matrix proportionally on
        // both axes; with explicit height, preserve the independent width.
        // The minimum wins over a contradictory maximum, as for width.
        var unconstrainedHeight = fixedHeight ?? width * image.RatioHeight / image.RatioWidth;
        var heightMeasure = unconstrainedHeight + (style.BorderBoxSizing ? verticalEdges : 0);
        if (style.MaxHeight is { } maxHeight)
            heightMeasure = Math.Min(heightMeasure, Resolve(maxHeight));
        if (style.MinHeight is { } minHeight)
            heightMeasure = Math.Max(heightMeasure, Resolve(minHeight));
        // Preserve the legacy height:auto computation byte-for-byte when no
        // vertical bound is present; border-box arithmetic can otherwise
        // introduce a rounding difference in every existing image PDF.
        var height = style.MinHeight.HasValue || style.MaxHeight.HasValue
            ? Checked(heightMeasure - (style.BorderBoxSizing ? verticalEdges : 0), image.SourceOffset)
            : Checked(unconstrainedHeight, image.SourceOffset);
        // A width of its own stays what it is: only an automatic one follows the height (CSS 2 section 10.4).
        if (fixedHeight is null && (style.Width is null || style.FillsWidth) && (style.MinHeight.HasValue || style.MaxHeight.HasValue)
            && Math.Abs(height - unconstrainedHeight) > 0.00000001)
        {
            // Height:auto preserves pixel aspect even after a CSS width cap.
            // Reject mutually unsatisfiable min/max-width versus height bounds
            // rather than silently throwing away either author's constraint.
            width = Checked(height * image.RatioWidth / image.RatioHeight, image.SourceOffset);
            var resultingWidth = width + (style.BorderBoxSizing ? edges : 0);
            // The existing width clamp applies max first, then min: when
            // min-width exceeds max-width the effective upper bound is the
            // minimum, not infinity. Otherwise vertical constraints would
            // silently override both specified horizontal limits.
            var minBound = style.MinWidth is { } minWidth ? Resolve(minWidth) : 0;
            var maxBound = style.MaxWidth is { } maxWidth
                ? Math.Max(Resolve(maxWidth), minBound)
                : double.PositiveInfinity;
            if (resultingWidth + 0.000001 < minBound ||
                resultingWidth > maxBound + 0.000001)
                throw new FactsPdfException("FPDF1302",
                    "Image height and width constraints cannot preserve the intrinsic aspect ratio.", image.SourceOffset);
        }
        var outerWidth = Checked(width + edges, image.SourceOffset);
        var outerHeight = Checked(height + verticalEdges, image.SourceOffset);
        // A zero-sized image keeps its (empty) box and paints nothing, as in a browser.
        return new(left, top, width, height, outerWidth, outerHeight);
    }

    /// <summary>
    /// The outer widths an image contributes to the min-content and max-content sizes of its
    /// container (an automatic table column, a flex item), where a percentage has nothing to resolve
    /// against yet. A percentage width behaves as auto and a percentage max-width as none, so the
    /// max-content contribution is the image's natural (or otherwise specified) width; and such an
    /// image is compressible (CSS Sizing 3, 5.2.2), so its min-content contribution is only its fixed
    /// min-width, padding and borders. Chrome sizes the column the same way and then resolves the
    /// percentage against the column it got.
    /// </summary>
    internal static (double Min, double Max) IntrinsicWidths(ImageNode image)
    {
        var style = image.BoxStyle;
        if (style.MinWidth is { IsPercent: true }
            || style.Height is { IsPercent: true } || style.MinHeight is { IsPercent: true } || style.MaxHeight is { IsPercent: true }
            || style.PaddingLeft.IsPercent || style.PaddingRight.IsPercent || style.PaddingTop.IsPercent || style.PaddingBottom.IsPercent)
            throw new FactsPdfException("FPDF1302",
                "Percentage image heights, min-width and padding are not supported where the container is sized from its content (automatic table layout, a flex item); give every column an explicit col width.", image.SourceOffset);
        var compressible = style.Width is { IsPercent: true } || style.MaxWidth is { IsPercent: true };
        // Without percentages the outer width does not depend on the containing width; the largest
        // supported length only lets the fit check pass.
        if (!compressible) { var fixedWidth = Resolve(image, 14_400).OuterWidth; return (fixedWidth, fixedWidth); }
        var edges = style.PaddingLeft.Value + style.BorderLeft.EffectiveWidth + style.PaddingRight.Value + style.BorderRight.EffectiveWidth;
        // An svg without a viewBox has no aspect ratio to derive a width from: with its percentage
        // width read as auto it is the default 300px wide whatever its height (measured in Chrome).
        CssLength? automatic = image.Vector is { ViewBox: null } ? new CssLength(image.NaturalWidth + (style.BorderBoxSizing ? edges : 0)) : null;
        var natural = image with
        {
            BoxStyle = style with
            {
                Width = style.Width is { IsPercent: true } ? automatic : style.Width,
                MaxWidth = style.MaxWidth is { IsPercent: true } ? null : style.MaxWidth,
            },
        };
        var geometry = Resolve(natural, 14_400);
        var floor = style.MinWidth is { } min ? Math.Max(0, min.Value - (style.BorderBoxSizing ? edges : 0)) : 0;
        return (Math.Min(geometry.OuterWidth, floor + edges), geometry.OuterWidth);
    }

    private static double Checked(double value, int offset)
    {
        if (!double.IsFinite(value) || value < 0 || value > 14_400)
            throw new FactsPdfException("FPDF1302", "Resolved box length exceeds supported bounds.", offset);
        return value;
    }
}
