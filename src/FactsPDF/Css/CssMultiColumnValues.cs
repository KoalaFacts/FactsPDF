using System.Globalization;

namespace FactsPDF;

/// <summary>
/// The CSS Multi-column Layout 1 values the report renderer lays out: column-count,
/// column-width and the columns shorthand; column-rule and its width, style and colour longhands
/// (the line styles none, hidden, solid, dashed, dotted and double); column-span none or all; and
/// column-fill auto or balance. column-gap is the flex and grid gap property (normal is 1em on a
/// multi-column container). Level 2 values (column-span with a number, column-fill balance-all,
/// columns with a row gap) and the other rule styles fail with FPDF1202.
/// </summary>
internal static class CssMultiColumnValues
{
    internal const int MaxColumns = 1000;

    internal static bool IsColumnName(string name) => name is "columns" or "column-count" or "column-width" or "column-rule"
        or "column-rule-width" or "column-rule-style" or "column-rule-color" or "column-span" or "column-fill";

    private static bool IsWide(string value) => value is "inherit" or "initial" or "unset" or "revert" or "revert-layer";

    internal static int? Count(string value, int offset)
    {
        if (value == "auto") return null;
        if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var count) && count is >= 1 and <= MaxColumns)
            return count;
        throw new FactsPdfException("FPDF1202", $"column-count supports auto or an integer from 1 to {MaxColumns}.", offset);
    }

    internal static CssLength? Width(string value, int offset, double? root = null, double? element = null)
    {
        if (value == "auto") return null;
        if (!value.EndsWith('%') && CssBoxValues.TryLength(value, out var length, out _, root, allowRem: true,
                elementFontSize: element, allowEm: true) && !length.IsPercent && length.Value > 0)
            return length;
        throw new FactsPdfException("FPDF1202", "column-width supports auto or a positive length.", offset);
    }

    internal static bool IsRuleStyle(string value) => value is "none" or "hidden" or "solid" or "dashed" or "dotted" or "double";

    internal static void RuleStyle(string value, int offset)
    {
        if (!IsRuleStyle(value))
            throw new FactsPdfException("FPDF1202", "column-rule-style supports none, hidden, solid, dashed, dotted and double.", offset);
    }

    /// <summary>Validates a multi-column declaration and lowers a shorthand into (property, name, value) longhands.</summary>
    internal static List<(CssProperty Property, string Name, string Value)> Compile(string name, List<string> terms, int offset)
    {
        var result = new List<(CssProperty, string, string)>();
        if (terms.Count == 1 && IsWide(terms[0]))
        {
            switch (name)
            {
                case "columns":
                    result.Add((CssProperty.ColumnCount, "column-count", terms[0]));
                    result.Add((CssProperty.ColumnWidth, "column-width", terms[0]));
                    break;
                case "column-rule":
                    result.Add((CssProperty.ColumnRuleWidth, "column-rule-width", terms[0]));
                    result.Add((CssProperty.ColumnRuleStyle, "column-rule-style", terms[0]));
                    result.Add((CssProperty.ColumnRuleColor, "column-rule-color", terms[0]));
                    break;
                default:
                    result.Add((Property(name), name, terms[0]));
                    break;
            }
            return result;
        }
        foreach (var term in terms)
            if (IsWide(term)) throw new FactsPdfException("FPDF1202", "A CSS-wide keyword must be the only value.", offset);
        switch (name)
        {
            case "column-count":
                One(terms, name, offset);
                _ = Count(terms[0], offset);
                result.Add((CssProperty.ColumnCount, name, terms[0]));
                break;
            case "column-width":
                One(terms, name, offset);
                _ = Width(terms[0], offset);
                result.Add((CssProperty.ColumnWidth, name, terms[0]));
                break;
            case "columns":
            {
                if (terms.Count > 2 || terms.Contains("/"))
                    throw new FactsPdfException("FPDF1202", "columns supports a column count and a column width (each auto or omitted).", offset);
                string count = "auto", width = "auto";
                bool sawCount = false, sawWidth = false;
                foreach (var term in terms)
                {
                    if (term == "auto") continue;
                    if (!sawCount && int.TryParse(term, NumberStyles.None, CultureInfo.InvariantCulture, out _))
                    {
                        _ = Count(term, offset);
                        count = term; sawCount = true;
                    }
                    else if (!sawWidth)
                    {
                        _ = Width(term, offset);
                        width = term; sawWidth = true;
                    }
                    else throw new FactsPdfException("FPDF1202", "columns supports one column count and one column width.", offset);
                }
                result.Add((CssProperty.ColumnCount, "column-count", count));
                result.Add((CssProperty.ColumnWidth, "column-width", width));
                break;
            }
            case "column-rule":
            {
                if (terms.Count > 3) throw new FactsPdfException("FPDF1202", "column-rule takes a width, a style and a colour.", offset);
                string width = "medium", style = "none", color = "currentcolor";
                bool sawWidth = false, sawStyle = false, sawColor = false;
                foreach (var term in terms)
                {
                    if (!sawStyle && CssPaintValues.IsEdgeStyle(term))
                    {
                        RuleStyle(term, offset);
                        style = term; sawStyle = true;
                    }
                    else if (!sawWidth && CssPaintValues.TryBorderWidth(term, out _, allowRelative: true))
                    {
                        width = term; sawWidth = true;
                    }
                    else if (!sawColor)
                    {
                        _ = CssPaintValues.EdgeColor(term, offset);
                        color = term; sawColor = true;
                    }
                    else throw new FactsPdfException("FPDF1202", "column-rule takes one width, one style and one colour.", offset);
                }
                result.Add((CssProperty.ColumnRuleWidth, "column-rule-width", width));
                result.Add((CssProperty.ColumnRuleStyle, "column-rule-style", style));
                result.Add((CssProperty.ColumnRuleColor, "column-rule-color", color));
                break;
            }
            case "column-rule-width":
                One(terms, name, offset);
                _ = CssPaintValues.BorderWidth(terms[0], offset, allowRelative: true);
                result.Add((CssProperty.ColumnRuleWidth, name, terms[0]));
                break;
            case "column-rule-style":
                One(terms, name, offset);
                RuleStyle(terms[0], offset);
                result.Add((CssProperty.ColumnRuleStyle, name, terms[0]));
                break;
            case "column-rule-color":
                One(terms, name, offset);
                _ = CssPaintValues.EdgeColor(terms[0], offset);
                result.Add((CssProperty.ColumnRuleColor, name, terms[0]));
                break;
            case "column-span":
                One(terms, name, offset);
                if (terms[0] is not ("none" or "all"))
                    throw new FactsPdfException("FPDF1202", "column-span supports none and all.", offset);
                result.Add((CssProperty.ColumnSpan, name, terms[0]));
                break;
            case "column-fill":
                One(terms, name, offset);
                if (terms[0] is not ("auto" or "balance"))
                    throw new FactsPdfException("FPDF1202", "column-fill supports auto and balance.", offset);
                result.Add((CssProperty.ColumnFill, name, terms[0]));
                break;
            default:
                throw new InvalidOperationException("Not a multi-column property.");
        }
        return result;
    }

    private static void One(List<string> terms, string name, int offset)
    {
        if (terms.Count != 1) throw new FactsPdfException("FPDF1202", $"{name} takes one value.", offset);
    }

    private static CssProperty Property(string name) => name switch
    {
        "column-count" => CssProperty.ColumnCount,
        "column-width" => CssProperty.ColumnWidth,
        "column-rule-width" => CssProperty.ColumnRuleWidth,
        "column-rule-style" => CssProperty.ColumnRuleStyle,
        "column-rule-color" => CssProperty.ColumnRuleColor,
        "column-span" => CssProperty.ColumnSpan,
        _ => CssProperty.ColumnFill
    };

    // Chrome draws a column rule a whole number of CSS pixels wide (at least one): 2pt is 1.5pt.
    internal static double SnappedRuleWidth(double width)
        => width <= 0 ? 0 : width < 0.75 ? 0.75 : Math.Floor(width / 0.75 + 1e-9) * 0.75;

    /// <summary>Assigns one computed multi-column declaration into flex (the caller's private copy).</summary>
    internal static void Apply(FlexStyle flex, FlexStyle from, CssDeclaration declaration, bool wide,
        double rootFontSize, double elementFontSize)
    {
        var value = declaration.Value;
        var offset = declaration.Offset;
        switch (declaration.Property)
        {
            case CssProperty.ColumnCount: flex.ColumnCount = wide ? from.ColumnCount : Count(value, offset); break;
            case CssProperty.ColumnWidth:
                flex.ColumnWidth = wide ? from.ColumnWidth : Width(value, offset, rootFontSize, elementFontSize); break;
            case CssProperty.ColumnRuleWidth:
                flex.ColumnRule = flex.ColumnRule with
                {
                    Width = wide ? from.ColumnRule.Width
                        : CssPaintValues.BorderWidth(value, offset, allowRelative: true, rootFontSize: rootFontSize, elementFontSize: elementFontSize)
                };
                break;
            case CssProperty.ColumnRuleStyle:
                if (!wide) RuleStyle(value, offset);
                flex.ColumnRule = flex.ColumnRule with
                {
                    Solid = wide ? from.ColumnRule.Solid : value is not ("none" or "hidden"),
                    Hidden = wide ? from.ColumnRule.Hidden : value == "hidden",
                    Pattern = wide ? from.ColumnRule.Pattern : CssPaintValues.EdgeStyle(value, offset)
                };
                break;
            case CssProperty.ColumnRuleColor:
                flex.ColumnRule = flex.ColumnRule with
                {
                    Color = wide ? from.ColumnRule.Color : CssPaintValues.EdgeColor(value, offset),
                    Transparent = wide ? from.ColumnRule.Transparent : value == "transparent"
                };
                break;
            case CssProperty.ColumnSpan: flex.ColumnSpanAll = wide ? from.ColumnSpanAll : value == "all"; break;
            case CssProperty.ColumnFill: flex.ColumnFillAuto = wide ? from.ColumnFillAuto : value == "auto"; break;
            default: throw new InvalidOperationException("Expected a multi-column property.");
        }
    }
}
