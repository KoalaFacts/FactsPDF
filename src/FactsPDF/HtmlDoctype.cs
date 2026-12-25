namespace FactsPDF;

/// <summary>
/// The document mode a doctype selects (HTML, "The initial insertion mode"). The renderer lays out
/// in no-quirks mode only, so a doctype is accepted when a browser reads it as no-quirks: the HTML5
/// doctype, and a legacy doctype whose identifiers are on neither the quirks nor the limited-quirks
/// list (HTML 4.01 Strict, XHTML 1.0 Strict, XHTML 1.1, and any identifier the lists do not name).
/// </summary>
internal static class HtmlDoctype
{
    private const string Space = " \t\n\f\r";

    /// <summary>Whether the markup declaration between <c>&lt;!</c> and <c>&gt;</c> is a doctype read in no-quirks mode.</summary>
    internal static bool NoQuirks(ReadOnlySpan<char> declaration)
    {
        if (!declaration.StartsWith("doctype", StringComparison.OrdinalIgnoreCase)) return false;
        var rest = declaration[7..].TrimStart(Space);
        var nameEnd = rest.IndexOfAny(Space);
        var name = nameEnd < 0 ? rest : rest[..nameEnd];
        if (!name.Equals("html", StringComparison.OrdinalIgnoreCase)) return false;
        rest = rest[name.Length..].TrimStart(Space);
        if (rest.IsEmpty) return true;
        string? publicId = null, systemId = null;
        if (rest.StartsWith("public", StringComparison.OrdinalIgnoreCase))
        {
            rest = rest[6..].TrimStart(Space);
            if (!Quoted(ref rest, out publicId)) return false;
            rest = rest.TrimStart(Space);
            // Anything but a quoted system identifier here makes the doctype a bogus one (quirks).
            if (!rest.IsEmpty && !Quoted(ref rest, out systemId)) return false;
        }
        else if (rest.StartsWith("system", StringComparison.OrdinalIgnoreCase))
        {
            rest = rest[6..].TrimStart(Space);
            if (!Quoted(ref rest, out systemId)) return false;
        }
        else return false;
        // Text after the system identifier is a parse error that does not change the mode.
        if (systemId is not null && systemId.Equals("http://www.ibm.com/data/dtd/v11/ibmxhtml1-transitional.dtd", StringComparison.OrdinalIgnoreCase))
            return false;
        if (publicId is null) return true;
        var id = publicId.ToLowerInvariant();
        if (id is "-//w3o//dtd w3 html strict 3.0//en//" or "-/w3c/dtd html 4.0 transitional/en" or "html") return false;
        foreach (var prefix in QuirksPrefixes)
            if (id.StartsWith(prefix, StringComparison.Ordinal)) return false;
        // HTML 4.01 Transitional and Frameset: quirks without a system identifier, limited-quirks with one.
        if (id.StartsWith("-//w3c//dtd html 4.01 frameset//", StringComparison.Ordinal)
            || id.StartsWith("-//w3c//dtd html 4.01 transitional//", StringComparison.Ordinal))
            return false;
        // Limited-quirks mode.
        return !id.StartsWith("-//w3c//dtd xhtml 1.0 frameset//", StringComparison.Ordinal)
            && !id.StartsWith("-//w3c//dtd xhtml 1.0 transitional//", StringComparison.Ordinal);
    }

    private static bool Quoted(ref ReadOnlySpan<char> rest, out string? value)
    {
        value = null;
        if (rest.IsEmpty || rest[0] is not ('"' or '\'')) return false;
        var end = rest[1..].IndexOf(rest[0]);
        if (end < 0) return false;
        value = rest.Slice(1, end).ToString();
        rest = rest[(end + 2)..];
        return true;
    }

    // Public identifier prefixes that select quirks mode (HTML, "The initial insertion mode").
    private static readonly string[] QuirksPrefixes =
    [
        "+//silmaril//dtd html pro v0r11 19970101//",
        "-//as//dtd html 3.0 aswedit + extensions//",
        "-//advasoft ltd//dtd html 3.0 aswedit + extensions//",
        "-//ietf//dtd html 2.0 level 1//",
        "-//ietf//dtd html 2.0 level 2//",
        "-//ietf//dtd html 2.0 strict level 1//",
        "-//ietf//dtd html 2.0 strict level 2//",
        "-//ietf//dtd html 2.0 strict//",
        "-//ietf//dtd html 2.0//",
        "-//ietf//dtd html 2.1e//",
        "-//ietf//dtd html 3.0//",
        "-//ietf//dtd html 3.2 final//",
        "-//ietf//dtd html 3.2//",
        "-//ietf//dtd html 3//",
        "-//ietf//dtd html level 0//",
        "-//ietf//dtd html level 1//",
        "-//ietf//dtd html level 2//",
        "-//ietf//dtd html level 3//",
        "-//ietf//dtd html strict level 0//",
        "-//ietf//dtd html strict level 1//",
        "-//ietf//dtd html strict level 2//",
        "-//ietf//dtd html strict level 3//",
        "-//ietf//dtd html strict//",
        "-//ietf//dtd html//",
        "-//metrius//dtd metrius presentational//",
        "-//microsoft//dtd internet explorer 2.0 html strict//",
        "-//microsoft//dtd internet explorer 2.0 html//",
        "-//microsoft//dtd internet explorer 2.0 tables//",
        "-//microsoft//dtd internet explorer 3.0 html strict//",
        "-//microsoft//dtd internet explorer 3.0 html//",
        "-//microsoft//dtd internet explorer 3.0 tables//",
        "-//netscape comm. corp.//dtd html//",
        "-//netscape comm. corp.//dtd strict html//",
        "-//o'reilly and associates//dtd html 2.0//",
        "-//o'reilly and associates//dtd html extended 1.0//",
        "-//o'reilly and associates//dtd html extended relaxed 1.0//",
        "-//sq//dtd html 2.0 hotmetal + extensions//",
        "-//softquad software//dtd hotmetal pro 6.0::19990601::extensions to html 4.0//",
        "-//softquad//dtd hotmetal pro 4.0::19971010::extensions to html 4.0//",
        "-//spyglass//dtd html 2.0 extended//",
        "-//sun microsystems corp.//dtd hotjava html//",
        "-//sun microsystems corp.//dtd hotjava strict html//",
        "-//w3c//dtd html 3 1995-03-24//",
        "-//w3c//dtd html 3.2 draft//",
        "-//w3c//dtd html 3.2 final//",
        "-//w3c//dtd html 3.2//",
        "-//w3c//dtd html 3.2s draft//",
        "-//w3c//dtd html 4.0 frameset//",
        "-//w3c//dtd html 4.0 transitional//",
        "-//w3c//dtd html experimental 19960712//",
        "-//w3c//dtd html experimental 970421//",
        "-//w3c//dtd w3 html//",
        "-//w3o//dtd w3 html 3.0//",
        "-//webtechs//dtd mozilla html 2.0//",
        "-//webtechs//dtd mozilla html//",
    ];
}
