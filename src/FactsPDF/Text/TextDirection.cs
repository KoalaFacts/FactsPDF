namespace FactsPDF;

/// <summary>
/// The bits of <see cref="TextStyle.Direction"/>. <c>text-align</c> inherits as its computed keyword, so
/// <c>start</c> and <c>end</c> change sides where a descendant changes <c>direction</c>:
/// <see cref="TextStyle.Alignment"/> holds the side they resolve to on each element.
/// </summary>
internal static class TextDirection
{
    /// <summary>direction:rtl.</summary>
    internal const byte RightToLeft = 1;
    /// <summary>text-align computes to a physical side, center or justify.</summary>
    internal const byte PhysicalAlign = 2;
    /// <summary>text-align computes to end; without this bit and <see cref="PhysicalAlign"/> it is start.</summary>
    internal const byte EndAlign = 4;
    internal const byte AlignMask = PhysicalAlign | EndAlign;

    /// <summary>The alignment bits of a text-align keyword.</summary>
    internal static byte Align(string value) => value switch { "start" => 0, "end" => EndAlign, _ => PhysicalAlign };

    /// <summary>The style with start and end resolved for its own direction; the style itself where nothing changes.</summary>
    internal static TextStyle Resolve(TextStyle style, TextStyle parent)
    {
        if (style.Direction == 0 && !parent.RightToLeft || (style.Direction & PhysicalAlign) != 0) return style;
        var side = style.RightToLeft != ((style.Direction & EndAlign) != 0) ? TextAlignment.Right : TextAlignment.Left;
        return style.Alignment == side ? style : style with { Alignment = side };
    }
}
