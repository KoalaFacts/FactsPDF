using System.Globalization;
using System.Text;

namespace FactsPDF;

/// <summary>One name and integer of a counter-reset, counter-increment or counter-set list.</summary>
internal readonly record struct CounterOp(string Name, int Value);

/// <summary>The computed counter-reset, counter-increment and counter-set of a box (never inherited).</summary>
internal sealed record CounterOps(CounterOp[]? Reset, CounterOp[]? Increment, CounterOp[]? Set)
{
    internal static readonly CounterOps None = new(null, null, null);

    /// <summary>Parses the normalised "name value name value" text of a compiled counter declaration.</summary>
    internal static CounterOp[]? Parse(string value)
    {
        if (value == "none") return null;
        var terms = value.Split(' ');
        var result = new CounterOp[terms.Length / 2];
        for (var i = 0; i < result.Length; i++)
            result[i] = new(terms[2 * i], int.Parse(terms[2 * i + 1], CultureInfo.InvariantCulture));
        return result;
    }
}

/// <summary>counter(), counters(), attr() and quote items of a content value, kept with the strings around them.</summary>
/// <remarks>
/// A content value of strings only is <c>"</c> followed by its text. One with any other item is
/// <c>U+0001</c> followed by length-prefixed items, <c>T&lt;length&gt;:text</c>, <c>C&lt;length&gt;:name NUL style</c>,
/// <c>S&lt;length&gt;:name NUL separator NUL style</c>, <c>A&lt;length&gt;:attribute</c> and <c>Q&lt;length&gt;:kind</c>
/// (<c>o</c>, <c>c</c>, <c>no</c> or <c>nc</c> for open-quote, close-quote, no-open-quote and no-close-quote),
/// so no authored text can be mistaken for an item.
/// </remarks>
internal static class CounterContent
{
    internal const char Marker = '\u0001';

    internal static void AppendText(StringBuilder builder, string text) => Append(builder, 'T', text);
    internal static void AppendCounter(StringBuilder builder, string name, string style) =>
        Append(builder, 'C', name + "\0" + style);
    internal static void AppendCounters(StringBuilder builder, string name, string separator, string style) =>
        Append(builder, 'S', name + "\0" + separator + "\0" + style);
    internal static void AppendAttribute(StringBuilder builder, string name) => Append(builder, 'A', name);
    internal static void AppendQuote(StringBuilder builder, string kind) => Append(builder, 'Q', kind);

    private static void Append(StringBuilder builder, char kind, string payload) =>
        builder.Append(kind).Append(payload.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(payload);

    internal static bool IsEncoded(string value) => value.Length > 0 && value[0] == Marker;

    /// <summary>Whether an encoded content value holds a quote item (open-quote and the like).</summary>
    internal static bool HasQuotes(string value)
    {
        var at = 1;
        while (at < value.Length)
        {
            var kind = value[at++];
            var colon = value.IndexOf(':', at);
            var length = int.Parse(value.AsSpan(at, colon - at), CultureInfo.InvariantCulture);
            if (kind == 'Q') return true;
            at = colon + 1 + length;
        }
        return false;
    }

    /// <summary>Whether an encoded content value holds a counter() or counters() item.</summary>
    internal static bool HasCounters(string value)
    {
        var at = 1;
        while (at < value.Length)
        {
            var kind = value[at++];
            var colon = value.IndexOf(':', at);
            var length = int.Parse(value.AsSpan(at, colon - at), CultureInfo.InvariantCulture);
            if (kind is 'C' or 'S') return true;
            at = colon + 1 + length;
        }
        return false;
    }

    /// <summary>
    /// Evaluates an encoded content value against the counters in scope, the originating element's
    /// attributes (attr() of a missing attribute is the empty string, names match ASCII case-insensitively
    /// as for HTML elements) and the document's quote depth.
    /// </summary>
    internal static string Evaluate(string value, CounterScopes scopes, int offset, HtmlAttributes? attributes = null,
        QuoteMarks? quotes = null)
    {
        var result = new StringBuilder();
        var at = 1;
        while (at < value.Length)
        {
            var kind = value[at++];
            var colon = value.IndexOf(':', at);
            var length = int.Parse(value.AsSpan(at, colon - at), CultureInfo.InvariantCulture);
            var payload = value.Substring(colon + 1, length);
            at = colon + 1 + length;
            switch (kind)
            {
                case 'T': result.Append(payload); continue;
                case 'A':
                    if (attributes is not null && attributes.TryGetValue(payload, out var attribute)) result.Append(attribute);
                    continue;
                case 'Q':
                    if (quotes is null) throw new InvalidOperationException("Quote content without a quote context.");
                    result.Append(quotes.Next(payload));
                    continue;
            }
            var parts = payload.Split('\0');
            if (kind == 'C') result.Append(CounterStyles.Format(scopes.Value(parts[0], offset), parts[1], offset));
            else
            {
                var values = scopes.Values(parts[0], offset);
                for (var i = 0; i < values.Count; i++)
                {
                    if (i > 0) result.Append(parts[1]);
                    result.Append(CounterStyles.Format(values[i], parts[2], offset));
                }
            }
        }
        return result.ToString();
    }
}

/// <summary>
/// The quotation marks q elements and open-quote/close-quote content insert, and the nesting depth they
/// share in document order (CSS Generated Content 3, section 3.2). An open quote prints the pair of its
/// depth (the last pair once the depth passes the pairs given) and deepens it; a close quote first leaves
/// a level and prints nothing at depth zero; no-open-quote and no-close-quote change the depth silently.
/// </summary>
internal sealed class QuoteMarks
{
    private int depth;
    // The computed quotes of the box that inserts the next mark: null for auto (the English pairs), the
    // empty string for none, else the strings joined by NUL, open and close of each level in turn.
    private string? pairs;
    private bool ascii;

    /// <summary>Selects the quotes value and the font of the box that inserts the next marks.</summary>
    internal QuoteMarks For(string? quotes, bool builtInFont)
    {
        pairs = quotes;
        ascii = builtInFont;
        return this;
    }

    internal string Next(string kind)
    {
        switch (kind)
        {
            case "no": depth++; return "";
            case "nc": if (depth > 0) depth--; return "";
            case "o": return Mark(depth++, open: true);
            default: return depth == 0 ? "" : Mark(--depth, open: false);
        }
    }

    private string Mark(int level, bool open)
    {
        if (pairs is null)
        {
            // The English pairs of quotes:auto. Text in the built-in font is ASCII-only, so it gets ASCII marks.
            if (ascii) return level == 0 ? "\"" : "'";
            return level == 0 ? open ? "“" : "”" : open ? "‘" : "’";
        }
        if (pairs.Length == 0) return "";
        var marks = pairs.Split('\0');
        var pair = Math.Min(level, marks.Length / 2 - 1);
        return marks[2 * pair + (open ? 0 : 1)];
    }
}

/// <summary>
/// The predefined counter styles of list-style-type, counter() and counters() (CSS Counter Styles 3,
/// section 6) that FactsPDF prints, how they print an integer and the suffix a list marker adds after it.
/// A value outside a style's range prints in its fallback (decimal, or cjk-decimal for the earthly
/// branch and heavenly stem), and a list marker keeps the original style's suffix, as Chrome prints them.
/// </summary>
internal static class CounterStyles
{
    internal const string SupportedList =
        "decimal, decimal-leading-zero, lower-alpha, lower-latin, upper-alpha, upper-latin, lower-roman, upper-roman, lower-greek, " +
        "armenian, upper-armenian, lower-armenian, georgian, cjk-decimal, cjk-earthly-branch, cjk-heavenly-stem, hiragana, katakana, " +
        "hiragana-iroha, katakana-iroha and none";

    internal static bool Supported(string style) => style is "decimal" or "decimal-leading-zero" or "lower-alpha"
        or "lower-latin" or "upper-alpha" or "upper-latin" or "lower-roman" or "upper-roman" or "lower-greek"
        or "armenian" or "upper-armenian" or "lower-armenian" or "georgian" or "cjk-decimal" or "cjk-earthly-branch"
        or "cjk-heavenly-stem" or "hiragana" or "katakana" or "hiragana-iroha" or "katakana-iroha" or "none";

    /// <summary>The suffix a list marker of the style prints after the number: an ideographic comma for the
    /// CJK and kana styles, else a full stop and a space.</summary>
    internal static string Suffix(string style) => style switch
    {
        "cjk-decimal" or "cjk-earthly-branch" or "cjk-heavenly-stem" or "hiragana" or "katakana"
            or "hiragana-iroha" or "katakana-iroha" => "、",
        "none" => "",
        _ => ". "
    };

    private const string LatinLower = "abcdefghijklmnopqrstuvwxyz";
    private const string LatinUpper = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    // Lower-case Greek without the final sigma.
    private const string Greek = "αβγδεζηθικλμνξοπρστυφχψω";
    private const string CjkDigits = "〇一二三四五六七八九";
    private const string EarthlyBranch = "子丑寅卯辰巳午未申酉戌亥";
    private const string HeavenlyStem = "甲乙丙丁戊己庚辛壬癸";
    private const string Hiragana = "あいうえおかきくけこさしすせそたちつてとなにぬねのはひふへほまみむめもやゆよらりるれろわゐゑをん";
    private const string Katakana = "アイウエオカキクケコサシスセソタチツテトナニヌネノハヒフヘホマミムメモヤユヨラリルレロワヰヱヲン";
    private const string HiraganaIroha = "いろはにほへとちりぬるをわかよたれそつねならむうゐのおくやまけふこえてあさきゆめみしゑひもせす";
    private const string KatakanaIroha = "イロハニホヘトチリヌルヲワカヨタレソツネナラムウヰノオクヤマケフコエテアサキユメミシヱヒモセス";
    // The georgian additive symbols from 1 to 10000 in ascending value order.
    private static readonly (int Value, char Symbol)[] GeorgianSymbols =
    [
        (1, 'ა'), (2, 'ბ'), (3, 'გ'), (4, 'დ'), (5, 'ე'), (6, 'ვ'), (7, 'ზ'), (8, 'ჱ'), (9, 'თ'),
        (10, 'ი'), (20, 'კ'), (30, 'ლ'), (40, 'მ'), (50, 'ნ'), (60, 'ჲ'), (70, 'ო'), (80, 'პ'), (90, 'ჟ'),
        (100, 'რ'), (200, 'ს'), (300, 'ტ'), (400, 'ჳ'), (500, 'ფ'), (600, 'ქ'), (700, 'ღ'), (800, 'ყ'), (900, 'შ'),
        (1000, 'ჩ'), (2000, 'ც'), (3000, 'ძ'), (4000, 'წ'), (5000, 'ჭ'), (6000, 'ხ'), (7000, 'ჴ'), (8000, 'ჯ'), (9000, 'ჰ'),
        (10000, 'ჵ')
    ];

    internal static string Format(int value, string style, int offset)
    {
        switch (style)
        {
            case "none": return "";
            case "decimal-leading-zero":
                // Chrome pads 0 to 9 only; a negative number prints as plain decimal.
                return value is >= 0 and < 10
                    ? "0" + value.ToString(CultureInfo.InvariantCulture)
                    : value.ToString(CultureInfo.InvariantCulture);
            case "lower-alpha" or "lower-latin" when value >= 1: return Alphabetic(value, LatinLower);
            case "upper-alpha" or "upper-latin" when value >= 1: return Alphabetic(value, LatinUpper);
            case "lower-roman" when value is >= 1 and <= 3999: return Roman(value).ToLowerInvariant();
            case "upper-roman" when value is >= 1 and <= 3999: return Roman(value);
            case "lower-greek" when value >= 1: return Alphabetic(value, Greek);
            case "armenian" or "upper-armenian" or "lower-armenian" when value >= 1:
                // Chrome writes 10000 and above with combining circumflexes, which FactsPDF cannot position.
                if (value > 9999)
                    throw new FactsPdfException("FPDF1202",
                        "Armenian counters from 10000 are written with combining marks, which are not supported.", offset);
                return Armenian(value, style == "lower-armenian" ? 'ա' : 'Ա');
            case "georgian" when value is >= 1 and <= 19999: return Additive(value, GeorgianSymbols);
            case "cjk-decimal" when value >= 0: return Numeric(value, CjkDigits);
            case "cjk-earthly-branch" or "cjk-heavenly-stem":
            {
                var symbols = style == "cjk-earthly-branch" ? EarthlyBranch : HeavenlyStem;
                if (value >= 1 && value <= symbols.Length) return symbols[value - 1].ToString();
                return value >= 0 ? Numeric(value, CjkDigits) : value.ToString(CultureInfo.InvariantCulture);
            }
            case "hiragana" when value >= 1: return Alphabetic(value, Hiragana);
            case "katakana" when value >= 1: return Alphabetic(value, Katakana);
            case "hiragana-iroha" when value >= 1: return Alphabetic(value, HiraganaIroha);
            case "katakana-iroha" when value >= 1: return Alphabetic(value, KatakanaIroha);
            // decimal, and values outside a style's range, print in decimal.
            default: return value.ToString(CultureInfo.InvariantCulture);
        }
    }

    private static string Alphabetic(int value, string symbols)
    {
        var chars = new StringBuilder(8);
        var ordinal = (long)value;
        while (ordinal > 0)
        {
            ordinal--;
            chars.Insert(0, symbols[(int)(ordinal % symbols.Length)]);
            ordinal /= symbols.Length;
        }
        return chars.ToString();
    }

    private static string Numeric(int value, string digits)
    {
        if (value == 0) return digits[0].ToString();
        var chars = new StringBuilder(8);
        while (value > 0) { chars.Insert(0, digits[value % 10]); value /= 10; }
        return chars.ToString();
    }

    // The 36 Armenian letters stand for 1-9, 10-90, 100-900 and 1000-9000 in order, so below 10000 the
    // additive representation is one letter per non-zero decimal digit.
    private static string Armenian(int value, char first)
    {
        var chars = new StringBuilder(4);
        for (int power = 3, scale = 1000; power >= 0; power--, scale /= 10)
        {
            var digit = value / scale % 10;
            if (digit > 0) chars.Append((char)(first + power * 9 + digit - 1));
        }
        return chars.ToString();
    }

    private static string Additive(int value, (int Value, char Symbol)[] symbols)
    {
        var chars = new StringBuilder(5);
        for (var i = symbols.Length - 1; i >= 0 && value > 0; i--)
            while (value >= symbols[i].Value) { chars.Append(symbols[i].Symbol); value -= symbols[i].Value; }
        return chars.ToString();
    }

    private static string Roman(int ordinal)
    {
        var result = new StringBuilder(16);
        foreach (var (value, label) in new (int Value, string Label)[]
        {
            (1000, "M"), (900, "CM"), (500, "D"), (400, "CD"), (100, "C"), (90, "XC"),
            (50, "L"), (40, "XL"), (10, "X"), (9, "IX"), (5, "V"), (4, "IV"), (1, "I")
        })
        {
            while (ordinal >= value) { result.Append(label); ordinal -= value; }
        }
        return result.ToString();
    }
}

/// <summary>
/// The CSS counters in scope while the reader walks the tree in document order. A counter created by
/// an element is in scope for that element, its descendants, its following siblings and their
/// descendants, so it lives in the frame of the element's parent and goes out of scope when that frame
/// closes. A counter created where a sibling already created one of the same name replaces it; created
/// below an outer one it nests inside it (counters() lists them outermost first).
/// </summary>
internal sealed class CounterScopes
{
    private sealed class Instance(string name, int value, int frame, bool reversed, bool own = false)
    {
        internal readonly string Name = name;
        internal int Value = value;
        internal readonly int Frame = frame;
        internal readonly bool Reversed = reversed;
        // Created under an outer counter of the same name: in scope for the creating element's own
        // frame only, so a counter an element's children create is never a sibling that replaces it.
        internal readonly bool Own = own;
    }

    private readonly List<Instance> instances = [];
    // The index of the innermost open frame: counters are created in it.
    private int top;

    internal void SetTop(int frame) => top = frame;

    /// <summary>Drops the counters created in frames deeper than <paramref name="frame"/>, which closed.</summary>
    internal void Close(int frame)
    {
        top = frame;
        while (instances.Count > 0 && instances[^1].Frame > frame) instances.RemoveAt(instances.Count - 1);
    }

    private Instance? Innermost(string name)
    {
        for (var i = instances.Count - 1; i >= 0; i--)
            if (instances[i].Name == name) return instances[i];
        return null;
    }

    private Instance Create(string name, int value, bool reversed = false)
    {
        for (var i = instances.Count - 1; i >= 0; i--)
        {
            if (instances[i].Name != name) continue;
            // A counter of the same name created in this frame (by a sibling) is replaced in place.
            if (instances[i].Frame > top || instances[i].Frame == top && !instances[i].Own)
            {
                var replacement = new Instance(name, value, instances[i].Frame, reversed, instances[i].Own);
                instances[i] = replacement;
                return replacement;
            }
            // Below a counter of the same name from an outer frame the new one nests inside it. A
            // following sibling inherits the outer counter instead (a sibling's counter is inherited only
            // when no counter of its name came from the parent), so the nested one is in scope for the
            // creating element and its descendants alone: it belongs to that element's own frame.
            var nested = new Instance(name, value, top + 1, reversed, own: true);
            instances.Add(nested);
            return nested;
        }
        var created = new Instance(name, value, top, reversed);
        instances.Add(created);
        return created;
    }

    private static int Clamp(long value) => (int)Math.Clamp(value, int.MinValue, int.MaxValue);

    internal void Reset(string name, int value, bool reversed = false) => Create(name, value, reversed);

    internal void Increment(string name, int delta)
    {
        var counter = Innermost(name) ?? Create(name, 0);
        counter.Value = Clamp((long)counter.Value + delta);
    }

    internal void Set(string name, int value) => (Innermost(name) ?? Create(name, 0)).Value = value;

    internal int Value(string name, int offset) => Visible(name, offset).Value;

    private Instance Visible(string name, int offset)
    {
        var counter = Innermost(name) ?? Create(name, 0);
        if (counter.Reversed)
            throw new FactsPdfException("FPDF1201", "The list-item counter of an ol with reversed is not supported.", offset);
        return counter;
    }

    internal List<int> Values(string name, int offset)
    {
        _ = Visible(name, offset);
        var values = new List<int>(2);
        foreach (var instance in instances)
            if (instance.Name == name) values.Add(instance.Value);
        return values;
    }

    /// <summary>Applies an element's counter-reset, counter-increment and counter-set in that order.</summary>
    internal void Apply(CounterOps ops)
    {
        if (ops.Reset is { } reset) foreach (var op in reset) Reset(op.Name, op.Value);
        if (ops.Increment is { } increment) foreach (var op in increment) Increment(op.Name, op.Value);
        if (ops.Set is { } set) foreach (var op in set) Set(op.Name, op.Value);
    }
}
