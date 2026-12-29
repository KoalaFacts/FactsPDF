using System.Globalization;
using FactsPDF.CssSyntax;

namespace FactsPDF;

/// <summary>What a math expression is resolved against: the font sizes em and rem stand for, the page
/// area the viewport units are percentages of, and the length 100% stands for when it is known when the
/// element is computed (font-size and line-height); with no base a percentage stays symbolic.</summary>
internal readonly record struct CssMathContext(double Em, double Rem, double ViewportWidth, double ViewportHeight, double? PercentBase);

/// <summary>
/// CSS Values 4 math functions (calc(), min(), max(), clamp(), round(), mod(), rem(), abs(), sign(),
/// sin(), cos(), tan(), asin(), acos(), atan(), atan2(), pow(), sqrt(), hypot(), log(), exp()) and
/// the viewport units (vw, vh, vmin, vmax and their small, large, dynamic, inline and block spellings)
/// for lengths, percentages, angles and numbers. An expression is folded to points (or degrees for an
/// angle) when it holds no percentage with an unknown base; a percentage plus a length stays one value
/// with both parts (resolved against the containing block at layout); min(), max() and clamp() that
/// compare a percentage with a length stay a value with a lower and an upper bound in width, min-width,
/// max-width and gaps, and fail explicitly elsewhere. Dividing by
/// zero, a number mixed into a length sum, a missing operator or a unit the renderer cannot compute
/// fail with FPDF1202.
/// </summary>
internal static class CssMath
{
    private const int MaxDepth = 32;

    /// <summary>Whether a component is a math function.</summary>
    internal static bool IsMathFunction(CssSyntaxComponent component)
        => component is CssFunctionComponent function && function.Name.ToLowerInvariant() is
            "calc" or "-webkit-calc" or "min" or "max" or "clamp" or "round" or "mod" or "rem"
            or "abs" or "sign" or "sin" or "cos" or "tan" or "asin" or "acos" or "atan" or "atan2"
            or "pow" or "sqrt" or "hypot" or "log" or "exp";

    /// <summary>Whether a token is a viewport-relative length.</summary>
    internal static bool IsViewportToken(CssSyntaxComponent component)
        => component is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Dimension, Unit: { } unit } } && ViewportUnit(unit) != 0;

    /// <summary>Whether any top-level component is a math function or a viewport length.</summary>
    internal static bool Contains(IReadOnlyList<CssSyntaxComponent> values)
        => Contains(values, null);

    /// <summary>Whether <paramref name="values"/> holds a math function or viewport length for
    /// <paramref name="property"/> (including directly inside a transform function).</summary>
    internal static bool Contains(IReadOnlyList<CssSyntaxComponent> values, string? property)
    {
        var checkNested = property?.ToLowerInvariant() is "transform" or "-webkit-transform";
        for (var i = 0; i < values.Count; i++)
        {
            if (IsMathFunction(values[i]) || IsViewportToken(values[i])) return true;
            if (checkNested && values[i] is CssFunctionComponent fn && Contains(fn.Values, property)) return true;
        }
        return false;
    }

    // 1 = width, 2 = height, 3 = min, 4 = max; 0 when the unit is not a viewport unit.
    private static int ViewportUnit(string unit) => unit.ToLowerInvariant() switch
    {
        "vw" or "svw" or "lvw" or "dvw" or "vi" or "svi" or "lvi" or "dvi" => 1,
        "vh" or "svh" or "lvh" or "dvh" or "vb" or "svb" or "lvb" or "dvb" => 2,
        "vmin" or "svmin" or "lvmin" or "dvmin" => 3,
        "vmax" or "svmax" or "lvmax" or "dvmax" => 4,
        _ => 0
    };

    private enum Kind { Number, Length, Percent, Mixed, Angle }

    // A value: a number, a length-percentage as points plus percent, or an angle in degrees.
    private readonly record struct Quantity(Kind Kind, double Number, double Points, double Percent, double Degrees = 0)
    {
        // Set by a comparison only layout can decide: the value is max(Low, min(this, High)).
        internal Bounds? Bounds { get; init; }
    }

    private sealed record Bounds(Quantity? Low, Quantity? High);

    private const string LayoutComparison =
        "min(), max() and clamp() that compare a percentage with a length depend on the containing block, which is known only at layout, and are supported only in width, min-width, max-width and gaps, on their own; use lengths or percentages alone.";

    /// <summary>The components with every math function and viewport length replaced by the one token it
    /// resolves to: a number, a length in pt, a percentage, or a length plus percentage written
    /// <c>P%+Npt</c> (see <see cref="CssBoxValues"/>). Throws FPDF1202 for an expression that is invalid
    /// or that cannot be resolved.</summary>
    /// <param name="values">The declaration's value components.</param>
    /// <param name="context">What em, rem, the viewport units and percentages stand for.</param>
    /// <param name="property">The longhand or shorthand the values belong to; it decides whether a bare
    /// number may stand where a length is expected, and clamps ranges as the property does.</param>
    internal static List<CssSyntaxComponent> Resolve(IReadOnlyList<CssSyntaxComponent> values, in CssMathContext context, string property)
    {
        var canonical = property.ToLowerInvariant();
        var resolved = new List<CssSyntaxComponent>(values.Count);
        foreach (var value in values) resolved.Add(ResolveComponent(value, context, canonical));
        return resolved;
    }

    private static CssSyntaxComponent ResolveComponent(CssSyntaxComponent component, in CssMathContext context, string property)
    {
        if (component is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Dimension, Unit: { } unit } token } && ViewportUnit(unit) != 0)
        {
            var quantity = Leaf(token, context, token.Span.Start);
            return Token(ClampRange(quantity, property), property, token.Span);
        }
        if (IsMathFunction(component))
        {
            var function = (CssFunctionComponent)component;
            var quantity = Function(function, context, 0);
            return Token(ClampRange(quantity, property), property, function.Span, function.Span.Start);
        }
        if (property is "transform" or "-webkit-transform" && component is CssFunctionComponent transformFn
            && Contains(transformFn.Values, property))
        {
            var resolvedArgs = new CssSyntaxComponent[transformFn.Values.Count];
            for (var i = 0; i < transformFn.Values.Count; i++)
                resolvedArgs[i] = ResolveComponent(transformFn.Values[i], context, property);
            return transformFn with { Values = resolvedArgs };
        }
        return component;
    }

    // Property ranges Chrome clamps a computed math result to, where the plain value would be invalid.
    private static Quantity ClampRange(Quantity quantity, string property)
        => !NonNegative(property) || quantity.Kind == Kind.Mixed
            ? quantity
            : quantity.Kind == Kind.Number
                ? new(quantity.Kind, Math.Max(0, quantity.Number), quantity.Points, quantity.Percent)
                : new(quantity.Kind, quantity.Number, Math.Max(0, quantity.Points), Math.Max(0, quantity.Percent));

    private static bool NonNegative(string property) => property is "width" or "min-width" or "max-width" or "height"
        or "min-height" or "max-height" or "font-size" or "flex-basis" or "column-gap" or "row-gap" or "gap"
        or "text-decoration-thickness" or "tab-size"
        || property.StartsWith("padding", StringComparison.Ordinal) || property.StartsWith("border", StringComparison.Ordinal)
        || property.StartsWith("outline", StringComparison.Ordinal) && property != "outline-offset";

    // Properties that take lengths and percentages but no bare number: a calc() number there is invalid CSS.
    private static bool LengthOnly(string property) => NonNegative(property) && property != "tab-size"
        || property.StartsWith("margin", StringComparison.Ordinal)
        || property is "text-indent" or "letter-spacing" or "word-spacing";

    // Properties whose value may be a bare number.
    private static bool AcceptsNumber(string property) => property is "line-height" or "flex-grow" or "flex-shrink" or "flex"
        or "orphans" or "widows" or "font-weight" or "order" or "opacity" or "z-index" or "flex-flow"
        or "counter-reset" or "counter-increment" or "counter-set"
        or "grid-column" or "grid-row" or "grid-column-start" or "grid-column-end" or "grid-row-start" or "grid-row-end" or "grid-area"
        or "tab-size" or "transform" or "-webkit-transform" or "scale" or "-color-channel";

    // Properties (and transform/color channel contexts) whose value may be an angle.
    private static bool AcceptsAngle(string property)
        => property is "font-style" or "transform" or "-webkit-transform" or "rotate" or "-color-channel";

    private static CssTokenComponent Token(Quantity quantity, string property, CssSourceSpan span, int offset = -1)
    {
        var at = offset >= 0 ? offset : span.Start;
        string raw;
        CssSyntaxToken token;
        switch (quantity.Kind)
        {
            case Kind.Number:
                if (!AcceptsNumber(property))
                    throw Invalid($"A number is not a valid value of {property}: the expression has no unit.", at, cssInvalid: LengthOnly(property));
                var num = Finite(quantity.Number, at);
                raw = Format(num);
                token = new(CssSyntaxTokenKind.Number, raw, raw, span, IsInteger: num == Math.Floor(num));
                break;
            case Kind.Length:
                var pts = Finite(quantity.Points, at);
                raw = Format(pts) + "pt";
                token = new(CssSyntaxTokenKind.Dimension, Format(pts), raw, span, Unit: "pt");
                break;
            case Kind.Percent:
                var pct = Finite(quantity.Percent, at);
                raw = Format(pct) + "%";
                token = new(CssSyntaxTokenKind.Percentage, Format(pct), raw, span);
                break;
            case Kind.Angle:
                if (!AcceptsAngle(property))
                    throw Invalid($"An angle is not a valid value of {property}.", at, cssInvalid: LengthOnly(property) || AcceptsNumber(property));
                var deg = Finite(quantity.Degrees, at);
                raw = Format(deg) + "deg";
                token = new(CssSyntaxTokenKind.Dimension, Format(deg), raw, span, Unit: "deg");
                break;
            default:
                raw = Linear(quantity);
                if (quantity.Bounds is { } bounds)
                {
                    if (property is not ("width" or "min-width" or "max-width" or "column-gap" or "row-gap" or "gap" or "grid-gap")) throw Invalid(LayoutComparison, at, cssInvalid: false);
                    if (bounds.Low is { } low) raw += ">" + Linear(low);
                    if (bounds.High is { } high) raw += "<" + Linear(high);
                }
                token = new(CssSyntaxTokenKind.Dimension, raw, raw, span, Unit: "pt");
                break;
        }
        return new CssTokenComponent(token);
    }

    private static string Linear(Quantity quantity) =>
        Format(quantity.Percent) + "%" + (quantity.Points < 0 ? "-" : "+") + Format(Math.Abs(quantity.Points)) + "pt";

    private static string Format(double value) => (value == 0 ? 0 : value).ToString("0.########", CultureInfo.InvariantCulture);

    // cssInvalid marks an expression the CSS grammar or type rules reject, which a browser drops; the
    // others (division by zero, units and comparisons that depend on layout) are valid CSS this renderer
    // cannot compute, so non-strict mode keeps failing for them.
    private static FactsPdfException Invalid(string message, int offset, bool cssInvalid = true, bool contextDependent = false)
    {
        var error = new FactsPdfException("FPDF1202", message, offset);
        if (cssInvalid) error.Data[InvalidCssKey] = true;
        if (contextDependent) error.Data[ContextDependentKey] = true;
        return error;
    }

    private const string InvalidCssKey = "css-invalid";
    internal static bool IsInvalidCss(FactsPdfException error) => error.Data.Contains(InvalidCssKey);
    private const string ContextDependentKey = "css-context-dependent";

    /// <summary>Checks parse-time validity of a math-containing declaration while deferring runtime
    /// arithmetic/domain failures when the expression depends on element font size or viewport.</summary>
    internal static void ValidatePreview(IReadOnlyList<CssSyntaxComponent> values, string property)
    {
        var canonical = property.ToLowerInvariant();
        var percentIsContext = canonical is "font-size" or "line-height";
        try
        {
            _ = Resolve(values, new(12, 12, 600, 800, percentIsContext ? 12 : null), canonical);
        }
        catch (FactsPdfException error) when (!error.Data.Contains(InvalidCssKey)
            && error.Data.Contains(ContextDependentKey)
            && ContainsContextUnit(values, percentIsContext))
        {
            // Defer runtime arithmetic/domain checks until real element font size and @page viewport are known.
        }
    }

    private static bool ContainsContextUnit(IReadOnlyList<CssSyntaxComponent> values, bool percentIsContext)
    {
        for (var i = 0; i < values.Count; i++)
        {
            switch (values[i])
            {
                case CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Percentage } when percentIsContext:
                    return true;
                case CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Dimension, Unit: { } unit } }
                    when unit.ToLowerInvariant() is "em" or "rem" || ViewportUnit(unit) != 0:
                    return true;
                case CssFunctionComponent fn when ContainsContextUnit(fn.Values, percentIsContext):
                    return true;
                case CssBlockComponent block when ContainsContextUnit(block.Values, percentIsContext):
                    return true;
            }
        }
        return false;
    }

    /// <summary>Whether the values hold a math expression that is invalid CSS (so a browser drops the
    /// declaration), as opposed to a valid one this renderer cannot compute.</summary>
    internal static bool ProvenInvalid(IReadOnlyList<CssSyntaxComponent> values, string property = "width")
    {
        var canonical = property.ToLowerInvariant();
        var checkProperty = AcceptsAngle(canonical)
            ? canonical
            : AcceptsNumber(canonical) || canonical is "font-size-adjust" or "scale" or "zoom"
                ? "line-height"
                : "width";
        try { Resolve(values, new(12, 12, 600, 800, 12), checkProperty); return false; }
        catch (FactsPdfException error) { return error.Data.Contains(InvalidCssKey); }
    }

    private static Quantity Function(CssFunctionComponent function, in CssMathContext context, int depth)
    {
        if (depth > MaxDepth) throw Invalid("Math functions nest at most 32 levels.", function.Span.Start);
        var name = function.Name.ToLowerInvariant();
        var arguments = Split(function);
        var offset = function.Span.Start;
        switch (name)
        {
            case "calc" or "-webkit-calc":
                if (arguments.Count != 1) throw Invalid("calc() takes one expression.", offset);
                return Sum(arguments[0], context, depth + 1);
            case "min" or "max":
            {
                var result = Sum(arguments[0], context, depth + 1);
                for (var i = 1; i < arguments.Count; i++)
                    result = Compare(result, Sum(arguments[i], context, depth + 1), name == "max", offset);
                return result;
            }
            case "clamp":
            {
                if (arguments.Count != 3) throw Invalid("clamp() takes a minimum, a preferred value and a maximum.", offset);
                var low = IsNone(arguments[0]) ? (Quantity?)null : Sum(arguments[0], context, depth + 1);
                var middle = Sum(arguments[1], context, depth + 1);
                var high = IsNone(arguments[2]) ? (Quantity?)null : Sum(arguments[2], context, depth + 1);
                // clamp(MIN, VAL, MAX) is max(MIN, min(VAL, MAX)).
                if (high is { } upper) middle = Compare(middle, upper, false, offset);
                if (low is { } lower) middle = Compare(middle, lower, true, offset);
                return middle;
            }
            case "abs":
            {
                if (arguments.Count != 1) throw Invalid("abs() takes one expression.", offset);
                var a = RequireScalar(Sum(arguments[0], context, depth + 1), offset, "abs");
                return WithScalar(a.Kind, Finite(Math.Abs(ScalarOf(a)), offset));
            }
            case "sign":
            {
                if (arguments.Count != 1) throw Invalid("sign() takes one expression.", offset);
                var a = RequireScalar(Sum(arguments[0], context, depth + 1), offset, "sign");
                var v = Finite(ScalarOf(a), offset);
                return new(Kind.Number, v == 0 ? v : v > 0 ? 1 : -1, 0, 0);
            }
            case "round":
                return EvaluateRound(arguments, context, depth, offset);
            case "mod" or "rem":
            {
                if (arguments.Count != 2) throw Invalid($"{name}() takes two expressions.", offset);
                var first = Sum(arguments[0], context, depth + 1);
                var second = Sum(arguments[1], context, depth + 1);
                SameScalarKind(first, second, offset, name);
                var a = ScalarOf(first);
                var b = ScalarOf(second);
                if (b == 0) throw Invalid($"Division by zero in {name}().", offset, cssInvalid: false, contextDependent: true);
                var rem = a % b;
                double res;
                if (name == "mod")
                {
                    res = rem != 0 && ((rem < 0) != (b < 0)) ? rem + b : rem;
                    if (res == 0 || Math.Abs(res) == Math.Abs(b)) res = Math.CopySign(0d, b);
                }
                else
                {
                    res = rem;
                }
                return WithScalar(first.Kind, Finite(res, offset));
            }
            case "sin" or "cos" or "tan":
            {
                if (arguments.Count != 1) throw Invalid($"{name}() takes one expression.", offset);
                var a = Sum(arguments[0], context, depth + 1);
                if (a.Kind is not (Kind.Number or Kind.Angle))
                    throw Invalid($"{name}() requires a number or an angle.", offset);
                if (name == "tan" && a.Kind == Kind.Angle)
                {
                    var norm = ((a.Degrees % 180) + 180) % 180;
                    if (Math.Abs(norm - 90) < 1e-12)
                        throw Invalid("tan() at an odd multiple of 90deg is infinite.", offset, cssInvalid: false, contextDependent: true);
                }
                var rad = a.Kind == Kind.Angle ? a.Degrees * Math.PI / 180d : a.Number;
                var val = name switch { "sin" => Math.Sin(rad), "cos" => Math.Cos(rad), _ => Math.Tan(rad) };
                return new(Kind.Number, Finite(val, offset), 0, 0);
            }
            case "asin" or "acos" or "atan":
            {
                if (arguments.Count != 1) throw Invalid($"{name}() takes one number.", offset);
                var a = Sum(arguments[0], context, depth + 1);
                if (a.Kind != Kind.Number) throw Invalid($"{name}() requires a number.", offset);
                var rad = name switch { "asin" => Math.Asin(a.Number), "acos" => Math.Acos(a.Number), _ => Math.Atan(a.Number) };
                return new(Kind.Angle, 0, 0, 0, Finite(rad * 180d / Math.PI, offset));
            }
            case "atan2":
            {
                if (arguments.Count != 2) throw Invalid("atan2() takes two expressions.", offset);
                var y = Sum(arguments[0], context, depth + 1);
                var x = Sum(arguments[1], context, depth + 1);
                SameScalarKind(y, x, offset, "atan2");
                return new(Kind.Angle, 0, 0, 0, Finite(Math.Atan2(ScalarOf(y), ScalarOf(x)) * 180d / Math.PI, offset));
            }
            case "pow":
            {
                if (arguments.Count != 2) throw Invalid("pow() takes two numbers.", offset);
                var a = Sum(arguments[0], context, depth + 1);
                var b = Sum(arguments[1], context, depth + 1);
                if (a.Kind != Kind.Number || b.Kind != Kind.Number) throw Invalid("pow() requires two numbers.", offset);
                return new(Kind.Number, Finite(Math.Pow(a.Number, b.Number), offset), 0, 0);
            }
            case "sqrt":
            {
                if (arguments.Count != 1) throw Invalid("sqrt() takes one number.", offset);
                var a = Sum(arguments[0], context, depth + 1);
                if (a.Kind != Kind.Number) throw Invalid("sqrt() requires a number.", offset);
                return new(Kind.Number, Finite(Math.Sqrt(a.Number), offset), 0, 0);
            }
            case "exp":
            {
                if (arguments.Count != 1) throw Invalid("exp() takes one number.", offset);
                var a = Sum(arguments[0], context, depth + 1);
                if (a.Kind != Kind.Number) throw Invalid("exp() requires a number.", offset);
                return new(Kind.Number, Finite(Math.Exp(a.Number), offset), 0, 0);
            }
            case "log":
            {
                if (arguments.Count is not (1 or 2)) throw Invalid("log() takes one or two numbers.", offset);
                var a = Sum(arguments[0], context, depth + 1);
                if (a.Kind != Kind.Number) throw Invalid("log() requires numbers.", offset);
                double val;
                if (arguments.Count == 1) val = Math.Log(a.Number);
                else
                {
                    var b = Sum(arguments[1], context, depth + 1);
                    if (b.Kind != Kind.Number) throw Invalid("log() requires numbers.", offset);
                    val = Math.Log(a.Number, b.Number);
                }
                return new(Kind.Number, Finite(val, offset), 0, 0);
            }
            case "hypot":
            {
                var first = RequireScalar(Sum(arguments[0], context, depth + 1), offset, "hypot");
                var values = new double[arguments.Count];
                values[0] = Finite(ScalarOf(first), offset);
                var max = Math.Abs(values[0]);
                for (var i = 1; i < arguments.Count; i++)
                {
                    var next = Sum(arguments[i], context, depth + 1);
                    SameScalarKind(first, next, offset, "hypot");
                    values[i] = Finite(ScalarOf(next), offset);
                    var abs = Math.Abs(values[i]);
                    if (abs > max) max = abs;
                }
                var sum = 0d;
                if (max > 0)
                {
                    foreach (var v in values)
                    {
                        var scaled = v / max;
                        sum += scaled * scaled;
                    }
                }
                return WithScalar(first.Kind, Finite(max == 0 ? 0 : max * Math.Sqrt(sum), offset));
            }
            default:
                throw Invalid($"'{function.Name}()' is not a supported math function.", offset);
        }
    }

    private static Quantity EvaluateRound(List<List<CssSyntaxComponent>> arguments, in CssMathContext context, int depth, int offset)
    {
        if (arguments.Count is < 1 or > 3) throw Invalid("round() takes one to three arguments.", offset);
        var strategy = "nearest";
        var start = 0;
        if (arguments[0].Count == 1 && arguments[0][0] is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } word }
            && word.Value.ToLowerInvariant() is "nearest" or "up" or "down" or "to-zero")
        {
            strategy = word.Value.ToLowerInvariant();
            start = 1;
        }
        var remaining = arguments.Count - start;
        if (remaining is not (1 or 2)) throw Invalid("round() requires a value and an optional step.", offset);
        var first = Sum(arguments[start], context, depth + 1);
        Quantity second;
        if (remaining == 1)
        {
            if (first.Kind != Kind.Number)
                throw Invalid("round() with a single argument requires a number (or supply a step of the same type).", offset);
            second = new(Kind.Number, 1, 0, 0);
        }
        else
        {
            second = Sum(arguments[start + 1], context, depth + 1);
            SameScalarKind(first, second, offset, "round");
        }
        var a = ScalarOf(first);
        var b = Math.Abs(ScalarOf(second));
        if (b == 0) throw Invalid("round() step cannot be zero.", offset, cssInvalid: false, contextDependent: true);
        var rem = a % b;
        double res;
        if (rem == 0)
        {
            res = a;
        }
        else
        {
            var truncated = a - rem;
            res = strategy switch
            {
                "up" => rem > 0 ? truncated + b : truncated,
                "down" => rem < 0 ? truncated - b : truncated,
                "to-zero" => truncated,
                _ => rem > 0
                    ? (b - rem <= rem ? truncated + b : truncated)
                    : (b + rem >= -rem ? truncated : truncated - b)
            };
        }
        return WithScalar(first.Kind, Finite(res == 0 ? Math.CopySign(0d, a) : res, offset));
    }

    private static double Finite(double value, int offset)
    {
        if (!double.IsFinite(value)) throw Invalid("Math expression result is not finite (NaN or infinity).", offset, cssInvalid: false, contextDependent: true);
        return value;
    }

    private static Quantity RequireScalar(Quantity q, int offset, string fnName)
    {
        if (q.Kind == Kind.Mixed)
            throw Invalid($"{fnName}() on a percentage plus a length depends on the containing block, which is known only at layout.", offset, cssInvalid: false);
        return q;
    }

    private static void SameScalarKind(Quantity a, Quantity b, int offset, string fnName)
    {
        if (a.Kind == Kind.Mixed || b.Kind == Kind.Mixed)
            throw Invalid($"{fnName}() cannot combine a percentage plus a length before layout.", offset, cssInvalid: false);
        if (a.Kind != b.Kind)
            throw Invalid($"{fnName}() requires arguments of the same unit type.", offset);
    }

    private static double ScalarOf(Quantity q) => q.Kind switch
    {
        Kind.Number => q.Number,
        Kind.Length => q.Points,
        Kind.Percent => q.Percent,
        Kind.Angle => q.Degrees,
        _ => 0
    };

    private static Quantity WithScalar(Kind kind, double value) => kind switch
    {
        Kind.Number => new(Kind.Number, value, 0, 0),
        Kind.Length => new(Kind.Length, 0, value, 0),
        Kind.Percent => new(Kind.Percent, 0, 0, value),
        Kind.Angle => new(Kind.Angle, 0, 0, 0, value),
        _ => default
    };

    private static bool IsNone(List<CssSyntaxComponent> argument)
        => argument.Count == 1 && argument[0] is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident, Value: var v } }
            && v.Equals("none", StringComparison.OrdinalIgnoreCase);

    // The comma-separated arguments of a function with the whitespace trimmed away at both ends.
    private static List<List<CssSyntaxComponent>> Split(CssFunctionComponent function)
        => Split(function.Values, function.Span.Start);

    private static List<List<CssSyntaxComponent>> Split(IReadOnlyList<CssSyntaxComponent> values, int offset)
    {
        var arguments = new List<List<CssSyntaxComponent>> { new() };
        foreach (var value in values)
        {
            if (value is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Comma }) { arguments.Add([]); continue; }
            arguments[^1].Add(value);
        }
        foreach (var argument in arguments)
        {
            while (argument.Count > 0 && argument[0] is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) argument.RemoveAt(0);
            while (argument.Count > 0 && argument[^1] is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) argument.RemoveAt(argument.Count - 1);
            if (argument.Count == 0) throw Invalid("A math function argument is empty.", offset);
        }
        return arguments;
    }

    private static Quantity Compare(Quantity a, Quantity b, bool larger, int offset)
    {
        if (a.Kind == Kind.Angle || b.Kind == Kind.Angle)
        {
            if (a.Kind != b.Kind) throw Invalid("An angle can only be compared with another angle.", offset);
            var degA = Finite(a.Degrees, offset);
            var degB = Finite(b.Degrees, offset);
            return larger ? (degA >= degB ? a : b) : (degA <= degB ? a : b);
        }
        if (a.Kind == Kind.Number != (b.Kind == Kind.Number))
            throw Invalid("min(), max() and clamp() compare values of one type: a number and a length cannot be compared.", offset);
        if (a.Kind == Kind.Number)
        {
            var numA = Finite(a.Number, offset);
            var numB = Finite(b.Number, offset);
            return larger ? (numA >= numB ? a : b) : (numA <= numB ? a : b);
        }
        // A value with a bound takes the other bound, or a stricter one of the same kind.
        if (b.Bounds is not null) (a, b) = (b, a);
        if (a.Bounds is { } bounds)
        {
            var bound = larger ? bounds.Low : bounds.High;
            if (b.Bounds is not null) throw Invalid(LayoutComparison, offset, cssInvalid: false);
            // min(max(value, low), high) is max(low, min(value, high)) while low is the smaller bound, and high otherwise.
            if (!larger && bounds.Low is { } low)
            {
                if (low.Percent != b.Percent) throw Invalid(LayoutComparison, offset, cssInvalid: false);
                if (low.Points > b.Points) return b;
            }
            if (bound is { } old)
            {
                if (old.Percent != b.Percent) throw Invalid(LayoutComparison, offset, cssInvalid: false);
                b = old.Points > b.Points == larger ? old : b;
            }
            return a with { Bounds = larger ? bounds with { Low = b } : bounds with { High = b } };
        }
        if (a.Kind == Kind.Mixed || b.Kind == Kind.Mixed || a.Kind != b.Kind)
        {
            _ = Finite(a.Percent + a.Points + b.Percent + b.Points, offset);
            if (a.Percent == b.Percent) return a.Points > b.Points == larger ? a : b;
            if (a.Kind == Kind.Length) (a, b) = (b, a);
            return new(Kind.Mixed, 0, a.Points, a.Percent) { Bounds = larger ? new(b, null) : new(null, b) };
        }
        var first = Finite(a.Kind == Kind.Percent ? a.Percent : a.Points, offset);
        var second = Finite(b.Kind == Kind.Percent ? b.Percent : b.Points, offset);
        return larger ? (first >= second ? a : b) : (first <= second ? a : b);
    }

    private static Quantity FiniteQuantity(Kind kind, double number, double points, double percent, double degrees, int offset) => kind switch
    {
        Kind.Number => new(Kind.Number, Finite(number, offset), 0, 0),
        Kind.Length => new(Kind.Length, 0, Finite(points, offset), 0),
        Kind.Percent => new(Kind.Percent, 0, 0, Finite(percent, offset)),
        Kind.Angle => new(Kind.Angle, 0, 0, 0, Finite(degrees, offset)),
        _ => new(Kind.Mixed, 0, Finite(points, offset), Finite(percent, offset))
    };

    private static Quantity Add(Quantity a, Quantity b, bool subtract, int offset)
    {
        var sign = subtract ? -1 : 1;
        if (a.Kind == Kind.Angle || b.Kind == Kind.Angle)
        {
            if (a.Kind != b.Kind) throw Invalid("An angle can only be added to or subtracted from another angle.", offset);
            return new(Kind.Angle, 0, 0, 0, Finite(a.Degrees + sign * b.Degrees, offset));
        }
        if (a.Kind == Kind.Number || b.Kind == Kind.Number)
        {
            if (a.Kind != b.Kind) throw Invalid("A sum or difference needs both sides of one type: a number cannot be added to a length or percentage.", offset);
            return new(Kind.Number, Finite(a.Number + sign * b.Number, offset), 0, 0);
        }
        if (a.Bounds is not null || b.Bounds is not null) throw Invalid(LayoutComparison, offset, cssInvalid: false);
        var points = a.Points + sign * b.Points;
        var percent = a.Percent + sign * b.Percent;
        var kind = a.Kind == Kind.Percent && b.Kind == Kind.Percent ? Kind.Percent
            : a.Kind == Kind.Length && b.Kind == Kind.Length ? Kind.Length : Kind.Mixed;
        return FiniteQuantity(kind, 0, points, percent, 0, offset);
    }

    // sum := product ( S+ ( "+" | "-" ) S+ product )*
    private static Quantity Sum(List<CssSyntaxComponent> items, in CssMathContext context, int depth)
    {
        var at = 0;
        var result = Product(items, ref at, context, depth);
        while (at < items.Count)
        {
            var offset = items[at].Span.Start;
            var sawSpace = false;
            while (at < items.Count && items[at] is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) { at++; sawSpace = true; }
            if (at >= items.Count) break;
            if (items[at] is not CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Delim, Value: "+" or "-" } op })
                throw Invalid("A math expression needs an operator between its values (and white space around + and -).", items[at].Span.Start);
            var spaceAfter = at + 1 < items.Count && items[at + 1] is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace };
            if (!sawSpace || !spaceAfter) throw Invalid("In a math expression + and - need white space on both sides.", op.Span.Start);
            at++;
            while (at < items.Count && items[at] is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) at++;
            var right = Product(items, ref at, context, depth);
            result = Add(result, right, op.Value == "-", offset);
        }
        return result;
    }

    // product := value ( S* ( "*" | "/" ) S* value )*
    private static Quantity Product(List<CssSyntaxComponent> items, ref int at, in CssMathContext context, int depth)
    {
        var result = Value(items, ref at, context, depth);
        while (true)
        {
            var save = at;
            while (at < items.Count && items[at] is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) at++;
            if (at >= items.Count || items[at] is not CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Delim, Value: "*" or "/" } op })
            { at = save; return result; }
            at++;
            while (at < items.Count && items[at] is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) at++;
            var right = Value(items, ref at, context, depth);
            if (op.Value == "*")
            {
                if (result.Kind != Kind.Number && right.Kind != Kind.Number)
                    throw Invalid("A product needs a number on at least one side.", op.Span.Start);
                result = result.Kind == Kind.Number
                    ? FiniteQuantity(right.Kind, result.Number * right.Number, result.Number * right.Points, result.Number * right.Percent, result.Number * right.Degrees, op.Span.Start)
                    : FiniteQuantity(result.Kind, result.Number * right.Number, result.Points * right.Number, result.Percent * right.Number, result.Degrees * right.Number, op.Span.Start);
            }
            else
            {
                if (right.Kind != Kind.Number)
                    throw Invalid("A quotient needs a number on the right.", op.Span.Start);
                // Chrome computes a division by zero as infinity, which no page can lay out.
                if (right.Number == 0)
                    throw Invalid("Division by zero in a math expression: Chrome computes infinity, which cannot be laid out.", op.Span.Start, cssInvalid: false, contextDependent: true);
                result = FiniteQuantity(result.Kind, result.Number / right.Number, result.Points / right.Number, result.Percent / right.Number, result.Degrees / right.Number, op.Span.Start);
            }
        }
    }

    private static Quantity Value(List<CssSyntaxComponent> items, ref int at, in CssMathContext context, int depth)
    {
        if (at >= items.Count) throw Invalid("A math expression is missing a value.", items.Count > 0 ? items[^1].Span.Start : 0);
        var item = items[at++];
        switch (item)
        {
            case CssTokenComponent { Token: var token }:
                return Leaf(token, context, token.Span.Start);
            case CssFunctionComponent function when IsMathFunction(function):
                return Function(function, context, depth);
            case CssBlockComponent { Opening: CssSyntaxTokenKind.OpenParen } block:
                if (depth > MaxDepth) throw Invalid("Math expressions nest at most 32 levels.", block.Span.Start);
                return Sum(Trim(block.Values), context, depth + 1);
            default:
                throw Invalid("This value cannot appear in a math expression.", item.Span.Start);
        }
    }

    private static List<CssSyntaxComponent> Trim(IReadOnlyList<CssSyntaxComponent> values)
    {
        var list = new List<CssSyntaxComponent>(values);
        while (list.Count > 0 && list[0] is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) list.RemoveAt(0);
        while (list.Count > 0 && list[^1] is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) list.RemoveAt(list.Count - 1);
        if (list.Count == 0) throw Invalid("Parentheses in a math expression are empty.", values.Count > 0 ? values[0].Span.Start : 0);
        return list;
    }

    private static Quantity Leaf(CssSyntaxToken token, in CssMathContext context, int offset)
    {
        switch (token.Kind)
        {
            case CssSyntaxTokenKind.Number:
                return new(Kind.Number, ParseNumber(token.Value, offset), 0, 0);
            case CssSyntaxTokenKind.Percentage:
            {
                var percent = ParseNumber(token.Value, offset);
                return context.PercentBase is { } basis ? new(Kind.Length, 0, basis * percent / 100, 0) : new(Kind.Percent, 0, 0, percent);
            }
            case CssSyntaxTokenKind.Dimension:
            {
                var value = ParseNumber(token.Value, offset);
                var unit = token.Unit!.ToLowerInvariant();
                var angle = unit switch
                {
                    "deg" => value,
                    "grad" => value * 0.9,
                    "rad" => value * 180d / Math.PI,
                    "turn" => value * 360d,
                    _ => double.NaN
                };
                if (!double.IsNaN(angle)) return new(Kind.Angle, 0, 0, 0, angle);
                if (ViewportUnit(unit) is var viewport and not 0)
                {
                    var (w, h) = (context.ViewportWidth, context.ViewportHeight);
                    var basis = viewport switch { 1 => w, 2 => h, 3 => Math.Min(w, h), _ => Math.Max(w, h) };
                    return new(Kind.Length, 0, value * basis / 100, 0);
                }
                var scale = unit switch
                {
                    "pt" => 1d,
                    "px" => 0.75,
                    "pc" => 12d,
                    "in" => 72d,
                    "cm" => 72d / 2.54,
                    "mm" => 72d / 25.4,
                    "q" => 72d / 25.4 / 4,
                    "em" => context.Em,
                    "rem" => context.Rem,
                    _ => 0d
                };
                if (scale == 0)
                    throw Invalid($"The unit '{token.Unit}' cannot be computed in a math expression (supported: pt, px, pc, in, cm, mm, q, em, rem, vw, vh, vmin, vmax and their small/large/dynamic variants).", offset, cssInvalid: false);
                return new(Kind.Length, 0, value * scale, 0);
            }
            case CssSyntaxTokenKind.Ident:
                return token.Value.ToLowerInvariant() switch
                {
                    "pi" => new(Kind.Number, Math.PI, 0, 0),
                    "e" => new(Kind.Number, Math.E, 0, 0),
                    "infinity" or "-infinity" or "nan" => throw Invalid($"'{token.Value}' is not supported in a math expression (pi and e are).", offset, cssInvalid: false),
                    _ => throw Invalid($"'{token.Value}' is not a math expression value.", offset)
                };
            default:
                throw Invalid("This value cannot appear in a math expression.", offset);
        }
    }

    private static double ParseNumber(string text, int offset)
    {
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value))
            throw Invalid("A math expression number is not finite.", offset);
        return value;
    }
}
