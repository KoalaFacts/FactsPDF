using FactsPDF.CssSyntax;

namespace FactsPDF;

/// <summary>
/// The user-agent stylesheet: the subset of Chrome's html.css (the HTML Standard's rendering
/// section) for the elements FactsPDF supports. It is parsed and compiled once, with the engine's own
/// CSS parser, on first use, and is the lowest origin of the cascade: every author rule, style
/// attribute and presentational hint wins over it, and a <c>revert</c> that wins computes the
/// property as this sheet declares it (see <see cref="CssStylesheets"/>).
/// </summary>
/// <remarks>
/// Not in the sheet, because the document model gives it to every element by construction: the
/// <c>display</c> of each element (blocks, list items, table parts, inline text), the centring of
/// <c>th</c> and <c>caption</c> (the user-agent <c>-internal-center</c>, which defers to an inherited
/// alignment, see <see cref="HtmlDocumentReader"/>), <c>quotes</c> on <c>q</c> and the metadata
/// elements <c>head</c>, <c>title</c>, <c>script</c> and <c>template</c> that render nothing.
/// </remarks>
internal static class UserAgentStyleSheet
{
    internal sealed record Rule(CssSelector Selector, CssDeclaration[] Declarations);

    private const string Source = """
        body{margin:8px}
        p,pre,dl,listing,plaintext,xmp{margin-top:1em;margin-bottom:1em}
        pre,listing,plaintext,xmp{white-space:pre}
        pre,code,kbd,samp,tt,listing,plaintext,xmp{font-family:monospace}
        h1{font-size:2em;font-weight:bold;margin-top:.67em;margin-bottom:.67em}
        h2{font-size:1.5em;font-weight:bold;margin-top:.83em;margin-bottom:.83em}
        h3{font-size:1.17em;font-weight:bold;margin-top:1em;margin-bottom:1em}
        h4{font-weight:bold;margin-top:1.33em;margin-bottom:1.33em}
        h5{font-size:.83em;font-weight:bold;margin-top:1.67em;margin-bottom:1.67em}
        h6{font-size:.67em;font-weight:bold;margin-top:2.33em;margin-bottom:2.33em}
        blockquote,figure{margin:1em 40px}
        dd{margin-left:40px}
        address,i,cite,em,var,dfn{font-style:italic}
        b,strong,th{font-weight:bold}
        small{font-size:smaller}
        sub{vertical-align:sub;font-size:smaller}
        sup{vertical-align:super;font-size:smaller}
        mark{background-color:yellow;color:black}
        big{font-size:larger}
        u,ins{text-decoration:underline}
        s,del,strike{text-decoration:line-through}
        a[href]{color:#0000ee;text-decoration:underline}
        abbr[title]{text-decoration-line:underline;text-decoration-style:dotted}
        ul,menu,dir{list-style-type:disc}
        ol{list-style-type:decimal}
        ul,ol,menu,dir{margin-top:1em;margin-bottom:1em;padding-left:40px}
        ul ul,ol ul,menu ul,ul menu,ol menu,menu menu{list-style-type:circle}
        ul ul ul,ol ul ul,menu ul ul,ul ol ul,ol ol ul,menu ol ul,ul menu ul,ol menu ul,menu menu ul,ul ul menu,ol ul menu,menu ul menu,ul ol menu,ol ol menu,menu ol menu,ul menu menu,ol menu menu,menu menu menu{list-style-type:square}
        ul ul,ul ol,ul menu,ol ul,ol ol,ol menu,menu ul,menu ol,menu menu{margin-top:0;margin-bottom:0}
        hr{color:gray;overflow:hidden;margin-top:.5em;margin-bottom:.5em;margin-left:auto;margin-right:auto;border:1px solid;border-color:#9a9a9a #eee #eee #9a9a9a}
        fieldset{margin-left:2px;margin-right:2px;padding:.35em .75em .625em;border:2px solid #f0f0f0}
        iframe{border:2px solid;border-color:#9a9a9a #eee #eee #9a9a9a}
        table{border-collapse:separate;border-spacing:2px;box-sizing:border-box;text-indent:initial}
        input,button,select,textarea{color:#000;font-family:sans-serif;font-size:13.3333px;font-weight:normal;font-style:normal;line-height:normal;letter-spacing:normal;word-spacing:normal;text-transform:none;text-indent:0}
        textarea{font-family:monospace}
        meter,progress{vertical-align:-.2em}
        td,th{padding:1px}
        tr,td,th{vertical-align:inherit}
        thead,tbody,tfoot{vertical-align:middle}
        center{text-align:-webkit-center}
        legend{padding-left:2px;padding-right:2px}
        """;

    // The rules by the type their selector ends in. Built once by the first conversion that needs it;
    // the compiled rules are immutable and shared by every conversion and thread.
    private static readonly Lazy<Compiled> compiled = new(() => Compile(Source), LazyThreadSafetyMode.ExecutionAndPublication);

    // On the dark scheme (a color-scheme that resolves to dark) the one colour the sheet gives is LinkText,
    // #9e9eff; the root text colour and the canvas are CanvasText and Canvas, set where the root is computed.
    private static readonly Lazy<Compiled> compiledDark = new(
        () => Compile(Source.Replace("a[href]{color:#0000ee", "a[href]{color:#9e9eff", StringComparison.Ordinal)), LazyThreadSafetyMode.ExecutionAndPublication);

    // Chrome's quirks-mode sheet: without a doctype a table does not take its text style from outside
    // (the font size, weight, style and variant, line height, white space and alignment start over).
    private const string QuirksSource = Source
        + "table{font-size:medium;font-weight:normal;font-style:normal;font-variant:normal;line-height:normal;white-space:normal;text-align:start}";

    private static readonly Lazy<Compiled> compiledQuirks = new(() => Compile(QuirksSource), LazyThreadSafetyMode.ExecutionAndPublication);

    private static readonly Lazy<Compiled> compiledQuirksDark = new(
        () => Compile(QuirksSource.Replace("a[href]{color:#0000ee", "a[href]{color:#9e9eff", StringComparison.Ordinal)), LazyThreadSafetyMode.ExecutionAndPublication);

    private sealed record Compiled(Dictionary<string, Rule[]> Rules, CssProperty[] Properties, Dictionary<CssProperty, int> Slots);

    /// <summary>The properties the sheet declares in either mode (the quirks sheet holds every rule), so a conversion keeps one slot for each rather than one per property.</summary>
    internal static CssProperty[] Properties => compiledQuirks.Value.Properties;

    /// <summary>The index of a declared property in <see cref="Properties"/>.</summary>
    internal static int Slot(CssProperty property) => compiledQuirks.Value.Slots[property];

    /// <summary>The options a conversion's user-agent matching budget is built from: it never fails.</summary>
    internal static readonly PdfOptions Unlimited = new()
    {
        MaxCssSelectors = int.MaxValue,
        MaxCssDeclarations = int.MaxValue,
        MaxCssMatchOperations = int.MaxValue,
    };

    /// <summary>The rules whose selector ends in <paramref name="element"/>, in source order, or null.</summary>
    internal static Rule[]? For(string element, bool dark = false, bool quirks = false) =>
        (quirks ? dark ? compiledQuirksDark : compiledQuirks : dark ? compiledDark : compiled).Value.Rules.GetValueOrDefault(element);

    private static Compiled Compile(string source)
    {
        var budget = new CssBudget(Unlimited, default);
        var limits = new CssSyntaxLimits();
        var result = CssSyntaxParser.ParseStylesheet(CssSourceText.Create(source, 0, limits, null), limits);
        if (result.Diagnostics.Count > 0)
            throw new InvalidOperationException("The user-agent stylesheet is malformed: " + result.Diagnostics[0].Message);
        var byType = new Dictionary<string, List<Rule>>(StringComparer.Ordinal);
        foreach (var node in result.Rules)
        {
            var qualified = (CssQualifiedRuleNode)node;
            var selectors = CssSyntaxAdapter.CompileSelectors(qualified.Prelude, budget, node.Span.Start);
            var declarations = CssSyntaxAdapter.CompileKnownDeclarations(
                [.. qualified.Contents.OfType<CssDeclarationNode>()], budget, hostSelectors: selectors);
            foreach (var selector in selectors)
            {
                var type = selector.Rightmost.Type
                    ?? throw new InvalidOperationException("Every user-agent rule selects a type.");
                if (!byType.TryGetValue(type, out var list)) byType.Add(type, list = []);
                list.Add(new Rule(selector, declarations));
            }
        }
        var properties = byType.Values.SelectMany(list => list).SelectMany(rule => rule.Declarations)
            .Select(declaration => declaration.Property).Distinct().Order().ToArray();
        return new(byType.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray(), StringComparer.Ordinal), properties,
            properties.Select((property, index) => (property, index)).ToDictionary(pair => pair.property, pair => pair.index));
    }
}
