namespace FactsPDF;

/// <summary>
/// The targets of in-document links (<c>href="#name"</c>), as Chrome resolves them when it prints:
/// the first element in tree order whose <c>id</c> is the name (<c>getElementById</c>; Blink's
/// <c>Document::FindAnchor</c> would then try <c>a[name]</c>, but the obsolete <c>name</c> attribute on
/// <c>a</c> fails FPDF1103, so no such anchor exists here). A link whose name matches no element writes
/// no annotation, as in Chrome. Layout records where each target's first
/// border box starts; the link annotation then jumps to that point through a named destination
/// (<c>/Dest /name</c> and the catalog's <c>/Dests</c>), which is what Chrome writes.
/// </summary>
internal sealed class LinkTargets
{
    private readonly Dictionary<string, int> names = new(StringComparer.Ordinal);
    private readonly HashSet<int> offsets = [];
    private readonly Dictionary<int, (int Page, double X, double Top)> positions = [];

    /// <summary>Finds the element each requested name targets in the document's tokens and the
    /// elements source collection dropped (script, template and noscript, which are in the DOM but
    /// never get a box), in tree order.</summary>
    internal static LinkTargets Resolve(HashSet<string> requested, List<HtmlToken> tokens,
        IReadOnlyList<(int Token, string Name, HtmlToken Source)>? dropped, CancellationToken cancellation)
    {
        var targets = new LinkTargets();
        var next = 0;
        void Visit(HtmlToken token)
        {
            if (token.Attributes is { } attributes && attributes.TryGetValue("id", out var id) && requested.Contains(id))
                targets.names.TryAdd(id, token.Offset);
        }
        for (var i = 0; i < tokens.Count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            while (dropped is not null && next < dropped.Count && dropped[next].Token <= i) Visit(dropped[next++].Source);
            if (tokens[i].Kind == HtmlTokenKind.Start) Visit(tokens[i]);
        }
        while (dropped is not null && next < dropped.Count) Visit(dropped[next++].Source);
        foreach (var offset in targets.names.Values) targets.offsets.Add(offset);
        return targets;
    }

    /// <summary>The source offset of the element <paramref name="name"/> targets, or false when none has it.</summary>
    internal bool TryTarget(string name, out int offset) => names.TryGetValue(name, out offset);

    /// <summary>Whether the element at <paramref name="offset"/> is the target of a link.</summary>
    internal bool IsTarget(int offset) => offsets.Contains(offset);

    /// <summary>Records the top-left corner of a target's border box (page-local layout points). A later
    /// record replaces an earlier one: a box closes after the generated boxes inside it, which share its offset.</summary>
    internal void Place(int offset, int page, double x, double top) => positions[offset] = (page, x, top);

    /// <summary>Where layout placed the target at <paramref name="offset"/>, or false when it has no recorded box.</summary>
    internal bool TryPosition(int offset, out (int Page, double X, double Top) position) => positions.TryGetValue(offset, out position);

    /// <summary>Forgets every position, before layout runs (again).</summary>
    internal void ClearPositions() => positions.Clear();
}
