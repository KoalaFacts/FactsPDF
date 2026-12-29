using System.Buffers;
using System.Globalization;
using System.Text;
using static FactsPDF.TextLines;

namespace FactsPDF;

// Appended only after body pagination and display accounting. No body reflow,
// implicit resources, extra pages or changes to the legacy margin-text path.
internal static class PageFurnitureLayout
{
    private const double Clearance = 2;
    private const double Epsilon = 0.000001;
    private sealed record PlacedRegion(string Name, Line Line, double X,
        double Left, double Right, double Ascent, double Descent);

    private static IEnumerable<(string Name, PdfPageText? Text)> Fields(PdfPageFurnitureRegions regions)
    {
        yield return ("HeaderLeft", regions.HeaderLeft);
        yield return ("HeaderCenter", regions.HeaderCenter);
        yield return ("HeaderRight", regions.HeaderRight);
        yield return ("FooterLeft", regions.FooterLeft);
        yield return ("FooterCenter", regions.FooterCenter);
        yield return ("FooterRight", regions.FooterRight);
        yield return ("TopLeftCorner", regions.TopLeftCorner);
        yield return ("TopRightCorner", regions.TopRightCorner);
        yield return ("BottomLeftCorner", regions.BottomLeftCorner);
        yield return ("BottomRightCorner", regions.BottomRightCorner);
        yield return ("LeftTop", regions.LeftTop);
        yield return ("LeftMiddle", regions.LeftMiddle);
        yield return ("LeftBottom", regions.LeftBottom);
        yield return ("RightTop", regions.RightTop);
        yield return ("RightMiddle", regions.RightMiddle);
        yield return ("RightBottom", regions.RightBottom);
    }

    // Complete shape/numeric validation before resource snapshots and raw limits.
    internal static void Validate(PdfOptions options)
    {
        var furniture = options.PageFurniture;
        if (furniture is null) return;
        if (options.PageNumbers || options.HeaderText is not null || options.FooterText is not null)
            throw new ArgumentException("PageFurniture cannot be combined with legacy page numbers, HeaderText or FooterText.");
        if (furniture.Default is null) throw new ArgumentException("PageFurniture.Default must not be null.");

        foreach (var (group, regions) in new[] {
            ("Default", furniture.Default), ("FirstPage", furniture.FirstPage) })
        {
            if (regions is null) continue;
            foreach (var (name, field) in Fields(regions))
            {
                if (field is null) continue;
                if (field.Template is null)
                    throw new ArgumentException($"PageFurniture.{group}.{name}.Template must not be null.");
                if (!double.IsFinite(field.FontSize) || field.FontSize is < 1 or > 144)
                    throw new ArgumentOutOfRangeException(nameof(options), $"PageFurniture.{group}.{name}.FontSize must be 1–144.");
            }
        }
    }

    // Called after both explicit-resource snapshots, including unused definitions.
    internal static long ValidateInput(PdfOptions options)
    {
        var furniture = options.PageFurniture;
        if (furniture is null) return 0;
        long length = 0;
        foreach (var (group, regions) in new[] {
            ("Default", furniture.Default), ("FirstPage", furniture.FirstPage) })
        {
            if (regions is null) continue;
            foreach (var (name, field) in Fields(regions))
            {
                if (field is null) continue;
                if (field.Template.Length > 1024)
                    throw new FactsPdfException("FPDF1001", $"PageFurniture.{group}.{name} exceeds 1024 UTF-16 units.");
                length += field.Template.Length;
            }
        }
        return length;
    }

    internal static void Append(List<LayoutPage> pages, PdfOptions options,
        long displayCommands, CancellationToken cancellation)
    {
        var furniture = options.PageFurniture;
        if (furniture is null) return;
        // Compile every supplied definition, even a suppressed/unused first page.
        // Only rendered nonempty lines resolve glyphs and font roles.
        foreach (var (group, regions) in new[] {
            ("Default", furniture.Default), ("FirstPage", furniture.FirstPage), ("LeftPages", furniture.LeftPages) })
        {
            if (regions is null) continue;
            foreach (var (name, field) in Fields(regions))
                if (field is not null) _ = Expand(field.Template, 1, pages.Count, group + "." + name, cancellation);
        }

        // Chrome cuts the margin boxes along the authored left and top margins and the snapped right and bottom ones.
        var (areaLeft, areaTop) = (options.MarginLeft - options.AreaShift.Left, options.MarginTop - options.AreaShift.Top);
        var resolved = new Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)>();
        for (var index = 0; index < pages.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var page = pages[index];
            var bodyRuns = page.Runs.Count;
            // Page 1 is a right page; even-numbered pages are left pages.
            var (regions, group) = index == 0 && furniture.FirstPage is not null ? (furniture.FirstPage, "FirstPage.")
                : index % 2 == 1 && furniture.LeftPages is not null ? (furniture.LeftPages, "LeftPages.")
                : (furniture.Default, "Default.");
            var selected = Fields(regions).ToArray();
            AppendBand(selected[..3], true);
            AppendBand(selected[3..6], false);
            AppendCorner(selected[6], topMargin: true, leftEdge: true);
            AppendCorner(selected[7], topMargin: true, leftEdge: false);
            AppendCorner(selected[8], topMargin: false, leftEdge: true);
            AppendCorner(selected[9], topMargin: false, leftEdge: false);
            AppendSideBand(selected[10..13], leftEdge: true);
            AppendSideBand(selected[13..16], leftEdge: false);

            Line? WrapMarginBox(string name, PdfPageText? field, double wrapWidth)
            {
                if (field is null) return null;
                var text = Expand(field.Template, index + 1, pages.Count, group + name, cancellation);
                if (text.Length == 0) return null;
                if (wrapWidth <= 0) throw Geometry(index, name, "margin is too shallow");
                if (displayCommands + 1 > options.MaxDisplayCommands)
                    throw new FactsPdfException("FPDF1401", "PDF display command limit exceeded.");
                var style = field.Style ?? new TextStyle(field.FontSize, TextStyle.NormalLineHeight,
                    new Rgb(field.Color.R / 255d, field.Color.G / 255d, field.Color.B / 255d),
                    TextAlignment.Left) { Bold = field.Bold, Italic = field.Italic };
                var paragraph = new Paragraph(style);
                paragraph.Runs.Add(new TextRun(text, style));
                try
                {
                    using var lines = Wrap(paragraph, wrapWidth, options, resolved, cancellation).GetEnumerator();
                    if (!lines.MoveNext()) return null;
                    var line = lines.Current with { Glyphs = [.. lines.Current.Glyphs] };
                    if (lines.MoveNext()) throw Geometry(index, name, "cannot wrap to another line");
                    return line;
                }
                catch (FactsPdfException error)
                {
                    throw new FactsPdfException(error.Code, $"Page {index + 1}, {name}: {error.Message}");
                }
            }

            // Chrome centres each margin box in its margin by itself and puts the baseline on a whole CSS pixel.
            double Centred(Line line, double top, double height)
            {
                const double pointsPerPixel = 0.75;
                var baseline = top + (height - line.Ascent - line.Descent) / 2 + line.Ascent;
                return options.PageHeight - Math.Floor(baseline / pointsPerPixel + 0.5) * pointsPerPixel;
            }

            void Charge(int count, int sourceOffset)
            {
                if (count > options.MaxDisplayCommands - displayCommands)
                    throw new FactsPdfException("FPDF1401", "PDF display command limit exceeded.");
                displayCommands += count;
            }

            void AppendCorner((string Name, PdfPageText? Text) entry, bool topMargin, bool leftEdge)
            {
                cancellation.ThrowIfCancellationRequested();
                var boxWidth = leftEdge ? options.MarginLeft : options.MarginRight;
                if (WrapMarginBox(entry.Name, entry.Text, boxWidth) is not { } line) return;
                if (displayCommands + CountCommands(line, cancellation) > options.MaxDisplayCommands)
                    throw new FactsPdfException("FPDF1401", "PDF display command limit exceeded.");
                var css = entry.Text!.Style is not null;
                var x = leftEdge ? (css ? areaLeft : options.MarginLeft) - line.Width : options.PageWidth - options.MarginRight;
                if (x < -Epsilon || x + line.Width > options.PageWidth + Epsilon)
                    throw Geometry(index, entry.Name, "extends beyond the page-edge clearance");
                double ascent = line.Ascent, descent = line.Descent;
                var band = topMargin ? options.MarginTop : options.MarginBottom;
                if (ascent + descent > band + Epsilon)
                    throw Geometry(index, entry.Name, "margin is too shallow");
                var baseline = css ? topMargin ? Centred(line, 0, areaTop) : Centred(line, options.PageHeight - band, band)
                    : topMargin
                    ? options.PageHeight - (band - ascent - descent) / 2 - ascent
                    : (band - ascent - descent) / 2 + descent;
                AppendLine(line, x, baseline, page.Runs, Charge, cancellation, kind: RunKind.Artifact);
            }

            void AppendSideBand((string Name, PdfPageText? Text)[] fields, bool leftEdge)
            {
                var boxWidth = leftEdge ? options.MarginLeft : options.MarginRight;
                var areaStart = leftEdge ? 0 : options.PageWidth - options.MarginRight;
                var staged = new List<(string Name, Line Line, double X, double Baseline, double Top, double Bottom)>(3);
                long stagedCommands = 0;
                for (var slot = 0; slot < fields.Length; slot++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    var (name, field) = fields[slot];
                    if (WrapMarginBox(name, field, boxWidth) is not { } line) continue;
                    var commands = CountCommands(line, cancellation);
                    if (displayCommands + stagedCommands + commands > options.MaxDisplayCommands)
                        throw new FactsPdfException("FPDF1401", "PDF display command limit exceeded.");
                    var css = field!.Style is not null;
                    var x = areaStart + ((css && leftEdge ? areaLeft : boxWidth) - line.Width) / 2;
                    if (x < -Epsilon || x + line.Width > options.PageWidth + Epsilon)
                        throw Geometry(index, name, "extends beyond the page-edge clearance");
                    double ascent = line.Ascent, descent = line.Descent;
                    var baseline = slot switch
                    {
                        0 when css => Centred(line, areaTop, ascent + descent),
                        1 when css => Centred(line, areaTop, options.PageHeight - options.MarginBottom - areaTop),
                        2 when css => Centred(line, options.PageHeight - options.MarginBottom - ascent - descent, ascent + descent),
                        0 => options.PageHeight - options.MarginTop - ascent,
                        1 => options.MarginBottom + (options.ContentHeight - ascent - descent) / 2 + descent,
                        _ => options.MarginBottom + descent,
                    };
                    var top = baseline + ascent;
                    var bottom = baseline - descent;
                    if (!css && (top > options.PageHeight - options.MarginTop + Epsilon || bottom < options.MarginBottom - Epsilon)
                        || css && ascent + descent > options.PageHeight - options.MarginBottom - areaTop + Epsilon)
                        throw Geometry(index, name, "margin is too shallow");
                    staged.Add((name, line, x, baseline, top, bottom));
                    stagedCommands += commands;
                }
                for (var i = 1; i < staged.Count; i++)
                    if (staged[i].Top + Clearance > staged[i - 1].Bottom + Epsilon)
                        throw Geometry(index, staged[i - 1].Name + "/" + staged[i].Name, "overlapping regions");
                foreach (var entry in staged)
                {
                    cancellation.ThrowIfCancellationRequested();
                    AppendLine(entry.Line, entry.X, entry.Baseline, page.Runs, Charge, cancellation, kind: RunKind.Artifact);
                }
            }

            void AppendBand((string Name, PdfPageText? Text)[] fields, bool topMargin)
            {
                var staged = new List<PlacedRegion>(3);
                long stagedCommands = 0;
                foreach (var (name, field) in fields)
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (field is null) continue;
                    var text = Expand(field.Template, index + 1, pages.Count, group + name, cancellation);
                    if (text.Length == 0) continue;
                    // A staged region may contain several font-fallback runs.
                    // Reserve their actual count before resolving the next region,
                    // without charging or appending before full band geometry.
                    if (displayCommands + stagedCommands + 1 > options.MaxDisplayCommands)
                        throw new FactsPdfException("FPDF1401", "PDF display command limit exceeded.");
                    var alignment = name.EndsWith("Left", StringComparison.Ordinal) ? TextAlignment.Left
                        : name.EndsWith("Right", StringComparison.Ordinal) ? TextAlignment.Right : TextAlignment.Center;
                    var style = field.Style ?? new TextStyle(field.FontSize, 1.2,
                        new Rgb(field.Color.R / 255d, field.Color.G / 255d, field.Color.B / 255d),
                        alignment) { Bold = field.Bold, Italic = field.Italic };
                    var paragraph = new Paragraph(style);
                    paragraph.Runs.Add(new TextRun(text, style));
                    Line line;
                    try
                    {
                        using var lines = Wrap(paragraph, options.ContentWidth,
                            options, resolved, cancellation).GetEnumerator();
                        if (!lines.MoveNext()) continue;
                        line = lines.Current with { Glyphs = [.. lines.Current.Glyphs] };
                        if (lines.MoveNext()) throw Geometry(index, name, "cannot wrap to another line");
                    }
                    catch (FactsPdfException error)
                    {
                        throw new FactsPdfException(error.Code,
                            $"Page {index + 1}, {name}: {error.Message}");
                    }

                    var x = alignment switch
                    {
                        TextAlignment.Left when field.Style is not null => areaLeft,
                        TextAlignment.Left => options.MarginLeft,
                        TextAlignment.Right => options.PageWidth - options.MarginRight - line.Width,
                        _ when field.Style is not null => (areaLeft + options.PageWidth - options.MarginRight - line.Width) / 2,
                        _ => options.CenterX(line.Width)
                    };
                    var left = x;
                    var right = x + line.Width;
                    var ascent = line.Ascent;
                    var descent = line.Descent;
                    var offset = 0d;
                    foreach (var glyph in line.Glyphs)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        var size = glyph.Style.FontSize;
                        var glyphLeft = x + offset + (glyph.Font?.XMin1000 ?? -23) * size / 1000;
                        var glyphRight = x + offset + (glyph.Font?.XMax1000 ?? 715) * size / 1000;
                        left = Math.Min(left, glyphLeft);
                        right = Math.Max(right, glyphRight);
                        if (field.Style is null)
                        {
                            ascent = Math.Max(ascent, (glyph.Font?.YMax1000 ?? 805) * size / 1000);
                            descent = Math.Max(descent, -(glyph.Font?.YMin1000 ?? -250) * size / 1000);
                        }
                        offset += glyph.Width;
                    }
                    if (left < Clearance - Epsilon || right > options.PageWidth - Clearance + Epsilon)
                        throw Geometry(index, name, "extends beyond the page-edge clearance");
                    staged.Add(new(name, line, x, left, right, ascent, descent));
                    stagedCommands += CountCommands(line, cancellation);
                }
                if (staged.Count == 0) return;
                // A band holds either CSS margin boxes or writer text, never both.
                var css = Array.Exists(fields, field => field.Text?.Style is not null);
                // Fields are ordered left/centre/right; allow width to use all
                // available space, but forbid ink intervals from colliding.
                for (var i = 1; i < staged.Count; i++)
                    if (staged[i - 1].Right + Clearance > staged[i].Left + Epsilon)
                        throw Geometry(index, staged[i - 1].Name + "/" + staged[i].Name, "overlapping regions");
                var ascentMax = staged.Max(item => item.Ascent);
                var descentMax = staged.Max(item => item.Descent);
                var band = topMargin ? options.MarginTop : options.MarginBottom;
                if (ascentMax + descentMax + (css ? 0 : 2 * Clearance) > band + Epsilon)
                    throw Geometry(index, topMargin ? "Header" : "Footer", "margin is too shallow");
                var baseline = topMargin
                    ? options.PageHeight - (band - ascentMax - descentMax) / 2 - ascentMax
                    : (band - ascentMax - descentMax) / 2 + descentMax;
                var bodyEdge = topMargin ? baseline - descentMax : baseline + ascentMax;

                void CheckBody(double top, double bottom)
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (topMargin ? top + Clearance > bodyEdge + Epsilon
                        : bottom < bodyEdge + Clearance - Epsilon)
                        throw Geometry(index, topMargin ? "Header" : "Footer", "collides with body ink");
                }
                for (var i = 0; i < bodyRuns; i++)
                {
                    var run = page.Runs[i];
                    CheckBody(run.Baseline + (run.Font?.YMax1000 ?? 805) * run.Style.FontSize / 1000,
                        run.Baseline + (run.Font?.YMin1000 ?? -250) * run.Style.FontSize / 1000);
                }
                foreach (var disc in page.Discs) CheckBody(disc.Y + disc.Radius, disc.Y - disc.Radius);
                foreach (var image in page.Images)
                    CheckBody(options.PageHeight - image.Top, options.PageHeight - image.Top - image.Height);
                foreach (var box in page.PaintBoxes)
                    if (box.CommandCount > 0)
                        CheckBody(options.PageHeight - box.Top, options.PageHeight - box.Top - box.Height);
                foreach (var entry in staged)
                {
                    cancellation.ThrowIfCancellationRequested();
                    var own = !css ? baseline : topMargin ? Centred(entry.Line, 0, areaTop) : Centred(entry.Line, options.PageHeight - band, band);
                    AppendLine(entry.Line, entry.X, own, page.Runs, Charge, cancellation, kind: RunKind.Artifact);
                }
            }
        }
    }

    private static int CountCommands(Line line, CancellationToken cancellation)
    {
        var count = 0;
        for (var index = 0; index < line.Glyphs.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            // Match AppendLine: style value equality and font object identity.
            if (index == 0 || line.Glyphs[index].Style != line.Glyphs[index - 1].Style
                || !ReferenceEquals(line.Glyphs[index].Font, line.Glyphs[index - 1].Font))
                count++;
        }
        return count;
    }

    private static string Expand(string template, int page, int total, string field, CancellationToken cancellation)
    {
        // Input lexical defects win over brace grammar/glyph diagnostics.
        for (var i = 0; i < template.Length;)
        {
            cancellation.ThrowIfCancellationRequested();
            if (Rune.DecodeFromUtf16(template.AsSpan(i), out var rune, out var consumed) != OperationStatus.Done)
                throw new FactsPdfException("FPDF1304", $"{field} at character {i}: invalid UTF-16.");
            if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
                throw new FactsPdfException("FPDF1305", $"{field} at character {i}: expected single-line text.");
            i += consumed;
        }
        var result = new StringBuilder(template.Length);
        for (var i = 0; i < template.Length;)
        {
            cancellation.ThrowIfCancellationRequested();
            var c = template[i];
            if (c == '{')
            {
                if (i + 1 < template.Length && template[i + 1] == '{')
                { result.Append('{'); i += 2; continue; }
                if (template.AsSpan(i).StartsWith("{pages}".AsSpan(), StringComparison.Ordinal))
                { result.Append(total.ToString(CultureInfo.InvariantCulture)); i += 7; continue; }
                if (template.AsSpan(i).StartsWith("{page}".AsSpan(), StringComparison.Ordinal))
                { result.Append(page.ToString(CultureInfo.InvariantCulture)); i += 6; continue; }
                throw TemplateError(field, i);
            }
            if (c == '}')
            {
                if (i + 1 < template.Length && template[i + 1] == '}')
                { result.Append('}'); i += 2; continue; }
                throw TemplateError(field, i);
            }
            result.Append(c); i++;
        }
        return string.Join(' ', result.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    private static FactsPdfException TemplateError(string field, int position)
        => new("FPDF1306", $"{field} at character {position}: invalid page text template.");
    private static FactsPdfException Geometry(int index, string region, string detail)
        => new("FPDF1302", $"Page {index + 1}, {region}: {detail}.");
}
