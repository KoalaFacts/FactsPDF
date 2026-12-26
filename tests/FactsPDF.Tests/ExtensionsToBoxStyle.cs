namespace FactsPDF.Tests;

internal static class ExtensionsToBoxStyle
{
    /// <summary>The horizontal corner radii of a box whose border-radius holds no percentage.</summary>
    internal static (double TopLeft, double TopRight, double BottomRight, double BottomLeft) CornerPoints(this BoxStyle style)
    {
        var radii = style.Corners?.Resolve(0, 0) ?? default;
        return (radii.TopLeftX, radii.TopRightX, radii.BottomRightX, radii.BottomLeftX);
    }
}
