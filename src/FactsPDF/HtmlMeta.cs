namespace FactsPDF;

/// <summary>
/// The meta element's attributes, judged as a browser's print output does. A meta element only
/// names metadata a static render never reads, with the exceptions checked here: a character set
/// the reader does not decode would decode the source differently, <c>color-scheme</c> resolving to
/// dark repaints the canvas and text, an immediate refresh navigates away before the page is printed
/// and a Content-Security-Policy directive that governs styles, images, fonts or the base URL can
/// block what the page shows. Those fail with FPDF1103; every other meta changes nothing (a refresh
/// with a delay of a second or more, or one a browser ignores, fires only after the print; a policy
/// for scripts, frames, connections and the like governs nothing a static render loads).
/// </summary>
internal static class HtmlMeta
{
    private static readonly System.Buffers.SearchValues<char> CharsetEnd = System.Buffers.SearchValues.Create(" \t\n\f\r;");
    private static readonly System.Buffers.SearchValues<char> AsciiWhitespace = System.Buffers.SearchValues.Create(" \t\n\f\r");

    /// <summary>What a meta color-scheme contributes: nothing, or the scheme its content resolves to
    /// (<see cref="ResolvesToDark"/>); an invalid content is ignored by a browser too.</summary>
    internal enum Scheme { None, Invalid, Light, Dark }

    /// <summary>Validates the attributes of one meta start tag; throws FPDF1103 for what is not supported,
    /// and reports the color-scheme the tag declares.</summary>
    internal static Scheme Validate(HtmlToken token)
    {
        var attributes = token.Attributes!;
        attributes.TryGetValue("name", out var name);
        attributes.TryGetValue("content", out var content);
        // A declared encoding the reader decodes (UTF-8, UTF-16, windows-1252 and their labels) changes nothing here.
        if (attributes.TryGetValue("charset", out var charset)) HtmlEncoding.RequireLabel(charset, token.Offset);
        // The name matches ASCII case-insensitively and is not trimmed: Chrome ignores " color-scheme".
        var scheme = name is not null && name.Equals("color-scheme", StringComparison.OrdinalIgnoreCase) && content is not null
            ? ParseScheme(content) : Scheme.None;
        if (!attributes.TryGetValue("http-equiv", out var equiv)) return scheme;
        equiv = equiv.Trim();
        if (equiv.Equals("refresh", StringComparison.OrdinalIgnoreCase))
        {
            if (content is not null && RefreshDelay(content) == 0)
                throw Unsupported("meta http-equiv=refresh with a zero delay navigates away before the page is printed and is not supported.", token);
        }
        else if (equiv.Equals("content-security-policy", StringComparison.OrdinalIgnoreCase)
            || equiv.Equals("content-security-policy-report-only", StringComparison.OrdinalIgnoreCase))
        {
            // The report-only policy blocks nothing; the enforced one blocks only what its directives govern.
            if (equiv.Length == "content-security-policy".Length && content is not null
                && RenderDirective(content) is { } directive)
                throw Unsupported($"meta http-equiv=Content-Security-Policy with '{directive}' can block the page's own styles, images, fonts or base URL and is not supported.", token);
        }
        else if (equiv.Equals("content-type", StringComparison.OrdinalIgnoreCase))
        {
            // content-type only restates the encoding, which must be one the reader decodes.
            if (content is not null && CharsetOf(content) is { } declared) HtmlEncoding.RequireLabel(declared, token.Offset);
        }
        // X-UA-Compatible picks a legacy Internet Explorer mode Chrome ignores. Any other pragma
        // (content-language, default-style, set-cookie) changes the language, styles or loading.
        else if (!equiv.Equals("x-ua-compatible", StringComparison.OrdinalIgnoreCase))
            throw Unsupported($"meta http-equiv '{equiv}' is not supported; only content-type, X-UA-Compatible and Content-Security-Policy-Report-Only are.", token);
        return scheme;
    }

    private static FactsPdfException Unsupported(string message, HtmlToken token) => new("FPDF1103", message, token.Offset);

    // The delay in seconds of a refresh content value (HTML's shared declarative refresh steps: leading
    // ASCII digits, or zero when the value starts with a full stop), or null when a browser ignores it.
    internal static long? RefreshDelay(string content)
    {
        var rest = content.AsSpan().TrimStart(" \t\n\f\r");
        var digits = 0;
        while (digits < rest.Length && char.IsAsciiDigit(rest[digits])) digits++;
        if (digits == 0) return !rest.IsEmpty && rest[0] == '.' ? 0 : null;
        var delay = 0L;
        foreach (var digit in rest[..digits]) delay = Math.Min(delay * 10 + (digit - '0'), int.MaxValue);
        return delay;
    }

    // The first directive of an enforced Content-Security-Policy that can change a static render: the
    // policy for styles, images and fonts (and default-src, their fallback) or base-uri, which decides
    // whether a base element resolves the page's URLs. Script, frame, connection, media, object, form,
    // worker, manifest, reporting and upgrade directives (and unknown names, which a browser ignores)
    // govern nothing a static render loads. Null when no directive matters.
    internal static string? RenderDirective(string content)
    {
        foreach (var directive in content.Split(';'))
        {
            var text = directive.AsSpan().Trim(" \t\n\f\r");
            if (text.IsEmpty) continue;
            var end = text.IndexOfAny(AsciiWhitespace);
            var name = (end < 0 ? text : text[..end]).ToString().ToLowerInvariant();
            if (name is "default-src" or "style-src" or "style-src-elem" or "style-src-attr" or "img-src" or "font-src"
                or "base-uri")
                return name;
        }
        return null;
    }

    // The charset a content-type value declares ("text/html; charset=x"), or null without one.
    private static string? CharsetOf(string content)
    {
        var at = content.IndexOf("charset", StringComparison.OrdinalIgnoreCase);
        if (at < 0) return null;
        var rest = content.AsSpan(at + "charset".Length).TrimStart(" \t\n\f\r");
        if (rest.IsEmpty || rest[0] != '=') return null;
        rest = rest[1..].TrimStart(" \t\n\f\r");
        if (!rest.IsEmpty && rest[0] is '"' or '\'')
        {
            var quote = rest[0]; rest = rest[1..];
            var end = rest.IndexOf(quote);
            return end < 0 ? null : rest[..end].ToString();
        }
        var stop = rest.IndexOfAny(CharsetEnd);
        return (stop < 0 ? rest : rest[..stop]).ToString();
    }

    /// <summary>
    /// Whether a color-scheme content value makes a browser print on a dark canvas. The value is the
    /// CSS property grammar, <c>normal | [ light | dark | &lt;custom-ident&gt; ]+ &amp;&amp; only?</c>, and
    /// an invalid value is ignored. Printing prefers light, so a list that also names light stays
    /// light; only a list that names dark and not light is dark.
    /// </summary>
    internal static bool ResolvesToDark(string content) => ParseScheme(content) == Scheme.Dark;

    /// <summary>The scheme a color-scheme value resolves to in print, or <see cref="Scheme.Invalid"/>.</summary>
    internal static Scheme ParseScheme(string content)
    {
        var words = new List<string>();
        var rest = content.AsSpan();
        while (true)
        {
            rest = TrimLeading(rest);
            if (rest.IsEmpty) break;
            var end = 0;
            while (end < rest.Length && !IsSeparator(rest[end])) end++;
            if (end == 0) return Scheme.Invalid; // a comma, bang or other non-identifier token invalidates the value
            words.Add(rest[..end].ToString().ToLowerInvariant());
            rest = rest[end..];
        }
        if (words.Count == 1 && words[0] == "normal") return Scheme.Light;
        var onlyAt = -1; var dark = false; var light = false; var names = 0;
        for (var i = 0; i < words.Count; i++)
        {
            var word = words[i];
            if (word == "only")
            {
                if (onlyAt >= 0 || i != 0 && i != words.Count - 1) return Scheme.Invalid;
                onlyAt = i;
                continue;
            }
            if (word is "normal" or "inherit" or "initial" or "unset" or "revert" or "revert-layer" or "default") return Scheme.Invalid;
            if (word == "dark") dark = true;
            else if (word == "light") light = true;
            else if (!ValidIdentifier(word)) return Scheme.Invalid;
            names++;
        }
        return names == 0 ? Scheme.Invalid : dark && !light ? Scheme.Dark : Scheme.Light;
    }

    // Skips white space and CSS comments.
    private static ReadOnlySpan<char> TrimLeading(ReadOnlySpan<char> text)
    {
        while (true)
        {
            text = text.TrimStart(" \t\n\f\r");
            if (!text.StartsWith("/*", StringComparison.Ordinal)) return text;
            var end = text[2..].IndexOf("*/", StringComparison.Ordinal);
            if (end < 0) return ReadOnlySpan<char>.Empty;
            text = text[(end + 4)..];
        }
    }

    private static bool IsSeparator(char ch) => ch is ' ' or '\t' or '\n' or '\f' or '\r' or '/' or ',' or '!' or ';' or '(' or ')' or '"' or '\'';

    private static bool ValidIdentifier(string word)
    {
        if (word.Length == 0 || char.IsAsciiDigit(word[0])) return false;
        if (word[0] == '-' && (word.Length == 1 || char.IsAsciiDigit(word[1]))) return false;
        foreach (var ch in word)
            if (!(char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' || ch >= '\u0080')) return false;
        return true;
    }
}
