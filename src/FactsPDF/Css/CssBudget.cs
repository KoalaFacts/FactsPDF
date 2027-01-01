namespace FactsPDF;

internal sealed class CssBudget(PdfOptions options, CancellationToken token)
{
    private long characters, selectors, declarations, work;
    private Dictionary<(int Pseudo, int Node), bool>? pseudoResults;
    /// <summary>Answers of pseudo-classes that search the document tree (:has(), "of S"), by pseudo-class and element,
    /// so descendant selectors do not repeat a search for every element below an ancestor.</summary>
    internal Dictionary<(int Pseudo, int Node), bool> PseudoResults => pseudoResults ??= [];
    internal CancellationToken Token => token;
    /// <summary>The non-strict conversion's warnings; null in strict mode, where every rejected construct fails.</summary>
    internal CssWarnings? Warnings => options.CssWarnings;
    internal bool SkipUnsupported => options.SkipUnsupported && options.CssWarnings is not null;
    /// <summary>Whether any compiled declaration is a custom property or holds var().</summary>
    internal bool UsesVariables { get; set; }
    /// <summary>The colour scheme the root element's last <c>color-scheme</c> declaration resolves to in print
    /// (true: dark), or null when none was declared.</summary>
    internal bool? RootDark { get; set; }
    /// <summary>Where the first <c>appearance</c> declaration with <c>base</c> or <c>var()</c> that could reach a form
    /// control was written, or -1. Its other keywords cascade (CssStylesheets.LastAppearance).</summary>
    internal int AppearanceOffset { get; set; } = -1;
    /// <summary>Where the first <c>accent-color</c> declaration other than auto was written, or -1. The property is
    /// otherwise dropped; it recolours a checked checkbox or radio button.</summary>
    internal int AccentColorOffset { get; set; } = -1;
    /// <summary>Whether a stylesheet or style attribute sets a counter property or uses counter() or counters().</summary>
    internal bool UsesCounters { get; set; }
    /// <summary>Whether any compiled declaration is revert-layer, which the cascade resolves against the other declarations offered.</summary>
    internal bool UsesRevertLayer { get; set; }

    // will-change declarations that name a property which makes its box the containing block of the positioned
    // boxes inside it (transform, filter, contain, position and their like), as Chrome does for the hint alone:
    // the selectors of the style rules that hold one, how many style attributes held one, and whether one was
    // read where neither is known, which then counts for every box.
    internal List<CssSelector[]>? WillChangeHosts { get; set; }
    internal int WillChangeInline { get; set; }
    internal bool WillChangeContains { get; set; }
    /// <summary>Custom counter styles declared by @counter-style, mapped to their single symbol and suffix.</summary>
    internal Dictionary<string, string>? CounterStyles { get; set; }
    /// <summary>Registered custom properties (@property) mapped to their initial-value token sequence.</summary>
    internal Dictionary<string, CssVariableValue>? RegisteredInitials { get; set; }
    internal void Characters(int count, int offset)
    { token.ThrowIfCancellationRequested(); characters += count; Check(characters <= options.MaxCssCharacters, "CSS character budget exceeded.", offset); }
    internal void Selector(int offset)
    { token.ThrowIfCancellationRequested(); Check(++selectors <= options.MaxCssSelectors, CssSyntax.CssSyntaxLimits.SelectorBudgetMessage, offset); }
    /// <summary>The selectors still within <see cref="PdfOptions.MaxCssSelectors"/>.</summary>
    internal int SelectorsLeft => (int)Math.Max(0, options.MaxCssSelectors - selectors);
    internal int Declaration(int offset)
    { token.ThrowIfCancellationRequested(); Check(++declarations <= options.MaxCssDeclarations, CssSyntax.CssSyntaxLimits.DeclarationBudgetMessage, offset); return (int)declarations; }
    /// <summary>The declarations still within <see cref="PdfOptions.MaxCssDeclarations"/>.</summary>
    internal int DeclarationsLeft => (int)Math.Max(0, options.MaxCssDeclarations - declarations);
    private HashSet<string>? customProperties;
    /// <summary>Records a custom property name; a name beyond <see cref="PdfOptions.MaxCssCustomProperties"/>
    /// distinct names fails FPDF1205.</summary>
    internal void CustomProperty(string name, int offset)
    {
        customProperties ??= new HashSet<string>(StringComparer.Ordinal);
        if (customProperties.Add(name))
            Check(customProperties.Count <= options.MaxCssCustomProperties, CustomPropertyBudgetMessage, offset);
    }
    internal const string CustomPropertyBudgetMessage = "CSS custom property budget exceeded (MaxCssCustomProperties distinct names).";
    internal void Work(int offset, int count = 1)
    { token.ThrowIfCancellationRequested(); work += count; Check(work <= options.MaxCssMatchOperations, "CSS matching/work budget exceeded.", offset); }
    internal static void Check(bool condition, string message, int offset)
    { if (!condition) throw new FactsPdfException("FPDF1205", message, offset); }
}
