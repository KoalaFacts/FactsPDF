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
    /// <summary>text-align computes to -webkit-left, -webkit-center or -webkit-right, which place block boxes as well as text.</summary>
    internal const byte BlockAlign = 8;
    internal const byte AlignMask = PhysicalAlign | EndAlign | BlockAlign;

    /// <summary>The alignment bits of a text-align keyword.</summary>
    internal static byte Align(string value) => value switch
    {
        "start" => 0, "end" => EndAlign, "-webkit-left" or "-webkit-center" or "-webkit-right" => PhysicalAlign | BlockAlign,
        _ => PhysicalAlign
    };

    /// <summary>The share of the free room that lies at the left of a block box without auto margins inside a block of
    /// this style, or null where text-align leaves blocks alone.</summary>
    internal static double? BlockShare(TextStyle? style) => style is null || (style.Direction & BlockAlign) == 0 ? null
        : style.Alignment switch { TextAlignment.Center => 0.5, TextAlignment.Right => 1, _ => 0 };

    /// <summary>The style with start and end resolved for its own direction; the style itself where nothing changes.</summary>
    internal static TextStyle Resolve(TextStyle style, TextStyle parent)
    {
        if (style.Direction == 0 && !parent.RightToLeft || (style.Direction & PhysicalAlign) != 0) return style;
        var side = style.RightToLeft != ((style.Direction & EndAlign) != 0) ? TextAlignment.Right : TextAlignment.Left;
        return style.Alignment == side ? style : style with { Alignment = side };
    }
}
