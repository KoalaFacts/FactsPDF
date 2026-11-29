using System.Globalization;
using System.Text;

namespace FactsPDF;

internal enum GridBreadthKind { Length, Fraction, Auto, MinContent, MaxContent }

/// <summary>One track sizing function: a length or percentage, a flexible fraction, auto, min-content or max-content.</summary>
internal readonly record struct GridBreadth(GridBreadthKind Kind, CssLength Length = default, double Fraction = 0)
{
    internal static readonly GridBreadth Auto = new(GridBreadthKind.Auto);
    internal bool IsIntrinsic => Kind is GridBreadthKind.Auto or GridBreadthKind.MinContent or GridBreadthKind.MaxContent;
}

/// <summary>
/// One grid track size: minmax(Min, Max); a plain breadth is minmax(b, b) except that a flexible
/// fraction is minmax(auto, fr); fit-content(L) is minmax(auto, max-content) clamped at L.
/// </summary>
internal readonly record struct GridTrackSize(GridBreadth Min, GridBreadth Max, CssLength? FitContent = null)
{
    internal static readonly GridTrackSize Auto = new(GridBreadth.Auto, GridBreadth.Auto);
    internal bool IsFlexible => Max.Kind == GridBreadthKind.Fraction;
    // A <fixed-size> (CSS Grid 7.2.2): a fixed minimum, or a fixed maximum with an inflexible minimum.
    internal bool IsFixed => FitContent is null && (Min.Kind == GridBreadthKind.Length
        || Max.Kind == GridBreadthKind.Length && Min.Kind != GridBreadthKind.Fraction);
}

/// <summary>A run of tracks with the line names around them: Names has one entry per line (tracks + 1).</summary>
internal sealed record GridTrackSection(GridTrackSize[] Tracks, string[][] Names)
{
    internal static readonly GridTrackSection Empty = new([], [[]]);
}

/// <summary>
/// A grid-template-rows or grid-template-columns track list: the tracks before an automatic
/// repetition (repeat(auto-fill | auto-fit, ...)), the repeated tracks and the tracks after it.
/// Integer repeat() is expanded when parsed.
/// </summary>
internal sealed record GridTrackList(GridTrackSection Before, GridTrackSection? Repeat, bool AutoFit, GridTrackSection After)
{
    /// <summary>The tracks and line names with the automatic repetition repeated count times.</summary>
    internal (GridTrackSize[] Tracks, string[][] Names, int RepeatStart, int RepeatTracks) Expand(int count)
    {
        var tracks = new List<GridTrackSize>(Before.Tracks);
        var names = new List<List<string>>();
        foreach (var line in Before.Names) names.Add([.. line]);
        var start = tracks.Count;
        var sections = new List<GridTrackSection>();
        if (Repeat is { } repeat)
            for (var r = 0; r < count; r++) sections.Add(repeat);
        sections.Add(After);
        foreach (var section in sections)
        {
            names[^1].AddRange(section.Names[0]);
            for (var t = 0; t < section.Tracks.Length; t++)
            {
                tracks.Add(section.Tracks[t]);
                names.Add([.. section.Names[t + 1]]);
            }
        }
        var repeated = Repeat is null ? 0 : Repeat.Tracks.Length * count;
        return ([.. tracks], [.. names.Select(line => line.ToArray())], start, repeated);
    }
}

/// <summary>grid-template-areas: the named rectangles, rows and columns 0-based with exclusive ends.</summary>
internal sealed record GridAreas(int Rows, int Columns, Dictionary<string, (int Row, int Column, int RowEnd, int ColumnEnd)> Areas);

internal enum GridLineKind { Auto, Line, Span }

/// <summary>
/// One grid-row-start/-end or grid-column-start/-end value: auto; a line (Number nonzero, with an
/// optional name, or Number 0 with a name alone); or a span of Number lines (with an optional name).
/// </summary>
internal readonly record struct GridLine(GridLineKind Kind, int Number = 0, string? Name = null)
{
    internal static readonly GridLine Auto = default;
}

/// <summary>
/// The CSS Grid values the report renderer lays out (CSS Grid Layout 1 and 2 without subgrid and
/// masonry): track lists with lengths, percentages, fr, auto, min-content, max-content, minmax(),
/// fit-content(), repeat() with an integer, auto-fill or auto-fit, and named lines;
/// grid-template-areas; grid-auto-rows/-columns; grid-auto-flow; the line-based placement
/// properties; and the grid-template, grid, grid-row, grid-column and grid-area shorthands, which
/// lower to their longhands. Values are kept as normalised text and parsed per element (em needs
/// the element's font size). Every other value fails with FPDF1202.
/// </summary>
internal static class CssGridValues
{
    internal const int MaxTracks = 1000;
    private const int MaxRepeat = 1000;

    internal static readonly string[] TemplateLonghands = ["grid-template-rows", "grid-template-columns", "grid-template-areas"];
    internal static readonly string[] GridLonghands =
        ["grid-template-rows", "grid-template-columns", "grid-template-areas", "grid-auto-rows", "grid-auto-columns", "grid-auto-flow"];

    internal static bool IsGridName(string name) => name is "grid-template-columns" or "grid-template-rows" or "grid-template-areas"
        or "grid-auto-rows" or "grid-auto-columns" or "grid-auto-flow" or "grid-row-start" or "grid-row-end"
        or "grid-column-start" or "grid-column-end" or "grid-row" or "grid-column" or "grid-area" or "grid-template" or "grid";

    // ---------------------------------------------------------------- tokens

    // Kinds: i ident, n number or dimension or percentage, s string, f function (name without '('),
    // and the punctuation ( ) [ ] , / as themselves.
    private readonly record struct Tok(char Kind, string Text, int Offset);

    private static List<Tok> Tokenize(string value, int offset)
    {
        var tokens = new List<Tok>();
        var i = 0;
        while (i < value.Length)
        {
            var c = value[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }
            if (c is '"' or '\'')
            {
                var end = value.IndexOf(c, i + 1);
                if (end < 0) throw new FactsPdfException("FPDF1202", "Unterminated string in a grid value.", offset);
                tokens.Add(new('s', value[(i + 1)..end], offset));
                i = end + 1;
                continue;
            }
            if (c is '(' or ')' or '[' or ']' or ',' or '/')
            {
                tokens.Add(new(c, c.ToString(), offset));
                i++;
                continue;
            }
            if (char.IsAsciiDigit(c) || c == '.' || (c is '+' or '-') && i + 1 < value.Length
                && (char.IsAsciiDigit(value[i + 1]) || value[i + 1] == '.'))
            {
                var start = i;
                i++;
                while (i < value.Length && (char.IsAsciiDigit(value[i]) || value[i] == '.')) i++;
                while (i < value.Length && (char.IsAsciiLetter(value[i]) || value[i] == '%')) i++;
                tokens.Add(new('n', value[start..i].ToLowerInvariant(), offset));
                continue;
            }
            if (char.IsLetter(c) || c is '-' or '_' || c > 127)
            {
                var start = i;
                while (i < value.Length && (char.IsLetterOrDigit(value[i]) || value[i] is '-' or '_' || value[i] > 127)) i++;
                var text = value[start..i];
                if (i < value.Length && value[i] == '(')
                {
                    tokens.Add(new('f', text.ToLowerInvariant(), offset));
                    i++;
                }
                else tokens.Add(new('i', text, offset));
                continue;
            }
            throw new FactsPdfException("FPDF1202", $"Unexpected '{c}' in a grid value.", offset);
        }
        return tokens;
    }

    private static string Serialize(List<Tok> tokens, int from, int to)
    {
        var text = new StringBuilder();
        for (var i = from; i < to; i++)
        {
            var t = tokens[i];
            var glued = i == from || t.Kind is ')' or ']' or ',' || tokens[i - 1].Kind is 'f' or '[';
            if (!glued) text.Append(' ');
            text.Append(t.Kind switch
            {
                'f' => t.Text + "(",
                's' => "\"" + t.Text + "\"",
                _ => t.Text
            });
        }
        return text.ToString();
    }

    private static bool Keyword(Tok token, string keyword)
        => token.Kind == 'i' && token.Text.Equals(keyword, StringComparison.OrdinalIgnoreCase);

    private static bool IsWide(string value) => value is "inherit" or "initial" or "unset" or "revert" or "revert-layer";

    // ---------------------------------------------------------------- track lists

    private static GridBreadth Breadth(Tok token, string property, bool allowFr, double? root, double? element)
    {
        if (token.Kind == 'i')
        {
            switch (token.Text.ToLowerInvariant())
            {
                case "auto": return GridBreadth.Auto;
                case "min-content": return new(GridBreadthKind.MinContent);
                case "max-content": return new(GridBreadthKind.MaxContent);
            }
        }
        else if (token.Kind == 'n')
        {
            if (token.Text.EndsWith("fr", StringComparison.Ordinal))
            {
                if (!allowFr)
                    throw new FactsPdfException("FPDF1202", $"{property}: a flexible fr size is not allowed here.", token.Offset);
                if (!double.TryParse(token.Text.AsSpan(0, token.Text.Length - 2), NumberStyles.Float, CultureInfo.InvariantCulture, out var fraction)
                    || !double.IsFinite(fraction) || fraction < 0 || fraction > 1_000_000)
                    throw new FactsPdfException("FPDF1202", "A grid fr track needs a nonnegative number.", token.Offset);
                return new(GridBreadthKind.Fraction, Fraction: fraction);
            }
            var length = CssBoxValues.Length(token.Text, token.Offset, root, allowRem: true, elementFontSize: element, allowEm: true);
            if (length.Value < 0 || length.IsMixed && length.Fixed < 0)
                throw new FactsPdfException("FPDF1202", $"{property}: track sizes cannot be negative.", token.Offset);
            return new(GridBreadthKind.Length, length);
        }
        throw new FactsPdfException("FPDF1202",
            $"{property} supports lengths, percentages, fr, auto, min-content, max-content, minmax(), fit-content(), repeat() and [line names].",
            token.Offset);
    }

    // One <track-size> at tokens[i] (advancing i).
    private static GridTrackSize TrackSize(List<Tok> tokens, ref int i, string property, double? root, double? element)
    {
        var token = tokens[i];
        if (token.Kind == 'f' && token.Text == "minmax")
        {
            if (i + 4 >= tokens.Count || tokens[i + 2].Kind != ',' || tokens[i + 4].Kind != ')')
                throw new FactsPdfException("FPDF1202", "minmax() takes a minimum and a maximum track size.", token.Offset);
            var min = Breadth(tokens[i + 1], property, allowFr: false, root, element);
            var max = Breadth(tokens[i + 3], property, allowFr: true, root, element);
            i += 5;
            return new(min, max);
        }
        if (token.Kind == 'f' && token.Text == "fit-content")
        {
            if (i + 2 >= tokens.Count || tokens[i + 2].Kind != ')' || tokens[i + 1].Kind != 'n')
                throw new FactsPdfException("FPDF1202", "fit-content() takes one length or percentage.", token.Offset);
            var limit = Breadth(tokens[i + 1], property, allowFr: false, root, element);
            i += 3;
            return new(GridBreadth.Auto, new(GridBreadthKind.MaxContent), limit.Length);
        }
        if (token.Kind == 'f')
            throw new FactsPdfException("FPDF1202", $"{property}: {token.Text}() is not a track size.", token.Offset);
        var breadth = Breadth(token, property, allowFr: true, root, element);
        i++;
        return breadth.Kind == GridBreadthKind.Fraction ? new(GridBreadth.Auto, breadth) : new(breadth, breadth);
    }

    // [ name* ] at tokens[i], appended to names.
    private static void LineNames(List<Tok> tokens, ref int i, List<string> names, string property)
    {
        i++;
        while (i < tokens.Count && tokens[i].Kind == 'i')
        {
            var name = tokens[i].Text;
            if (name is "span" or "auto" || IsWide(name.ToLowerInvariant()))
                throw new FactsPdfException("FPDF1202", $"{property}: '{name}' cannot be a line name.", tokens[i].Offset);
            names.Add(name);
            i++;
        }
        if (i >= tokens.Count || tokens[i].Kind != ']')
            throw new FactsPdfException("FPDF1202", $"{property}: a line name list needs identifiers and a closing ].", tokens[Math.Min(i, tokens.Count - 1)].Offset);
        i++;
    }

    // A run of [names]? size ... [names]? ending at `stop` (a token kind) or the end; returns the section.
    private static GridTrackSection Section(List<Tok> tokens, ref int i, char stop, string property, double? root, double? element,
        bool allowRepeat, out int autoRepeatAt, out GridTrackSection? autoRepeat, out bool autoFit)
    {
        autoRepeatAt = -1; autoRepeat = null; autoFit = false;
        var tracks = new List<GridTrackSize>();
        var names = new List<List<string>> { new() };
        while (i < tokens.Count && tokens[i].Kind != stop)
        {
            var token = tokens[i];
            if (token.Kind == '[') { LineNames(tokens, ref i, names[^1], property); continue; }
            if (token.Kind == 'f' && token.Text == "repeat")
            {
                if (!allowRepeat)
                    throw new FactsPdfException("FPDF1202", $"{property}: repeat() cannot be nested or used here.", token.Offset);
                i++;
                if (i >= tokens.Count) throw new FactsPdfException("FPDF1202", "repeat() needs a count and tracks.", token.Offset);
                var countToken = tokens[i];
                int count;
                bool auto;
                if (Keyword(countToken, "auto-fill") || Keyword(countToken, "auto-fit"))
                {
                    if (autoRepeat is not null)
                        throw new FactsPdfException("FPDF1202", $"{property}: only one repeat(auto-fill) or repeat(auto-fit) is allowed.", countToken.Offset);
                    auto = true;
                    autoFit = Keyword(countToken, "auto-fit");
                    count = 1;
                }
                else if (countToken.Kind == 'n' && int.TryParse(countToken.Text, NumberStyles.None, CultureInfo.InvariantCulture, out count)
                    && count is >= 1 and <= MaxRepeat)
                    auto = false;
                else throw new FactsPdfException("FPDF1202", "repeat() needs a positive integer, auto-fill or auto-fit.", countToken.Offset);
                i++;
                if (i >= tokens.Count || tokens[i].Kind != ',')
                    throw new FactsPdfException("FPDF1202", "repeat() needs a comma after its count.", countToken.Offset);
                i++;
                var inner = Section(tokens, ref i, ')', property, root, element, allowRepeat: false, out _, out _, out _);
                if (i >= tokens.Count) throw new FactsPdfException("FPDF1202", "repeat() needs a closing parenthesis.", token.Offset);
                i++;
                if (inner.Tracks.Length == 0)
                    throw new FactsPdfException("FPDF1202", "repeat() needs at least one track.", token.Offset);
                if (auto)
                {
                    if (inner.Tracks.Any(track => !track.IsFixed))
                        throw new FactsPdfException("FPDF1202",
                            "repeat(auto-fill) and repeat(auto-fit) take only fixed track sizes (a length, or minmax() with a length).", token.Offset);
                    autoRepeatAt = tracks.Count;
                    autoRepeat = inner;
                    // The section continues after the repetition; the caller splits it at autoRepeatAt.
                    names.Add(["\u0000repeat"]);
                    continue;
                }
                for (var r = 0; r < count; r++)
                {
                    names[^1].AddRange(inner.Names[0]);
                    for (var t = 0; t < inner.Tracks.Length; t++)
                    {
                        tracks.Add(inner.Tracks[t]);
                        names.Add([.. inner.Names[t + 1]]);
                    }
                    if (tracks.Count > MaxTracks)
                        throw new FactsPdfException("FPDF1202", $"{property} supports at most {MaxTracks} tracks.", token.Offset);
                }
                continue;
            }
            tracks.Add(TrackSize(tokens, ref i, property, root, element));
            names.Add([]);
            if (tracks.Count > MaxTracks)
                throw new FactsPdfException("FPDF1202", $"{property} supports at most {MaxTracks} tracks.", token.Offset);
        }
        return new([.. tracks], [.. names.Select(line => line.ToArray())]);
    }

    // A <track-list> or <auto-track-list> from tokens[i] up to `stop` or the end.
    private static GridTrackList TrackList(List<Tok> tokens, ref int i, char stop, string property, double? root, double? element,
        bool allowAutoRepeat = true)
    {
        var start = i;
        var section = Section(tokens, ref i, stop, property, root, element, allowRepeat: true,
            out var autoAt, out var autoRepeat, out var autoFit);
        if (autoRepeat is null)
        {
            if (section.Tracks.Length == 0)
                throw new FactsPdfException("FPDF1202", $"{property} needs at least one track.", tokens[Math.Min(start, tokens.Count - 1)].Offset);
            return new(section, null, false, GridTrackSection.Empty);
        }
        if (!allowAutoRepeat)
            throw new FactsPdfException("FPDF1202", $"{property}: repeat(auto-fill) and repeat(auto-fit) are not allowed here.", tokens[start].Offset);
        // The marker line separates the tracks before and after the repetition.
        var marker = Array.FindIndex(section.Names, line => line.Length > 0 && line[0] == "\u0000repeat");
        var beforeNames = section.Names[..marker];
        var afterNames = new List<string[]> { section.Names[marker][1..] };
        afterNames.AddRange(section.Names[(marker + 1)..]);
        var before = new GridTrackSection(section.Tracks[..autoAt], beforeNames);
        var after = new GridTrackSection(section.Tracks[autoAt..], [.. afterNames]);
        if (before.Tracks.Concat(after.Tracks).Any(track => !track.IsFixed))
            throw new FactsPdfException("FPDF1202",
                $"{property}: tracks beside repeat(auto-fill) or repeat(auto-fit) must have fixed sizes.", tokens[start].Offset);
        return new(before, autoRepeat, autoFit, after);
    }

    /// <summary>A grid-template-rows or -columns value; null is none.</summary>
    internal static GridTrackList? Template(string value, int offset, string property, double? root = null, double? element = null)
    {
        var tokens = Tokenize(value, offset);
        if (tokens.Count == 1 && Keyword(tokens[0], "none")) return null;
        if (tokens.Count == 0) throw new FactsPdfException("FPDF1202", "Empty CSS declaration.", offset);
        if (tokens.Any(token => token.Kind == 'i' && (Keyword(token, "subgrid") || Keyword(token, "masonry"))))
            throw new FactsPdfException("FPDF1202", $"{property}: subgrid and masonry are not supported.", offset);
        var i = 0;
        var list = TrackList(tokens, ref i, '\0', property, root, element);
        if (i != tokens.Count) throw new FactsPdfException("FPDF1202", $"Unexpected token in {property}.", offset);
        return list;
    }

    /// <summary>grid-auto-rows or grid-auto-columns: one or more track sizes; null is auto.</summary>
    internal static GridTrackSize[]? AutoTracks(string value, int offset, string property, double? root = null, double? element = null)
    {
        var tokens = Tokenize(value, offset);
        if (tokens.Count == 0) throw new FactsPdfException("FPDF1202", "Empty CSS declaration.", offset);
        if (tokens.Count == 1 && Keyword(tokens[0], "auto")) return null;
        var sizes = new List<GridTrackSize>();
        var i = 0;
        while (i < tokens.Count)
        {
            if (tokens[i].Kind is '[' || tokens[i].Kind == 'f' && tokens[i].Text == "repeat")
                throw new FactsPdfException("FPDF1202", $"{property} takes track sizes only (no line names or repeat()).", tokens[i].Offset);
            sizes.Add(TrackSize(tokens, ref i, property, root, element));
            if (sizes.Count > MaxTracks) throw new FactsPdfException("FPDF1202", $"{property} supports at most {MaxTracks} tracks.", offset);
        }
        return [.. sizes];
    }

    /// <summary>grid-auto-flow: (column, dense).</summary>
    internal static (bool Column, bool Dense) AutoFlow(string value, int offset)
    {
        var tokens = Tokenize(value, offset);
        bool? column = null; var dense = false;
        foreach (var token in tokens)
        {
            if (Keyword(token, "row") && column is null) column = false;
            else if (Keyword(token, "column") && column is null) column = true;
            else if (Keyword(token, "dense") && !dense) dense = true;
            else throw new FactsPdfException("FPDF1202", "grid-auto-flow supports row or column and dense.", offset);
        }
        if (tokens.Count == 0) throw new FactsPdfException("FPDF1202", "Empty CSS declaration.", offset);
        return (column ?? false, dense);
    }

    /// <summary>grid-template-areas; null is none.</summary>
    internal static GridAreas? Areas(string value, int offset)
    {
        var tokens = Tokenize(value, offset);
        if (tokens.Count == 1 && Keyword(tokens[0], "none")) return null;
        if (tokens.Count == 0 || tokens.Any(token => token.Kind != 's'))
            throw new FactsPdfException("FPDF1202", "grid-template-areas takes none or one string per row.", offset);
        return AreasOf(tokens.Select(token => token.Text).ToList(), offset);
    }

    private static GridAreas AreasOf(List<string> rows, int offset)
    {
        var cells = new List<List<string?>>();
        foreach (var row in rows)
        {
            var line = new List<string?>();
            var i = 0;
            while (i < row.Length)
            {
                var c = row[i];
                if (c is ' ' or '\t' or '\n' or '\r' or '\f') { i++; continue; }
                if (c == '.')
                {
                    while (i < row.Length && row[i] == '.') i++;
                    line.Add(null);
                    continue;
                }
                if (char.IsLetterOrDigit(c) || c is '-' or '_' || c > 127)
                {
                    var start = i;
                    while (i < row.Length && (char.IsLetterOrDigit(row[i]) || row[i] is '-' or '_' || row[i] > 127)) i++;
                    line.Add(row[start..i]);
                    continue;
                }
                throw new FactsPdfException("FPDF1202", "grid-template-areas: a cell name holds an invalid character.", offset);
            }
            if (line.Count == 0) throw new FactsPdfException("FPDF1202", "grid-template-areas: a row string is empty.", offset);
            cells.Add(line);
        }
        var columns = cells[0].Count;
        if (cells.Any(line => line.Count != columns))
            throw new FactsPdfException("FPDF1202", "grid-template-areas: every row needs the same number of cells.", offset);
        if (columns > MaxTracks || cells.Count > MaxTracks)
            throw new FactsPdfException("FPDF1202", $"grid-template-areas supports at most {MaxTracks} rows and columns.", offset);
        var areas = new Dictionary<string, (int Row, int Column, int RowEnd, int ColumnEnd)>(StringComparer.Ordinal);
        for (var r = 0; r < cells.Count; r++)
            for (var c = 0; c < columns; c++)
            {
                if (cells[r][c] is not { } name || areas.ContainsKey(name)) continue;
                var columnEnd = c;
                while (columnEnd < columns && cells[r][columnEnd] == name) columnEnd++;
                var rowEnd = r;
                while (rowEnd < cells.Count && cells[rowEnd][c] == name) rowEnd++;
                areas[name] = (r, c, rowEnd, columnEnd);
            }
        // Every named area must be one filled rectangle.
        for (var r = 0; r < cells.Count; r++)
            for (var c = 0; c < columns; c++)
                if (cells[r][c] is { } name)
                {
                    var area = areas[name];
                    if (r < area.Row || r >= area.RowEnd || c < area.Column || c >= area.ColumnEnd)
                        throw new FactsPdfException("FPDF1202", $"grid-template-areas: '{name}' is not a rectangle.", offset);
                }
        foreach (var (name, area) in areas)
            for (var r = area.Row; r < area.RowEnd; r++)
                for (var c = area.Column; c < area.ColumnEnd; c++)
                    if (cells[r][c] != name)
                        throw new FactsPdfException("FPDF1202", $"grid-template-areas: '{name}' is not a rectangle.", offset);
        return new(cells.Count, columns, areas);
    }

    /// <summary>One placement longhand value.</summary>
    internal static GridLine Line(string value, int offset)
    {
        var tokens = Tokenize(value, offset);
        return LineOf(tokens, 0, tokens.Count, offset);
    }

    private static GridLine LineOf(List<Tok> tokens, int from, int to, int offset)
    {
        const string error = "Grid placement supports auto, a line number, a line name, both, or span with a number or name.";
        if (to - from == 1 && Keyword(tokens[from], "auto")) return GridLine.Auto;
        if (to <= from || to - from > 3) throw new FactsPdfException("FPDF1202", error, offset);
        var span = false; int? number = null; string? name = null;
        for (var i = from; i < to; i++)
        {
            var t = tokens[i];
            if (Keyword(t, "span") && !span && (i == from || i == to - 1)) span = true;
            else if (t.Kind == 'n' && number is null
                && int.TryParse(t.Text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n)
                && n is >= -10_000 and <= 10_000 and not 0)
                number = n;
            else if (t.Kind == 'i' && name is null && !Keyword(t, "auto") && !Keyword(t, "span") && !IsWide(t.Text.ToLowerInvariant()))
                name = t.Text;
            else throw new FactsPdfException("FPDF1202", error, offset);
        }
        if (span)
        {
            if (number is < 0 || number is null && name is null) throw new FactsPdfException("FPDF1202", error, offset);
            return new(GridLineKind.Span, number ?? 1, name);
        }
        if (number is null && name is null) throw new FactsPdfException("FPDF1202", error, offset);
        return new(GridLineKind.Line, number ?? 0, name);
    }

    // ---------------------------------------------------------------- shorthands and validation

    /// <summary>
    /// Validates a grid declaration and lowers a shorthand into its longhands, as (name, value) in
    /// order. A CSS-wide keyword goes to every longhand.
    /// </summary>
    internal static List<(string Name, string Value)> Compile(string name, string value, int offset)
    {
        var result = new List<(string, string)>();
        var trimmed = value.Trim();
        var lower = trimmed.ToLowerInvariant();
        string[] longhands = name switch
        {
            "grid-row" => ["grid-row-start", "grid-row-end"],
            "grid-column" => ["grid-column-start", "grid-column-end"],
            "grid-area" => ["grid-row-start", "grid-column-start", "grid-row-end", "grid-column-end"],
            "grid-template" => TemplateLonghands,
            "grid" => GridLonghands,
            _ => [name]
        };
        if (IsWide(lower))
        {
            foreach (var longhand in longhands) result.Add((longhand, lower));
            return result;
        }
        var tokens = Tokenize(trimmed, offset);
        if (tokens.Count == 0) throw new FactsPdfException("FPDF1202", "Empty CSS declaration.", offset);
        switch (name)
        {
            case "grid-template-columns" or "grid-template-rows":
                _ = Template(trimmed, offset, name);
                result.Add((name, Serialize(tokens, 0, tokens.Count)));
                break;
            case "grid-template-areas":
                _ = Areas(trimmed, offset);
                result.Add((name, Serialize(tokens, 0, tokens.Count)));
                break;
            case "grid-auto-rows" or "grid-auto-columns":
                _ = AutoTracks(trimmed, offset, name);
                result.Add((name, Serialize(tokens, 0, tokens.Count)));
                break;
            case "grid-auto-flow":
            {
                var (column, dense) = AutoFlow(trimmed, offset);
                result.Add((name, (column ? "column" : "row") + (dense ? " dense" : "")));
                break;
            }
            case "grid-row-start" or "grid-row-end" or "grid-column-start" or "grid-column-end":
                _ = LineOf(tokens, 0, tokens.Count, offset);
                result.Add((name, Serialize(tokens, 0, tokens.Count)));
                break;
            case "grid-row" or "grid-column" or "grid-area":
                Placement(tokens, longhands, offset, result);
                break;
            case "grid-template":
                TemplateShorthand(tokens, offset, result);
                break;
            default:
                GridShorthand(tokens, offset, result);
                break;
        }
        return result;
    }

    private static List<(int From, int To)> SplitAtSlashes(List<Tok> tokens, int from, int to)
    {
        var parts = new List<(int, int)>();
        var start = from;
        var depth = 0;
        for (var i = from; i < to; i++)
        {
            if (tokens[i].Kind is 'f' or '(') depth++;
            else if (tokens[i].Kind == ')') depth--;
            else if (tokens[i].Kind == '/' && depth == 0)
            {
                parts.Add((start, i));
                start = i + 1;
            }
        }
        parts.Add((start, to));
        return parts;
    }

    // grid-row / grid-column / grid-area: an omitted end repeats a lone name, otherwise is auto.
    private static void Placement(List<Tok> tokens, string[] longhands, int offset, List<(string, string)> result)
    {
        var parts = SplitAtSlashes(tokens, 0, tokens.Count);
        if (parts.Count > longhands.Length)
            throw new FactsPdfException("FPDF1202", $"Too many '/'-separated lines for {longhands.Length} placement longhands.", offset);
        var values = new string[longhands.Length];
        var lines = new GridLine[longhands.Length];
        for (var p = 0; p < parts.Count; p++)
        {
            lines[p] = LineOf(tokens, parts[p].From, parts[p].To, offset);
            values[p] = Serialize(tokens, parts[p].From, parts[p].To);
        }
        for (var p = parts.Count; p < longhands.Length; p++)
        {
            // The value omitted copies a lone custom-ident from its opposite (or start) line.
            var source = longhands.Length == 4 ? (p == 1 ? 0 : p - 2) : 0;
            var copy = lines[source] is { Kind: GridLineKind.Line, Number: 0, Name: { } lone } ? lone : null;
            values[p] = copy ?? "auto";
            lines[p] = copy is null ? GridLine.Auto : new GridLine(GridLineKind.Line, 0, copy);
        }
        for (var p = 0; p < longhands.Length; p++) result.Add((longhands[p], values[p]));
    }

    // grid-template: none | rows / columns | [ names? string size? names? ]+ [ / columns ]?
    private static void TemplateShorthand(List<Tok> tokens, int offset, List<(string, string)> result)
    {
        if (tokens.Count == 1 && Keyword(tokens[0], "none"))
        {
            result.Add(("grid-template-rows", "none"));
            result.Add(("grid-template-columns", "none"));
            result.Add(("grid-template-areas", "none"));
            return;
        }
        var parts = SplitAtSlashes(tokens, 0, tokens.Count);
        if (parts.Count > 2) throw new FactsPdfException("FPDF1202", "grid-template takes rows and columns separated by one '/'.", offset);
        if (!tokens.Any(token => token.Kind == 's'))
        {
            if (parts.Count != 2) throw new FactsPdfException("FPDF1202", "grid-template needs rows / columns.", offset);
            var rows = Serialize(tokens, parts[0].From, parts[0].To);
            var columns = Serialize(tokens, parts[1].From, parts[1].To);
            _ = Template(rows, offset, "grid-template");
            _ = Template(columns, offset, "grid-template");
            result.Add(("grid-template-rows", rows));
            result.Add(("grid-template-columns", columns));
            result.Add(("grid-template-areas", "none"));
            return;
        }
        // The areas form: each string is a row, followed by an optional row size; names around it.
        var strings = new List<string>();
        var rowText = new List<string>();
        var (from, to) = parts[0];
        var i = from;
        while (i < to)
        {
            var t = tokens[i];
            if (t.Kind == '[')
            {
                var start = i;
                var skip = new List<string>();
                LineNames(tokens, ref i, skip, "grid-template");
                rowText.Add(Serialize(tokens, start, i));
                continue;
            }
            if (t.Kind != 's') throw new FactsPdfException("FPDF1202", "grid-template: each row size must follow its area string.", offset);
            strings.Add(t.Text);
            i++;
            if (i < to && tokens[i].Kind is not ('s' or '['))
            {
                var start = i;
                _ = TrackSize(tokens, ref i, "grid-template", null, null);
                rowText.Add(Serialize(tokens, start, i));
            }
            else rowText.Add("auto");
        }
        _ = AreasOf(strings, offset);
        var rowsValue = string.Join(' ', rowText);
        _ = Template(rowsValue, offset, "grid-template");
        result.Add(("grid-template-rows", rowsValue));
        if (parts.Count == 2)
        {
            var columns = Serialize(tokens, parts[1].From, parts[1].To);
            var list = Template(columns, offset, "grid-template");
            if (list?.Repeat is not null)
                throw new FactsPdfException("FPDF1202", "grid-template: the columns of the areas form cannot use repeat(auto-fill) or repeat(auto-fit).", offset);
            result.Add(("grid-template-columns", columns));
        }
        else result.Add(("grid-template-columns", "none"));
        result.Add(("grid-template-areas", string.Join(' ', strings.Select(text => "\"" + text + "\""))));
    }

    // grid: <grid-template> | rows / auto-flow dense? columns? | auto-flow dense? rows? / columns.
    private static void GridShorthand(List<Tok> tokens, int offset, List<(string, string)> result)
    {
        var flowAt = tokens.FindIndex(token => Keyword(token, "auto-flow"));
        if (flowAt < 0)
        {
            TemplateShorthand(tokens, offset, result);
            result.Add(("grid-auto-rows", "auto"));
            result.Add(("grid-auto-columns", "auto"));
            result.Add(("grid-auto-flow", "row"));
            return;
        }
        var parts = SplitAtSlashes(tokens, 0, tokens.Count);
        if (parts.Count != 2) throw new FactsPdfException("FPDF1202", "grid with auto-flow needs one '/'.", offset);
        var columnFlow = flowAt > parts[0].To;
        var (flowFrom, flowTo) = columnFlow ? parts[1] : parts[0];
        var (otherFrom, otherTo) = columnFlow ? parts[0] : parts[1];
        var i = flowFrom;
        var dense = false;
        var sawFlow = false;
        while (i < flowTo && (Keyword(tokens[i], "auto-flow") || Keyword(tokens[i], "dense")))
        {
            if (Keyword(tokens[i], "auto-flow")) { if (sawFlow) break; sawFlow = true; }
            else { if (dense) break; dense = true; }
            i++;
        }
        var autoStart = i;
        // dense may also follow auto-flow after the sizes; only the keyword-first order is accepted.
        var autoSizes = autoStart < flowTo ? Serialize(tokens, autoStart, flowTo) : "auto";
        if (!sawFlow) throw new FactsPdfException("FPDF1202", "grid: auto-flow must start its side of the '/'.", offset);
        _ = AutoTracks(autoSizes, offset, "grid");
        var other = Serialize(tokens, otherFrom, otherTo);
        _ = Template(other, offset, "grid");
        result.Add(("grid-template-rows", columnFlow ? other : "none"));
        result.Add(("grid-template-columns", columnFlow ? "none" : other));
        result.Add(("grid-template-areas", "none"));
        result.Add(("grid-auto-rows", columnFlow ? "auto" : autoSizes));
        result.Add(("grid-auto-columns", columnFlow ? autoSizes : "auto"));
        result.Add(("grid-auto-flow", (columnFlow ? "column" : "row") + (dense ? " dense" : "")));
    }

    // justify-items/justify-self keywords; null is justify-self:auto.
    internal static FlexAlign? Justify(string value, int offset, bool self) => value switch
    {
        "auto" when self => null,
        "normal" or "stretch" => FlexAlign.Stretch,
        "start" or "self-start" or "flex-start" or "left" => FlexAlign.Start,
        "end" or "self-end" or "flex-end" or "right" => FlexAlign.End,
        "center" => FlexAlign.Center,
        _ => throw new FactsPdfException("FPDF1202", (self ? "justify-self supports auto, " : "justify-items supports ")
            + "normal, stretch, start, end, center, left and right.", offset)
    };
}
