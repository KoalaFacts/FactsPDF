namespace FactsPDF;

/// <summary>
/// The element states selectors read that the document itself decides: its language, whether it is a link,
/// whether it is editable, open details (<c>:open</c>), and the form-control states its markup sets (checked, disabled, a shown
/// placeholder). A printed page has no user-action or focus state, so the pseudo-classes for those never
/// match (see <see cref="CssPseudoKind.Never"/>). The form states that depend on other controls or on
/// validation (:required and :optional on an input, :valid and :invalid, :default on a submit button,
/// :indeterminate on a radio button) fail with FPDF1203 when they are asked of an element they could match,
/// and match nothing elsewhere. :in-range and :out-of-range only apply to the number, range and date input
/// types, which the reader does not accept, so they match nothing.
/// </summary>
internal static class CssElementState
{
    /// <summary>:lang(range): the element's language, from the lang attribute of the nearest ancestor-or-self
    /// that has one, is the range or begins with it followed by a hyphen (ASCII case-insensitively). An empty
    /// lang attribute means no language and matches nothing; so does a document without any lang.</summary>
    internal static bool Language(string range, int node, in CssTree tree)
    {
        for (var current = node; current >= 0; current = tree.Parent(current))
        {
            tree.Budget.Work(tree.Offset);
            if (!tree.Element(current).Attributes.TryGetValue("lang", out var language)) continue;
            if (language.Length == 0) return false;
            if (language.Length < range.Length) return false;
            if (!language.AsSpan(0, range.Length).Equals(range, StringComparison.OrdinalIgnoreCase)) return false;
            return language.Length == range.Length || language[range.Length] == '-';
        }
        return false;
    }

    /// <summary>:link and :any-link: an a or area element with an href attribute, or an svg a with href or xlink:href.
    /// No page was visited, so :visited never matches.</summary>
    internal static bool Link(in CssElement element, int node, in CssTree tree)
    {
        if (!(element.Name is "a" or "area")) return false;
        if (element.Attributes.ContainsKey("href")) return true;
        return element.Attributes.ContainsKey("xlink:href") && CssSelectorMatcher.IsSvg(element, node, tree);
    }

    /// <summary>Whether the element is editable: the nearest ancestor-or-self whose contenteditable attribute is
    /// valid (empty, true, plaintext-only or false) decides; another value inherits.</summary>
    internal static bool Editable(int node, in CssTree tree)
    {
        for (var current = node; current >= 0; current = tree.Parent(current))
        {
            tree.Budget.Work(tree.Offset);
            if (!tree.Element(current).Attributes.TryGetValue("contenteditable", out var value)) continue;
            if (value.Length == 0 || value.Equals("true", StringComparison.OrdinalIgnoreCase)
                || value.Equals("plaintext-only", StringComparison.OrdinalIgnoreCase)) return true;
            if (value.Equals("false", StringComparison.OrdinalIgnoreCase)) return false;
        }
        return false;
    }

    /// <summary>:read-write: a text-like input (text, search, url, tel, email, password, number or a date type, also an
    /// unknown type) or a textarea that is neither readonly nor disabled; any other element when it is editable.
    /// Every other input and every button is :read-only.</summary>
    internal static bool ReadWrite(in CssElement element, int node, in CssTree tree)
    {
        if (element.Name == "input")
            return InputType(element) is "text" or "search" or "url" or "tel" or "email" or "password" or "number" or "date"
                    or "datetime-local" or "month" or "time" or "week"
                && !element.Attributes.ContainsKey("readonly") && !Disabled(element, node, tree);
        if (element.Name == "textarea")
            return !element.Attributes.ContainsKey("readonly") && !Disabled(element, node, tree);
        return Editable(node, tree);
    }

    /// <summary>A form-control state pseudo-class (see <see cref="CssPseudoKind.FormState"/>).</summary>
    internal static bool FormState(string name, in CssElement element, int node, in CssTree tree)
    {
        var tag = element.Name;
        switch (name)
        {
            // A checkbox or radio button's checkedness is its checked attribute (of two checked radio buttons in one
            // group the later wins, which the reader refuses), and an option's selectedness its selected attribute.
            case "checked":
                return tag == "input" && InputType(element) is "checkbox" or "radio" && element.Attributes.ContainsKey("checked")
                    || tag == "option" && element.Attributes.ContainsKey("selected");
            case "enabled": return Disableable(tag) && !Disabled(element, node, tree);
            case "disabled": return Disableable(tag) && Disabled(element, node, tree);
            // A placeholder shows in an empty text-like field whose placeholder has a character other than a line break.
            case "placeholder-shown":
                // A textarea shows its placeholder when it has no text, which is its content rather than an attribute.
                if (tag == "textarea" && element.Attributes.ContainsKey("placeholder"))
                    throw Unsupported(":placeholder-shown on a textarea with a placeholder is not supported.", tree);
                return tag == "input" && InputType(element) is "text" or "search" or "url" or "tel" or "email" or "password" or "number"
                    && element.Attributes.GetValueOrDefault("value") is null or ""
                    && element.Attributes.GetValueOrDefault("placeholder") is { } placeholder
                    && placeholder.AsSpan().IndexOfAnyExcept('\r', '\n') >= 0;
            case "default":
                if (tag == "input" && InputType(element) is "checkbox" or "radio") return element.Attributes.ContainsKey("checked");
                if (tag == "option") return element.Attributes.ContainsKey("selected");
                if (tag == "button" && element.Attributes.GetValueOrDefault("type")?.ToLowerInvariant() is not ("reset" or "button")
                    || tag == "input" && InputType(element) is "submit" or "image")
                    throw Unsupported(":default on a submit button (the default button of its form) is not supported.", tree);
                return false;
            case "required" or "optional":
                if (tag is "input" or "select" or "textarea")
                    throw Unsupported($":{name} on a form control is not supported.", tree);
                return false;
            case "valid" or "invalid":
                if (tag is "input" or "button" or "select" or "textarea" or "fieldset" or "form" or "output" or "object")
                    throw Unsupported($":{name} (constraint validation) is not supported.", tree);
                return false;
            case "indeterminate":
                if (tag == "input" && InputType(element) == "radio" || tag == "progress")
                    throw Unsupported(":indeterminate on a radio button or progress is not supported.", tree);
                return false;
            case "open":
                return tag == "details" && element.Attributes.ContainsKey("open");
            default: throw new InvalidOperationException("Unknown form state.");
        }
    }

    private static FactsPdfException Unsupported(string message, in CssTree tree) => new("FPDF1203", message, tree.Offset);

    // The input's type, lower-cased; a missing, empty or unknown type is text.
    private static string InputType(in CssElement element)
    {
        var type = element.Attributes.GetValueOrDefault("type")?.ToLowerInvariant();
        return type is "hidden" or "search" or "tel" or "url" or "email" or "password" or "date" or "month" or "week" or "time"
            or "datetime-local" or "number" or "range" or "color" or "checkbox" or "radio" or "file" or "submit" or "image"
            or "reset" or "button" ? type : "text";
    }

    private static bool Disableable(string tag) => tag is "input" or "button" or "select" or "textarea" or "fieldset" or "option" or "optgroup";

    // A control is disabled by its own disabled attribute or by an ancestor fieldset's (the exception for the
    // fieldset's first legend does not arise: the reader refuses legend); an option also by its optgroup's.
    private static bool Disabled(in CssElement element, int node, in CssTree tree)
    {
        if (element.Attributes.ContainsKey("disabled")) return true;
        if (element.Name == "optgroup") return false;
        if (element.Name == "option")
        {
            var parent = tree.Parent(node);
            return parent >= 0 && tree.Element(parent) is { Name: "optgroup" } group && group.Attributes.ContainsKey("disabled");
        }
        for (var current = tree.Parent(node); current >= 0; current = tree.Parent(current))
        {
            tree.Budget.Work(tree.Offset);
            var ancestor = tree.Element(current);
            if (ancestor.Name == "fieldset" && ancestor.Attributes.ContainsKey("disabled")) return true;
        }
        return false;
    }
}
