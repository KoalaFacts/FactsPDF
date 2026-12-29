namespace FactsPDF;

/// <summary>
/// The scans of a progressive JPEG. Refinement scans can only be read knowing which coefficients are already nonzero,
/// so that one bit is kept for each coefficient; the values themselves are never decoded.
/// </summary>
internal sealed class JpegProgression
{
    private readonly ulong[][] nonzero;
    // The approximation bit each component's coefficients have reached, or -1 before their first scan.
    private readonly int[][] reached;

    internal JpegProgression(JpegFrame frame)
    {
        nonzero = new ulong[frame.Components.Length][];
        reached = new int[frame.Components.Length][];
        for (var i = 0; i < nonzero.Length; i++)
        {
            nonzero[i] = new ulong[checked(frame.McuCount * frame.Components[i].Blocks)];
            reached[i] = new int[64];
            Array.Fill(reached[i], -1);
        }
    }

    internal ulong[] Nonzero(int component) => nonzero[component];

    /// <summary>Checks that a scan continues what the scans before it coded, and records it.</summary>
    internal void Begin(int component, int first, int last, int high, int low)
    {
        JpegErrors.Need(first == 0 || reached[component][0] >= 0, "A progressive JPEG codes AC coefficients before DC.");
        for (var k = first; k <= last; k++)
        {
            JpegErrors.Need(reached[component][k] == (high == 0 ? -1 : high), "Progressive JPEG scans are out of sequence.");
            reached[component][k] = low;
        }
    }

    internal bool HasEveryComponent => Array.TrueForAll(reached, levels => levels[0] >= 0);
}

/// <summary>One scan of a progressive JPEG: its components and tables, coefficient band and approximation bits.</summary>
internal readonly record struct JpegScan(int[] Components, JpegHuffmanTable?[] Dc, JpegHuffmanTable? Ac,
    int First, int Last, bool Refines, int RestartInterval);
