namespace FactsPDF;

internal sealed class JpegHuffmanTable
{
    private readonly int[] minimum = new int[17], maximum = new int[17], first = new int[17];
    private readonly byte[] values;

    internal JpegHuffmanTable(ReadOnlySpan<byte> lengths, ReadOnlySpan<byte> symbols, int kind, bool progressive)
    {
        var code = 0; var index = 0;
        for (var length = 1; length <= 16; length++)
        {
            var count = lengths[length - 1];
            JpegErrors.Need(code + count <= 1 << length, "Oversubscribed JPEG Huffman prefix tree.");
            JpegErrors.Need(count == 0 || code + count - 1 < (1 << length) - 1, "JPEG Huffman codes cannot be all ones.");
            minimum[length] = code; maximum[length] = count == 0 ? -1 : code + count - 1; first[length] = index;
            index += count; code = (code + count) << 1;
        }
        JpegErrors.Need(index > 0 && index == symbols.Length, "Invalid JPEG Huffman symbol count.");
        // A progressive AC table also codes runs of blocks that end early, as a zero category with any run.
        foreach (var value in symbols)
            JpegErrors.Need(kind == 0 ? value <= 11 : value is 0 or 0xf0 || (value & 15) <= 10 && (progressive || (value & 15) != 0),
                "Invalid JPEG coefficient category.");
        values = symbols.ToArray();
    }

    internal int Decode(ref JpegEntropyReader reader)
    {
        var code = 0;
        for (var length = 1; length <= 16; length++)
        {
            code = (code << 1) | reader.Bit();
            if (code >= minimum[length] && code <= maximum[length])
                return values[first[length] + code - minimum[length]];
        }
        throw JpegErrors.Invalid("Invalid JPEG entropy Huffman code.");
    }
}

internal ref struct JpegEntropyReader
{
    private readonly ReadOnlySpan<byte> data;
    private readonly CancellationToken cancellation;
    private readonly Action<int>? onBlockCheckpoint;
    private int position, current, remaining;

    internal JpegEntropyReader(ReadOnlySpan<byte> bytes, CancellationToken token,
        Action<int>? onBlockCheckpoint = null)
    {
        data = bytes; cancellation = token; this.onBlockCheckpoint = onBlockCheckpoint;
        position = current = remaining = 0;
    }

    internal void Validate(int mcuCount, JpegComponent[] components, JpegHuffmanTable[] dc,
        JpegHuffmanTable[] ac, int restartInterval)
    {
        cancellation.ThrowIfCancellationRequested();
        var blocks = 0; var restart = 0;
        for (var mcu = 0; mcu < mcuCount; mcu++)
        {
            for (var component = 0; component < components.Length; component++)
                for (var block = 0; block < components[component].Blocks; block++)
                {
                    if ((blocks++ & 255) == 0)
                    {
                        onBlockCheckpoint?.Invoke(blocks);
                        cancellation.ThrowIfCancellationRequested();
                    }
                    Skip(dc[component].Decode(ref this));
                    var coefficient = 1;
                    while (coefficient < 64)
                    {
                        var symbol = ac[component].Decode(ref this);
                        if (symbol == 0) break;
                        if (symbol == 0xf0)
                        {
                            coefficient += 16;
                            JpegErrors.Need(coefficient <= 64, "JPEG zero run exceeds block coefficients.");
                            continue;
                        }
                        coefficient += symbol >> 4;
                        JpegErrors.Need(coefficient < 64, "JPEG coefficient run exceeds block boundary.");
                        Skip(symbol & 15); coefficient++;
                    }
                }
            if (restartInterval != 0 && (mcu + 1) % restartInterval == 0 && mcu + 1 < mcuCount)
            { ExpectMarker(0xd0 + restart); restart = (restart + 1) & 7; }
        }
        ExpectMarker(0xd9);
        JpegErrors.Need(position == data.Length, "Trailing data after JPEG EOI is unsupported.");
    }

    /// <summary>Reads one progressive scan and returns the bytes it takes, up to the next marker.</summary>
    internal int Validate(JpegFrame frame, in JpegScan scan, JpegProgression progression)
    {
        cancellation.ThrowIfCancellationRequested();
        // A scan of one component holds only the blocks the image covers, without the padding of whole MCUs.
        var single = scan.Components.Length == 1;
        var only = frame.Components[scan.Components[0]];
        var largest = frame.Components[0];
        var across = single ? Covered(frame.Width, only.Horizontal, largest.Horizontal) : frame.McusAcross;
        var units = single ? across * Covered(frame.Height, only.Vertical, largest.Vertical) : frame.McuCount;
        var blocks = 0; var restart = 0; var ending = 0;
        for (var unit = 0; unit < units; unit++)
        {
            for (var i = 0; i < scan.Components.Length; i++)
            {
                var nonzero = progression.Nonzero(scan.Components[i]);
                for (var block = single ? 1 : frame.Components[scan.Components[i]].Blocks; block > 0; block--)
                {
                    if ((blocks++ & 255) == 0)
                    {
                        onBlockCheckpoint?.Invoke(blocks);
                        cancellation.ThrowIfCancellationRequested();
                    }
                    if (scan.First == 0)
                    {
                        if (scan.Refines) Bit(); else Skip(scan.Dc[i]!.Decode(ref this));
                        continue;
                    }
                    ref var coded = ref nonzero[unit / across * (frame.McusAcross * only.Horizontal) + unit % across];
                    if (scan.Refines) Refine(scan, ref coded, ref ending); else Coefficients(scan, ref coded, ref ending);
                }
            }
            if (scan.RestartInterval != 0 && (unit + 1) % scan.RestartInterval == 0 && unit + 1 < units)
            {
                JpegErrors.Need(ending == 0, "A JPEG end-of-band run crosses a restart marker.");
                ExpectMarker(0xd0 + restart); restart = (restart + 1) & 7;
            }
        }
        JpegErrors.Need(ending == 0, "A JPEG end-of-band run exceeds its scan.");
        Align();
        return position;
    }

    private static int Covered(int pixels, int sampling, int largest)
        => (int)(((long)pixels * sampling + 8L * largest - 1) / (8L * largest));

    // The first scan of a band: each code is a run of zeros and a new coefficient, or the end of the band here and
    // in the blocks that follow.
    private void Coefficients(in JpegScan scan, ref ulong coded, ref int ending)
    {
        if (ending > 0) { ending--; return; }
        for (var k = scan.First; k <= scan.Last; k++)
        {
            var symbol = scan.Ac!.Decode(ref this);
            var run = symbol >> 4; var size = symbol & 15;
            if (size == 0 && run < 15) { ending = (1 << run) + Bits(run) - 1; return; }
            k += run;
            JpegErrors.Need(k <= scan.Last, "JPEG coefficient run exceeds its band.");
            if (size == 0) continue;
            Skip(size);
            coded |= 1UL << k;
        }
    }

    // A later scan of a band: one correction bit for each coefficient that is already nonzero, between the codes of
    // those that become nonzero now.
    private void Refine(in JpegScan scan, ref ulong coded, ref int ending)
    {
        var k = scan.First;
        while (ending == 0 && k <= scan.Last)
        {
            var symbol = scan.Ac!.Decode(ref this);
            var run = symbol >> 4; var size = symbol & 15;
            if (size == 0 && run < 15) { ending = (1 << run) + Bits(run); break; }
            JpegErrors.Need(size <= 1, "Invalid JPEG refinement coefficient.");
            Skip(size);
            for (; k <= scan.Last; k++)
                if ((coded & 1UL << k) != 0) Bit();
                else if (run-- == 0) break;
            JpegErrors.Need(k <= scan.Last, "JPEG coefficient run exceeds its band.");
            if (size == 1) coded |= 1UL << k;
            k++;
        }
        if (ending == 0) return;
        for (; k <= scan.Last; k++)
            if ((coded & 1UL << k) != 0) Bit();
        ending--;
    }

    private int Bits(int count)
    {
        var value = 0;
        for (var i = 0; i < count; i++) value = (value << 1) | Bit();
        return value;
    }

    private int Byte()
    {
        if ((position & 8191) == 0) cancellation.ThrowIfCancellationRequested();
        if (position == data.Length) throw JpegErrors.Invalid("Truncated JPEG entropy or marker.");
        return data[position++];
    }

    internal int Bit()
    {
        if (remaining == 0)
        {
            current = Byte();
            if (current == 255) JpegErrors.Need(Byte() == 0, "Unexpected marker or missing JPEG byte stuffing.");
            remaining = 8;
        }
        return (current >> --remaining) & 1;
    }

    private void Skip(int bits) { for (var i = 0; i < bits; i++) Bit(); }

    private void Align()
    {
        var mask = (1 << remaining) - 1;
        JpegErrors.Need((current & mask) == mask, "JPEG entropy padding bits must be ones."); remaining = 0;
    }

    private void ExpectMarker(int expected)
    {
        Align();
        JpegErrors.Need(Byte() == 255, "Extra or incomplete JPEG entropy data.");
        int marker; do { marker = Byte(); } while (marker == 255);
        JpegErrors.Need(marker == expected, "Missing, premature or out-of-order JPEG restart/EOI marker.");
    }
}
