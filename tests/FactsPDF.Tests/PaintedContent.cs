using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace FactsPDF.Tests;

/// <summary>One text object of a page (<paramref name="Codes"/> holds the text up to its first kerning adjustment): where its baseline starts, its size, its fill, and the colour and width of its outline.</summary>
internal sealed record PaintedText(string Codes, double X, double Baseline, double Size, string? Ink, string? Outline = null, double OutlineWidth = 0);

/// <summary>Reads what an uncompressed PDF paints, so a test can assert positions, colours and outlines instead of "the bytes differ".</summary>
internal static partial class PaintedContent
{
    private const string Num = @"-?[\d.]+";

    [GeneratedRegex(@"(?:(?<ink>" + Num + " " + Num + " " + Num + @") rg )?BT /F\d+ (?<size>" + Num + @") Tf (?<state>[^<\[]*?)1 0 0 1 (?<x>" + Num + ") (?<y>" + Num + @") Tm \[?<(?<codes>[0-9A-F]+)>")]
    private static partial Regex TextObject();

    [GeneratedRegex("(?<ink>" + Num + " " + Num + " " + Num + ") rg")]
    private static partial Regex Fill();

    [GeneratedRegex("(?<ink>" + Num + " " + Num + " " + Num + ") RG")]
    private static partial Regex Stroke();

    [GeneratedRegex("(?<width>" + Num + ") w ")]
    private static partial Regex LineWidth();

    [GeneratedRegex(@"q (?<path>(?:" + Num + @" |[mlch]\s|re\s|\n)+)(?<rule>W\*?) n")]
    private static partial Regex Clip();

    internal static PaintedText[] Texts(byte[] pdf) =>
    [
        .. TextObject().Matches(Encoding.Latin1.GetString(pdf)).Select(match =>
        {
            var state = match.Groups["state"].Value;
            var ink = match.Groups["ink"] is { Success: true } before ? before.Value : Fill().Match(state).Groups["ink"].Value;
            // Text rendering mode 1 strokes the glyphs, mode 2 fills and then strokes them.
            var strokes = state.Contains(" 1 Tr ", StringComparison.Ordinal);
            var outlined = strokes || state.Contains(" 2 Tr ", StringComparison.Ordinal);
            return new PaintedText(match.Groups["codes"].Value, Number(match.Groups["x"].Value), Number(match.Groups["y"].Value),
                Number(match.Groups["size"].Value), strokes ? null : Hex(ink),
                outlined ? Hex(Stroke().Match(state).Groups["ink"].Value) : null,
                outlined ? Number(LineWidth().Match(state).Groups["width"].Value) : 0);
        })
    ];

    /// <summary>Every clip path as its operators with their points, measured right and down from the given top-left corner.</summary>
    internal static (string Operator, double[] Points)[][] Clips(byte[] pdf, double left, double top) =>
    [
        .. Clip().Matches(Encoding.Latin1.GetString(pdf)).Select(match =>
        {
            var result = new List<(string, double[])>();
            var numbers = new List<double>();
            foreach (var word in match.Groups["path"].Value.Split([' ', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                if (word is not ("m" or "l" or "c" or "h" or "re")) { numbers.Add(Number(word)); continue; }
                double[] points = word == "re"
                    // A rectangle as its left, top, right and bottom edges.
                    ? [numbers[0] - left, top - numbers[1] - numbers[3], numbers[0] + numbers[2] - left, top - numbers[1]]
                    : [.. numbers.Select((value, i) => i % 2 == 0 ? value - left : top - value)];
                result.Add((word, points));
                numbers.Clear();
            }
            return result.ToArray();
        })
    ];

    /// <summary>The character a four-digit code stands for, from the ToUnicode map a reader copies text with.</summary>
    internal static string Character(byte[] pdf, string code)
    {
        var match = Regex.Match(Encoding.Latin1.GetString(pdf), "<" + code + "> <([0-9A-F]+)>");
        return match.Success ? Encoding.BigEndianUnicode.GetString(Convert.FromHexString(match.Groups[1].Value)) : "";
    }

    private static double Number(string text) => double.Parse(text, CultureInfo.InvariantCulture);

    private static string Hex(string ink) =>
        "#" + string.Concat(ink.Split(' ').Select(part => ((int)Math.Round(Number(part) * 255)).ToString("x2", CultureInfo.InvariantCulture)));
}
