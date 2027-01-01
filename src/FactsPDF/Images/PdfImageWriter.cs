using System.Text;

namespace FactsPDF;

// The same identity-based registry, placement and binary writer serve both font paths.
internal sealed class PdfImageWriter
{
    private const string Number = "0.######";
    private readonly Dictionary<PdfImage, int> indices = new(ReferenceEqualityComparer.Instance);
    private readonly List<(PdfImage Image, bool Mask)> images = [];
    // Blurred box-shadows (PdfShadowBlur), numbered after the images: first the soft masks, one for each
    // size and blur, then a one-pixel colour image for each colour a mask is used with.
    private const long MaxShadowSamples = 32_000_000;
    private readonly Dictionary<ShadowBlurKey, int> maskIndices = [];
    private readonly List<PdfShadowBlur> masks = [];
    private readonly Dictionary<ShadowBlurKey, int> shadowIndices = [];
    private readonly List<(Rgb Color, int Mask)> shadows = [];
    // The soft masks of translucent gradients (PdfGradients), numbered after the shadows.
    private readonly List<GradientMask> gradients = [];
    private readonly Dictionary<GradientMask, int> gradientIndices = [];
    // The colour profiles of the images, numbered last; images with the same one share it.
    private readonly List<byte[]> profiles = [];
    internal int ObjectCount => images.Count + masks.Count + shadows.Count + gradients.Count + profiles.Count;
    /// <summary>The object number of the first image, set before any page is written.</summary>
    internal int FirstObject { get; set; }

    internal PdfImageWriter(List<LayoutPage> pages, int maxOutputBytes, CancellationToken cancellation)
    {
        foreach (var page in pages)
            foreach (var image in Rasters(page))
            {
                cancellation.ThrowIfCancellationRequested();
                if (indices.TryAdd(image, images.Count))
                {
                    images.Add((image, false));
                    if (image.HasAlpha) images.Add((image, true));
                    if (image.Profile is { } profile && ProfileIndex(profile) < 0) profiles.Add(profile);
                }
            }
        long samples = 0;
        foreach (var page in pages)
            foreach (var key in ShadowKeys(page))
            {
                cancellation.ThrowIfCancellationRequested();
                if (shadowIndices.ContainsKey(key)) continue;
                if (!maskIndices.TryGetValue(key.Shape, out var mask))
                {
                    // The limits are checked on the sizes alone, before any mask is computed.
                    if (key.Blur > PdfShadowBlur.MaxBlur)
                        throw new FactsPdfException("FPDF1401", "A box-shadow blur radius above 1000pt is not drawn.");
                    if (key.Hole is not null && key.Blur > PdfShadowBlur.MaxInsetBlur)
                        throw new FactsPdfException("FPDF1202", "An inset box-shadow with a blur radius above 60pt is not supported; Chrome cuts its blur short.");
                    var blur = new PdfShadowBlur(key.Shape);
                    samples += blur.Samples;
                    if (samples > MaxShadowSamples)
                        throw new FactsPdfException("FPDF1401", "The document's blurred box-shadows exceed the shadow mask limit.");
                    maskIndices.Add(key.Shape, mask = masks.Count);
                    masks.Add(blur);
                }
                shadowIndices.Add(key, shadows.Count);
                shadows.Add((key.Color, mask));
            }
        long gradientBytes = 0;
        void Register(PaintedBox box)
        {
            if (box.Style.Gradient is null) return;
            cancellation.ThrowIfCancellationRequested();
            if (PdfGradients.MaskOf(box) is not { } mask || !gradientIndices.TryAdd(mask, gradients.Count)) return;
            Check(gradientBytes += mask.Shading.Length, maxOutputBytes);
            gradients.Add(mask);
        }
        foreach (var page in pages)
        {
            foreach (var box in page.PaintBoxes) Register(box);
            foreach (var placed in page.Images)
                if (placed.Decoration is { } decoration) Register(decoration);
        }
        long bytes = 0;
        foreach (var mask in masks)
        {
            mask.Build(cancellation);
            bytes += mask.Mask.Length;
            Check(bytes, maxOutputBytes);
        }
    }

    // The raster images a page paints: its placed images, then the backgrounds of its boxes and of the inline
    // boxes that travel with its images. An svg is painted in the content stream itself and needs no XObject.
    private static IEnumerable<PdfImage> Rasters(LayoutPage page) => HasRasters(page) ? EachRaster(page) : [];

    // Most pages have none, and answering that allocates nothing.
    private static bool HasRasters(LayoutPage page)
    {
        foreach (var box in page.PaintBoxes)
            if (box.Style.BackgroundImage is not null) return true;
        foreach (var placed in page.Images)
            if (placed.Image is { Svg: null } || placed.Decoration?.Style.BackgroundImage is not null) return true;
        return false;
    }

    private static IEnumerable<PdfImage> EachRaster(LayoutPage page)
    {
        foreach (var placed in page.Images)
            if (placed.Image is { Svg: null } image) yield return image;
        foreach (var box in page.PaintBoxes)
            if (box.Style.BackgroundImage is { } background) yield return background.Image;
        foreach (var placed in page.Images)
            if (placed.Decoration?.Style.BackgroundImage is { } background) yield return background.Image;
    }

    /// <summary>The resource name of an image registered from the pages.</summary>
    internal string Name(PdfImage image) => FormattableString.Invariant($"Im{indices[image] + 1}");

    // The blurred shadows a page paints, on its boxes and on the inline boxes that travel with its images.
    private static IEnumerable<ShadowBlurKey> ShadowKeys(LayoutPage page)
    {
        static IEnumerable<ShadowBlurKey> Of(PaintedBox box)
        {
            if (box.Style.Effects.Shadows is not { } layers || box.Width <= 0 || box.Height <= 0) yield break;
            foreach (var layer in layers)
                if (PdfShadowBlur.KeyOf(layer, box) is { } key) yield return key;
        }
        foreach (var box in page.PaintBoxes)
            foreach (var key in Of(box)) yield return key;
        foreach (var placed in page.Images)
        {
            if (placed.Decoration is { } decoration)
                foreach (var key in Of(decoration)) yield return key;
            if (placed.Vector is { } vector)
                foreach (var key in SvgPainter.ShadowKeys(vector, placed)) yield return key;
        }
    }

    /// <summary>The resource name and geometry of a blurred shadow registered from the pages.</summary>
    internal (string Name, PdfShadowBlur Blur) Shadow(ShadowBlurKey key)
    {
        var index = shadowIndices[key];
        return (FormattableString.Invariant($"Bs{index + 1}"), masks[shadows[index].Mask]);
    }

    private int ProfileIndex(byte[] profile) => profiles.FindIndex(known => known.AsSpan().SequenceEqual(profile));

    /// <summary>The object number of a gradient's mask registered from the pages.</summary>
    internal int GradientMask(GradientMask mask) => FirstObject + images.Count + masks.Count + shadows.Count + gradientIndices[mask];

    /// <summary>
    /// Appends the page's <c>/XObject</c> resource entries (nothing for a page without images). The
    /// byte limit applies to the entries alone, as when they were built as a separate string.
    /// </summary>
    internal void AppendResources(StringBuilder output, LayoutPage page, int firstObject, int limit, CancellationToken cancellation,
        List<int>? forms = null)
    {
        var pageShadows = shadows.Count == 0 ? null : ShadowKeys(page).Select(key => shadowIndices[key]).Distinct().Order().ToList();
        if (pageShadows is not { Count: > 0 } && !HasRasters(page))
        {
            // The transparency groups of opacity below 1 (PdfEffects) are XObjects too.
            if (forms is not { Count: > 0 }) return;
            output.Append(" /XObject <<");
            PdfEffects.AppendFormEntries(output, forms);
            output.Append(" >>");
            return;
        }
        var start = output.Length;
        output.Append(" /XObject <<"); var seen = new HashSet<int>();
        foreach (var index in pageShadows ?? [])
            output.Append(" /Bs").Append(index + 1).Append(' ').Append(firstObject + images.Count + masks.Count + index).Append(" 0 R");
        foreach (var image in Rasters(page))
        {
            cancellation.ThrowIfCancellationRequested();
            var index = indices[image];
            if (seen.Add(index)) output.Append(" /Im").Append(index + 1).Append(' ').Append(firstObject + index).Append(" 0 R");
            Check(output.Length - start, limit);
        }
        if (forms is { Count: > 0 }) PdfEffects.AppendFormEntries(output, forms);
        output.Append(" >>");
    }

    internal void Append(StringBuilder content, LayoutPage page, PdfOptions options, CancellationToken cancellation,
        ref PdfAlphaStates alpha, TagPlan? plan = null, MarkedContent? marks = null, int pageIndex = 0, bool outlines = false)
    {
        var clipping = page.Clips.Count == 0 ? null : new PdfClipping(page, PdfClipping.Kind.Images, options.PageHeight);
        var pageClip = page.IsTransformed ? null : PdfPageClip.For(page.Images, options);
        pageClip?.Open(content);
        for (var index = 0; index < page.Images.Count; index++)
        {
            var placed = page.Images[index];
            if (placed.IsOutline != outlines) continue;
            clipping?.Enter(content, index);
            cancellation.ThrowIfCancellationRequested();
            if (placed.Decoration is { } decoration)
            {
                marks?.Artifact(content);
                PdfPaintSerializer.Append(content,
                    [decoration with { X = placed.X + decoration.X, Top = placed.Top + decoration.Top }],
                    options.PageHeight, options.MaxOutputBytes, cancellation, ref alpha, images: this);
            }
            if (marks is not null && plan is not null)
            {
                var mcid = plan.ImageMcid(pageIndex, index);
                if (mcid >= 0) marks.Content(content, mcid, plan.ImageTag(pageIndex, index));
                else marks.Artifact(content);
            }
            if (placed.Vector is { } vector)
            {
                SvgPainter.Append(content, vector, placed, options, ref alpha, this);
                continue;
            }
            // An inline box's paint travels as a decoration with no image of its own.
            if (placed.Image is null) continue;
            var (imageX, imageTop, imageWidth, imageHeight) = (placed.X, placed.Top, placed.Width, placed.Height);
            content.Append("q ");
            if (placed.Opacity < 1) alpha.Select(content, new Rgb(0, 0, 0, placed.Opacity));
            // object-fit scales and positions the pixels inside the content box, which clips them, and so do rounded corners.
            if (placed.Placement is not null || placed.Radii.Any) AppendContentClip(content, placed, options.PageHeight, Number);
            if (placed.Placement is { } placement) (imageX, imageTop, imageWidth, imageHeight) = Fit(placed, placement);
            content.AppendInvariant(imageWidth, Number).Append(" 0 0 ").AppendInvariant(imageHeight, Number).Append(' ')
                .AppendInvariant(imageX, Number).Append(' ').AppendInvariant(options.PageHeight - imageTop - imageHeight, Number)
                .Append(" cm /Im").Append(indices[placed.Image!] + 1).Append(" Do Q\n");
            Check(content.Length, options.MaxOutputBytes);
        }
        clipping?.Finish(content);
        if (pageClip is not null) PdfPageClip.Close(content);
    }

    /// <summary>Paints the outlines of the page's inline boxes; the caller does so after the page's text.</summary>
    internal void AppendOutlines(StringBuilder content, LayoutPage page, PdfOptions options, CancellationToken cancellation,
        ref PdfAlphaStates alpha, MarkedContent? marks = null)
    {
        if (page.Images.Exists(static image => image.IsOutline))
            Append(content, page, options, cancellation, ref alpha, marks: marks, outlines: true);
    }

    /// <summary>Clips to the content box of an image with its rounded corners.</summary>
    internal static void AppendContentClip(StringBuilder content, PlacedImage placed, double pageHeight, string format)
    {
        var lower = pageHeight - placed.Top - placed.Height;
        if (placed.Radii.Any)
        {
            PdfRoundedBox.Path(content, placed.X, lower, placed.Width, placed.Height, placed.Radii);
            content.Append("W n ");
            return;
        }
        content.AppendInvariant(placed.X, format).Append(' ').AppendInvariant(lower, format).Append(' ')
            .AppendInvariant(placed.Width, format).Append(' ').AppendInvariant(placed.Height, format).Append(" re W n ");
    }

    // The used rectangle of the image's pixels inside the content box for object-fit and object-position:
    // the natural size is the pixel size at 0.75pt per pixel, scaled by the fit and placed by the position.
    internal static (double X, double Top, double Width, double Height) Fit(PlacedImage placed, ObjectPlacement placement)
    {
        if (placement.Fit == ObjectFit.Fill)
            return (placed.X + placement.X.Resolve(0), placed.Top + placement.Y.Resolve(0), placed.Width, placed.Height);
        var naturalWidth = placed.Image!.Width * 0.75;
        var naturalHeight = placed.Image.Height * 0.75;
        var contain = Math.Min(placed.Width / naturalWidth, placed.Height / naturalHeight);
        var scale = placement.Fit switch
        {
            ObjectFit.Contain => contain,
            ObjectFit.Cover => Math.Max(placed.Width / naturalWidth, placed.Height / naturalHeight),
            ObjectFit.None => 1,
            ObjectFit.ScaleDown => Math.Min(1, contain),
            _ => throw new InvalidOperationException("Fill needs no placement.")
        };
        var width = naturalWidth * scale;
        var height = naturalHeight * scale;
        return (placed.X + placement.X.Resolve(placed.Width - width), placed.Top + placement.Y.Resolve(placed.Height - height), width, height);
    }

    internal void WriteObject(Stream output, int index, int id, int limit, CancellationToken cancellation)
    {
        void WriteText(string text)
        {
            cancellation.ThrowIfCancellationRequested();
            Check(output.Position + text.Length, limit);
            output.Write(Encoding.ASCII.GetBytes(text));
        }
        var firstProfile = images.Count + masks.Count + shadows.Count + gradients.Count;
        if (index >= firstProfile)
        {
            var profile = profiles[index - firstProfile];
            WriteText(FormattableString.Invariant($"{id} 0 obj\n<< /N 3 /Alternate /DeviceRGB /Filter /FlateDecode /Length {profile.Length} >>\nstream\n"));
            Check(output.Position + profile.Length, limit);
            output.Write(profile);
            WriteText("\nendstream\nendobj\n");
            return;
        }
        if (index >= images.Count + masks.Count + shadows.Count)
        {
            WriteText(FormattableString.Invariant($"{id} 0 obj\n{gradients[index - images.Count - masks.Count - shadows.Count].Form()}\nendobj\n"));
            return;
        }
        if (index >= images.Count + masks.Count)
        {
            // One pixel of the shadow colour; its soft mask gives it the blurred shape.
            var (c, shape) = shadows[index - images.Count - masks.Count];
            WriteText(FormattableString.Invariant($"{id} 0 obj\n<< /Type /XObject /Subtype /Image /Width 1 /Height 1 /BitsPerComponent 8 /ColorSpace /DeviceRGB /SMask {id - (index - images.Count) + shape} 0 R /Length 3 >>\nstream\n"));
            Check(output.Position + 3, limit);
            output.Write([(byte)Math.Round(c.R * 255), (byte)Math.Round(c.G * 255), (byte)Math.Round(c.B * 255)]);
            WriteText("\nendstream\nendobj\n");
            return;
        }
        if (index >= images.Count)
        {
            var blur = masks[index - images.Count];
            WriteText(FormattableString.Invariant($"{id} 0 obj\n<< /Type /XObject /Subtype /Image /Width {blur.Columns} /Height {blur.Rows} /BitsPerComponent 8 /ColorSpace /DeviceGray /Interpolate true /Filter /FlateDecode /Length {blur.Mask.Length} >>\nstream\n"));
            Check(output.Position + blur.Mask.Length, limit);
            output.Write(blur.Mask);
            WriteText("\nendstream\nendobj\n");
            return;
        }
        var (image, mask) = images[index];
        var bytes = mask ? image.Alpha : image.Data;
        var space = mask || image.Components == 1 ? "/DeviceGray"
            : image.Profile is { } own ? FormattableString.Invariant($"[/ICCBased {id - index + firstProfile + ProfileIndex(own)} 0 R]") : "/DeviceRGB";
        if (!image.IsExpanded)
            WriteText(FormattableString.Invariant($"{id} 0 obj\n<< /Type /XObject /Subtype /Image /Width {image.PixelWidth} /Height {image.PixelHeight} /BitsPerComponent 8 /ColorSpace {space} /Filter /DCTDecode /DecodeParms << /ColorTransform {(image.Components == 1 ? 0 : 1)} >> /Length {image.ByteLength} >>\nstream\n"));
        else
        {
            var softMask = !mask && image.HasAlpha ? FormattableString.Invariant($" /SMask {id + 1} 0 R") : "";
            WriteText(FormattableString.Invariant($"{id} 0 obj\n<< /Type /XObject /Subtype /Image /Width {image.PixelWidth} /Height {image.PixelHeight} /BitsPerComponent 8 /ColorSpace {space} /Filter /FlateDecode{softMask} /Length {bytes.Length} >>\nstream\n"));
        }
        Check(output.Position + bytes.Length, limit);
        for (var offset = 0; offset < bytes.Length;)
        {
            cancellation.ThrowIfCancellationRequested();
            var count = Math.Min(16_384, bytes.Length - offset);
            output.Write(bytes.Slice(offset, count)); offset += count;
        }
        WriteText("\nendstream\nendobj\n");
    }

    private static void Check(long length, int limit)
    {
        if (length > limit) throw new FactsPdfException("FPDF1401", "PDF image content exceeds MaxOutputBytes.");
    }
}
