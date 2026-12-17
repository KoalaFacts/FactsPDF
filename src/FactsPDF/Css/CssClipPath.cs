using System.Globalization;
using FactsPDF.CssSyntax;

namespace FactsPDF;

internal enum ClipGeometryBox : byte { BorderBox, PaddingBox, ContentBox, MarginBox, FillBox, StrokeBox, ViewBox }
internal enum ClipShapeKind : byte { GeometryBox, Inset, Circle, Ellipse, Polygon, Path, Xywh }
internal enum ClipOutlineKind : byte { Rectangle, Ellipse, Polygon, Path }

internal readonly record struct ClipLength(double Value, bool IsPercent)
{
    internal double Resolve(double basis) => IsPercent ? Value / 100 * basis : Value;
}

internal readonly record struct ClipLengthSource(double Value, string Unit, bool Percent, int Offset);

// What a parsed clip-path declaration holds before layout knows the reference box.
internal sealed class ClipPathSource
{
    internal ClipShapeKind Kind { get; init; }
    internal ClipGeometryBox Geometry { get; init; } = ClipGeometryBox.BorderBox;
    internal ClipLengthSource[] Lengths { get; init; } = [];
    internal (ClipLengthSource X, ClipLengthSource Y)[] Points { get; init; } = [];
    // path()/shape(): absolute SVG segments already converted to points, relative to the reference box origin.
    internal SvgSegment[]? Path { get; init; }
    internal bool EvenOdd { get; init; }
}

internal sealed record ClipPathSpec(ClipShapeKind Kind, ClipGeometryBox Geometry, ClipLength[] Lengths,
    (ClipLength X, ClipLength Y)[] Points, SvgSegment[]? Path, bool EvenOdd);

// A resolved clip outline in top-origin points relative to the element's border-box origin.
internal sealed record ClipOutline(ClipOutlineKind Kind, double X, double Y, double Width = 0, double Height = 0,
    double RadiusX = 0, double RadiusY = 0, double[]? Points = null, SvgSegment[]? Path = null, bool EvenOdd = false);

/// <summary>Parses clip-path basic shapes and geometry boxes and resolves their geometry against a box.</summary>
internal static class CssClipPath
{
    internal static (string Value, ClipPathSource? Source) Compile(CssDeclarationNode node)
    {
        var components = new List<CssSyntaxComponent>();
        foreach (var component in node.Values)
            if (component is not CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) components.Add(component);
        if (components.Count == 0) throw Invalid(node.Span.Start);
        if (components.Count == 1 && components[0] is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } word })
        {
            var keyword = word.Value.ToLowerInvariant();
            if (keyword is "inherit" or "initial" or "unset" or "revert" or "revert-layer" or "none") return (keyword, null);
            if (TryBox(keyword, out var onlyBox))
                return (keyword, new ClipPathSource { Kind = ClipShapeKind.GeometryBox, Geometry = onlyBox });
            throw new FactsPdfException("FPDF1202",
                "clip-path supports none, a basic shape (inset, circle, ellipse, polygon, path, xywh, shape) and an optional geometry box.", word.Span.Start);
        }
        CssFunctionComponent? function = null;
        ClipGeometryBox? geometry = null;
        foreach (var component in components)
        {
            if (component is CssFunctionComponent fn && function is null)
            {
                if (fn.Name.ToLowerInvariant() is not ("inset" or "circle" or "ellipse" or "polygon" or "path" or "xywh" or "shape"))
                    throw new FactsPdfException("FPDF1202", $"clip-path function {fn.Name}() is not supported.", fn.Span.Start);
                function = fn;
                continue;
            }
            if (component is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } ident } && geometry is null
                && TryBox(ident.Value.ToLowerInvariant(), out var box))
            {
                geometry = box;
                continue;
            }
            throw new FactsPdfException("FPDF1202",
                "clip-path takes none, one basic shape and an optional geometry box.", component.Span.Start);
        }
        if (function is null) throw Invalid(node.Span.Start);
        var source = ParseFunction(function);
        if (geometry is { } chosen) source = new ClipPathSource
        {
            Kind = source.Kind, Geometry = chosen, Lengths = source.Lengths, Points = source.Points,
            Path = source.Path, EvenOdd = source.EvenOdd
        };
        return (function.Name.ToLowerInvariant(), source);
    }

    internal static ClipPathSpec Resolve(ClipPathSource source, int offset, double rootFontSize, double elementFontSize)
    {
        _ = offset;
        var lengths = new ClipLength[source.Lengths.Length];
        for (var i = 0; i < lengths.Length; i++) lengths[i] = ResolveLength(source.Lengths[i], rootFontSize, elementFontSize);
        var points = new (ClipLength X, ClipLength Y)[source.Points.Length];
        for (var i = 0; i < points.Length; i++)
            points[i] = (ResolveLength(source.Points[i].X, rootFontSize, elementFontSize),
                ResolveLength(source.Points[i].Y, rootFontSize, elementFontSize));
        return new ClipPathSpec(source.Kind, source.Geometry, lengths, points, source.Path, source.EvenOdd);
    }

    internal static ClipOutline? ResolveOutline(ClipPathSpec spec, BoxStyle style, double width, double height)
    {
        double Edge(CssLength length, double basis) => length.Resolve(basis);
        double bL = style.BorderLeft.EffectiveWidth, bR = style.BorderRight.EffectiveWidth;
        double bT = style.BorderTop.EffectiveWidth, bB = style.BorderBottom.EffectiveWidth;
        double pL = Math.Max(0, Edge(style.PaddingLeft, width)), pR = Math.Max(0, Edge(style.PaddingRight, width));
        double pT = Math.Max(0, Edge(style.PaddingTop, width)), pB = Math.Max(0, Edge(style.PaddingBottom, width));
        double mL = Math.Max(0, Edge(style.MarginLeft, width)), mR = Math.Max(0, Edge(style.MarginRight, width));
        double mT = Math.Max(0, Edge(style.MarginTop, width)), mB = Math.Max(0, Edge(style.MarginBottom, width));
        var (refX, refY, refW, refH) = spec.Geometry switch
        {
            ClipGeometryBox.PaddingBox => (bL, bT, Math.Max(0, width - bL - bR), Math.Max(0, height - bT - bB)),
            ClipGeometryBox.ContentBox or ClipGeometryBox.FillBox =>
                (bL + pL, bT + pT, Math.Max(0, width - bL - bR - pL - pR), Math.Max(0, height - bT - bB - pT - pB)),
            ClipGeometryBox.MarginBox => (-mL, -mT, width + mL + mR, height + mT + mB),
            _ => (0d, 0d, width, height)
        };
        double L(ClipLength l, double basis) => l.Resolve(basis);
        switch (spec.Kind)
        {
            case ClipShapeKind.GeometryBox:
                return new ClipOutline(ClipOutlineKind.Rectangle, refX, refY, refW, refH);
            case ClipShapeKind.Inset:
            {
                var top = L(spec.Lengths[0], refH); var right = L(spec.Lengths[1], refW);
                var bottom = L(spec.Lengths[2], refH); var left = L(spec.Lengths[3], refW);
                return new ClipOutline(ClipOutlineKind.Rectangle, refX + left, refY + top,
                    Math.Max(0, refW - left - right), Math.Max(0, refH - top - bottom));
            }
            case ClipShapeKind.Circle:
            {
                var radius = spec.Lengths[0].IsPercent
                    ? spec.Lengths[0].Value / 100 * Math.Sqrt(refW * refW + refH * refH) / Math.Sqrt(2)
                    : spec.Lengths[0].Value;
                var cx = refX + L(spec.Lengths[1], refW); var cy = refY + L(spec.Lengths[2], refH);
                return new ClipOutline(ClipOutlineKind.Ellipse, cx, cy, RadiusX: Math.Max(0, radius), RadiusY: Math.Max(0, radius));
            }
            case ClipShapeKind.Ellipse:
            {
                var rx = Math.Max(0, L(spec.Lengths[0], refW)); var ry = Math.Max(0, L(spec.Lengths[1], refH));
                var cx = refX + L(spec.Lengths[2], refW); var cy = refY + L(spec.Lengths[3], refH);
                return new ClipOutline(ClipOutlineKind.Ellipse, cx, cy, RadiusX: rx, RadiusY: ry);
            }
            case ClipShapeKind.Xywh:
            {
                var x = L(spec.Lengths[0], refW); var y = L(spec.Lengths[1], refH);
                var w = Math.Max(0, L(spec.Lengths[2], refW)); var h = Math.Max(0, L(spec.Lengths[3], refH));
                return new ClipOutline(ClipOutlineKind.Rectangle, refX + x, refY + y, w, h);
            }
            case ClipShapeKind.Polygon:
            {
                var points = new double[spec.Points.Length * 2];
                for (var i = 0; i < spec.Points.Length; i++)
                {
                    points[i * 2] = refX + L(spec.Points[i].X, refW);
                    points[i * 2 + 1] = refY + L(spec.Points[i].Y, refH);
                }
                return new ClipOutline(ClipOutlineKind.Polygon, 0, 0, Points: points, EvenOdd: spec.EvenOdd);
            }
            case ClipShapeKind.Path:
            {
                var segments = new SvgSegment[spec.Path!.Length];
                for (var i = 0; i < segments.Length; i++)
                {
                    var s = spec.Path[i];
                    segments[i] = s.Kind switch
                    {
                        SvgSegmentKind.Move => SvgSegment.Move(refX + s.X, refY + s.Y),
                        SvgSegmentKind.Line => SvgSegment.Line(refX + s.X, refY + s.Y),
                        SvgSegmentKind.Cubic => SvgSegment.Cubic(refX + s.X1, refY + s.Y1, refX + s.X2, refY + s.Y2, refX + s.X, refY + s.Y),
                        _ => SvgSegment.Close
                    };
                }
                return new ClipOutline(ClipOutlineKind.Path, 0, 0, Path: segments, EvenOdd: spec.EvenOdd);
            }
            default:
                return null;
        }
    }

    private static ClipPathSource ParseFunction(CssFunctionComponent function)
    {
        var name = function.Name.ToLowerInvariant();
        var parts = new List<CssSyntaxComponent>();
        foreach (var component in function.Values)
            if (component is not CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) parts.Add(component);
        switch (name)
        {
            case "inset":
            {
                var values = new List<ClipLengthSource>();
                for (var i = 0; i < parts.Count; i++)
                {
                    if (parts[i] is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } round }
                        && round.Value.Equals("round", StringComparison.OrdinalIgnoreCase))
                        throw new FactsPdfException("FPDF1201", "clip-path inset() rounded corners are not supported yet.", function.Span.Start);
                    values.Add(ParseLength(parts[i]));
                }
                if (values.Count is < 1 or > 4) throw new FactsPdfException("FPDF1202", "inset() takes one to four lengths.", function.Span.Start);
                var t = values[0];
                var r = values.Count >= 2 ? values[1] : t;
                var b = values.Count >= 3 ? values[2] : t;
                var l = values.Count == 4 ? values[3] : r;
                return new ClipPathSource { Kind = ClipShapeKind.Inset, Lengths = [t, r, b, l] };
            }
            case "circle":
            {
                var i = 0;
                ClipLengthSource radius;
                if (i < parts.Count && parts[i] is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } at0 }
                    && at0.Value.Equals("at", StringComparison.OrdinalIgnoreCase))
                    throw new FactsPdfException("FPDF1202", "circle() needs a radius before at.", function.Span.Start);
                if (i >= parts.Count) throw new FactsPdfException("FPDF1202", "circle() needs a radius.", function.Span.Start);
                if (parts[i] is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } keyword })
                    throw new FactsPdfException("FPDF1201", $"circle() radius keyword '{keyword.Value}' is not supported yet.", keyword.Span.Start);
                radius = ParseLength(parts[i++]);
                var centerX = new ClipLengthSource(50, "", true, function.Span.Start);
                var centerY = new ClipLengthSource(50, "", true, function.Span.Start);
                if (i < parts.Count)
                {
                    if (parts[i] is not CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } at }
                        || !at.Value.Equals("at", StringComparison.OrdinalIgnoreCase))
                        throw new FactsPdfException("FPDF1202", "circle() takes a radius and optional at position.", function.Span.Start);
                    i++;
                    (centerX, centerY) = ParsePosition(parts, ref i, function.Span.Start);
                }
                if (i != parts.Count) throw new FactsPdfException("FPDF1202", "circle() has extra arguments.", function.Span.Start);
                return new ClipPathSource { Kind = ClipShapeKind.Circle, Lengths = [radius, centerX, centerY] };
            }
            case "ellipse":
            {
                if (parts.Count < 2) throw new FactsPdfException("FPDF1202", "ellipse() takes two radii.", function.Span.Start);
                var rx = ParseLength(parts[0]); var ry = ParseLength(parts[1]);
                var i = 2;
                var centerX = new ClipLengthSource(50, "", true, function.Span.Start);
                var centerY = new ClipLengthSource(50, "", true, function.Span.Start);
                if (i < parts.Count)
                {
                    if (parts[i] is not CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } at }
                        || !at.Value.Equals("at", StringComparison.OrdinalIgnoreCase))
                        throw new FactsPdfException("FPDF1202", "ellipse() takes two radii and optional at position.", function.Span.Start);
                    i++;
                    (centerX, centerY) = ParsePosition(parts, ref i, function.Span.Start);
                }
                if (i != parts.Count) throw new FactsPdfException("FPDF1202", "ellipse() has extra arguments.", function.Span.Start);
                return new ClipPathSource { Kind = ClipShapeKind.Ellipse, Lengths = [rx, ry, centerX, centerY] };
            }
            case "xywh":
            {
                var values = new List<ClipLengthSource>();
                for (var i = 0; i < parts.Count; i++)
                {
                    if (parts[i] is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } round }
                        && round.Value.Equals("round", StringComparison.OrdinalIgnoreCase))
                        throw new FactsPdfException("FPDF1201", "clip-path xywh() rounded corners are not supported yet.", function.Span.Start);
                    values.Add(ParseLength(parts[i]));
                }
                if (values.Count != 4) throw new FactsPdfException("FPDF1202", "xywh() takes x, y, width and height.", function.Span.Start);
                return new ClipPathSource { Kind = ClipShapeKind.Xywh, Lengths = [.. values] };
            }
            case "polygon":
            {
                var i = 0; var evenOdd = false;
                if (i < parts.Count && parts[i] is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } rule }
                    && rule.Value.ToLowerInvariant() is "nonzero" or "evenodd")
                {
                    evenOdd = rule.Value.Equals("evenodd", StringComparison.OrdinalIgnoreCase);
                    i++;
                    if (i < parts.Count && parts[i] is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Comma }) i++;
                }
                var values = new List<ClipLengthSource>();
                for (; i < parts.Count; i++)
                {
                    if (parts[i] is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Comma }) continue;
                    values.Add(ParseLength(parts[i]));
                }
                if (values.Count < 6 || values.Count % 2 != 0)
                    throw new FactsPdfException("FPDF1202", "polygon() takes three or more x/y coordinate pairs.", function.Span.Start);
                var points = new (ClipLengthSource X, ClipLengthSource Y)[values.Count / 2];
                for (var p = 0; p < points.Length; p++) points[p] = (values[p * 2], values[p * 2 + 1]);
                return new ClipPathSource { Kind = ClipShapeKind.Polygon, Points = points, EvenOdd = evenOdd };
            }
            case "path":
            {
                string? data = null; var evenOdd = false;
                foreach (var part in parts)
                {
                    if (part is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.String } text } && data is null) { data = text.Value; continue; }
                    if (part is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } rule } && rule.Value.ToLowerInvariant() is "nonzero" or "evenodd")
                    { evenOdd = rule.Value.Equals("evenodd", StringComparison.OrdinalIgnoreCase); continue; }
                    if (part is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Comma }) continue;
                    throw new FactsPdfException("FPDF1202", "path() takes one SVG path string.", part.Span.Start);
                }
                if (data is null) throw new FactsPdfException("FPDF1202", "path() needs an SVG path string.", function.Span.Start);
                var parsed = new List<SvgSegment>();
                SvgPathData.Parse(data, function.Span.Start, new SvgLimits(100_000, CancellationToken.None), parsed);
                var segments = new SvgSegment[parsed.Count];
                for (var i = 0; i < segments.Length; i++)
                {
                    var s = parsed[i];
                    segments[i] = s.Kind switch
                    {
                        SvgSegmentKind.Move => SvgSegment.Move(s.X * 0.75, s.Y * 0.75),
                        SvgSegmentKind.Line => SvgSegment.Line(s.X * 0.75, s.Y * 0.75),
                        SvgSegmentKind.Cubic => SvgSegment.Cubic(s.X1 * 0.75, s.Y1 * 0.75, s.X2 * 0.75, s.Y2 * 0.75, s.X * 0.75, s.Y * 0.75),
                        _ => SvgSegment.Close
                    };
                }
                return new ClipPathSource { Kind = ClipShapeKind.Path, Path = segments, EvenOdd = evenOdd };
            }
            case "shape":
            {
                var i = 0;
                string ExpectOne(params string[] allowed)
                {
                    if (i < parts.Count && parts[i] is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } ident })
                    {
                        var lower = ident.Value.ToLowerInvariant();
                        foreach (var candidate in allowed)
                            if (lower == candidate) { i++; return lower; }
                    }
                    throw new FactsPdfException("FPDF1202", "shape() command is not supported.", i < parts.Count ? parts[i].Span.Start : function.Span.Start);
                }
                string ExpectIdent(string expected) => ExpectOne(expected);
                double ShapeNumber()
                {
                    if (i >= parts.Count) throw new FactsPdfException("FPDF1202", "shape() needs coordinates.", function.Span.Start);
                    var component = parts[i++];
                    if (component is CssTokenComponent { Token: var token })
                    {
                        if (token.Kind == CssSyntaxTokenKind.Dimension && token.Unit is not null
                            && token.Unit.ToLowerInvariant() is "px" or "pt" or "mm" or "cm" or "in" or "pc" or "q")
                        {
                            var text = token.Value + token.Unit.ToLowerInvariant();
                            if (CssBoxValues.TryLength(text, out var length, out _)) return length.Value;
                        }
                        if (token.Kind == CssSyntaxTokenKind.Number
                            && double.TryParse(token.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var zero) && zero == 0)
                            return 0;
                    }
                    throw new FactsPdfException("FPDF1202", "shape() coordinates need px, pt, mm, cm, in, pc, q or zero.", component.Span.Start);
                }
                void SkipCommas() { while (i < parts.Count && parts[i] is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Comma }) i++; }
                ExpectIdent("from");
                var startX = ShapeNumber(); var startY = ShapeNumber();
                var segments = new List<SvgSegment> { SvgSegment.Move(startX, startY) };
                SkipCommas();
                var closed = false;
                while (i < parts.Count)
                {
                    var command = ExpectOne("line", "move", "close");
                    if (command == "close") { segments.Add(SvgSegment.Close); closed = true; SkipCommas(); continue; }
                    ExpectIdent("to");
                    var x = ShapeNumber(); var y = ShapeNumber();
                    segments.Add(command == "line" ? SvgSegment.Line(x, y) : SvgSegment.Move(x, y));
                    SkipCommas();
                }
                if (segments.Count < 2 || closed && segments.Count < 3)
                    throw new FactsPdfException("FPDF1202", "shape() needs at least one line command.", function.Span.Start);
                return new ClipPathSource { Kind = ClipShapeKind.Path, Path = [.. segments] };
            }
            default:
                throw new FactsPdfException("FPDF1202", $"clip-path function {function.Name}() is not supported.", function.Span.Start);
        }
    }

    private static (ClipLengthSource X, ClipLengthSource Y) ParsePosition(
        List<CssSyntaxComponent> parts, ref int index, int offset)
    {
        var cursor = index;
        ClipLengthSource Axis(double percent)
        {
            if (cursor >= parts.Count) return new ClipLengthSource(percent, "", true, offset);
            var part = parts[cursor++];
            if (part is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } word })
            {
                var lower = word.Value.ToLowerInvariant();
                if (lower == "center") return new ClipLengthSource(50, "", true, part.Span.Start);
                if (lower is "left" or "top") return new ClipLengthSource(0, "", true, part.Span.Start);
                if (lower is "right" or "bottom") return new ClipLengthSource(100, "", true, part.Span.Start);
                throw new FactsPdfException("FPDF1202", "clip-path position keyword is not supported.", part.Span.Start);
            }
            return ParseLength(part);
        }
        var x = Axis(50);
        var y = Axis(50);
        index = cursor;
        return (x, y);
    }

    private static bool TryBox(string keyword, out ClipGeometryBox box)
    {
        switch (keyword)
        {
            case "border-box": box = ClipGeometryBox.BorderBox; return true;
            case "padding-box": box = ClipGeometryBox.PaddingBox; return true;
            case "content-box": box = ClipGeometryBox.ContentBox; return true;
            case "margin-box": box = ClipGeometryBox.MarginBox; return true;
            case "fill-box": box = ClipGeometryBox.FillBox; return true;
            case "stroke-box": box = ClipGeometryBox.StrokeBox; return true;
            case "view-box": box = ClipGeometryBox.ViewBox; return true;
            default: box = default; return false;
        }
    }

    private static ClipLengthSource ParseLength(CssSyntaxComponent component)
    {
        if (component is CssTokenComponent { Token: var token })
        {
            if (token.Kind == CssSyntaxTokenKind.Percentage
                && double.TryParse(token.Value.TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out var pct))
                return new ClipLengthSource(pct, "", true, token.Span.Start);
            if (token.Kind == CssSyntaxTokenKind.Dimension && token.Unit is not null
                && double.TryParse(token.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var dimension))
                return new ClipLengthSource(dimension, token.Unit.ToLowerInvariant(), false, token.Span.Start);
            if (token.Kind == CssSyntaxTokenKind.Number
                && double.TryParse(token.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && number == 0)
                return new ClipLengthSource(0, "", false, token.Span.Start);
        }
        throw new FactsPdfException("FPDF1202", "clip-path lengths need a length or percentage.", component.Span.Start);
    }

    private static ClipLength ResolveLength(ClipLengthSource source, double rootFontSize, double elementFontSize)
    {
        if (source.Percent) return new ClipLength(source.Value, true);
        if (source.Unit.Length == 0 && source.Value == 0) return new ClipLength(0, false);
        var text = source.Value.ToString("R", CultureInfo.InvariantCulture) + source.Unit;
        if (!CssBoxValues.TryLength(text, out var length, out _, rootFontSize, allowRem: true, elementFontSize, allowEm: true)
            || length.IsPercent || !double.IsFinite(length.Value) || length.Value < 0)
            throw new FactsPdfException("FPDF1202", "clip-path lengths need a nonnegative length or percentage.", source.Offset);
        return new ClipLength(length.Value, false);
    }

    private static FactsPdfException Invalid(int offset) => new("FPDF1202",
        "clip-path supports none, a basic shape (inset, circle, ellipse, polygon, path, xywh, shape) and an optional geometry box.", offset);
}