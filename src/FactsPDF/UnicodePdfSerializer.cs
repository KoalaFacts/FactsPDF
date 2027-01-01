using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace FactsPDF;

internal static class UnicodePdfSerializer
{
    private sealed class FontUse(PdfFont font, int index)
    {
        internal PdfFont Font { get; } = font;
        internal int ObjectId => 3 + index * 6;
        internal string Resource => "F" + (index + 1).ToString(CultureInfo.InvariantCulture);
        internal Dictionary<int, ushort> Codes { get; } = [];
        // Code is the CID a character is shown by: a running number for TrueType (CIDToGIDMap maps it to
        // the glyph); for CFF outlines, which have no CIDToGIDMap, the glyph index or, CID-keyed, its CID.
        internal List<(int Scalar, ushort Glyph, double Width, ushort Code)> Characters { get; } = [];
        private HashSet<ushort>? cffCodes;
        internal void Register(int scalar)
        {
            if (Codes.ContainsKey(scalar)) return;
            if (Characters.Count >= 65535) throw new FactsPdfException("FPDF1503", "Too many distinct scalars for a single embedded font resource.");
            var glyph = Font.GlyphFor(scalar);
            if (glyph == 0) throw new FactsPdfException("FPDF1504", "A used character has no glyph in its assigned font.");
            if (Font.Cff is { } cff)
            {
                // Characters that share a glyph share its CID; the first names it in ToUnicode.
                var cid = cff.CodeFor(glyph);
                Codes.Add(scalar, cid);
                if ((cffCodes ??= []).Add(cid)) Characters.Add((scalar, glyph, Font.Width1000(glyph), cid));
                return;
            }
            var code = checked((ushort)(Characters.Count + 1));
            Codes.Add(scalar, code);
            Characters.Add((scalar, glyph, Font.Width1000(glyph), code));
        }

        // Shaped clusters that are not one character drawn with its own glyph: a ligature and the text it joins,
        // or a glyph a substitution chose. Each gets its own code, whose ToUnicode entry is the cluster's text.
        internal Dictionary<ushort, List<(string Text, ushort Code)>>? Clusters { get; private set; }
        internal Dictionary<int, string>? ClusterTexts { get; private set; }

        internal void RegisterCluster(ushort glyph, ReadOnlySpan<char> text, int firstScalar)
        {
            if (glyph == 0) throw new FactsPdfException("FPDF1504", "A used character has no glyph in its assigned font.");
            Clusters ??= [];
            if (!Clusters.TryGetValue(glyph, out var known)) Clusters.Add(glyph, known = []);
            foreach (var (existing, _) in known) if (text.SequenceEqual(existing)) return;
            if (Characters.Count >= 65535) throw new FactsPdfException("FPDF1503", "Too many distinct scalars for a single embedded font resource.");
            var value = text.ToString();
            if (Font.Cff is { } cff)
            {
                // CFF outlines show a glyph by its own code (its index or CID), so every cluster drawn with one
                // glyph shares that code; the first text registered for it names it in ToUnicode.
                var cid = cff.CodeFor(glyph);
                known.Add((value, cid));
                if ((cffCodes ??= []).Add(cid))
                {
                    Characters.Add((firstScalar, glyph, Font.Width1000(glyph), cid));
                    (ClusterTexts ??= []).Add(cid, value);
                }
                return;
            }
            var code = checked((ushort)(Characters.Count + 1));
            known.Add((value, code));
            Characters.Add((firstScalar, glyph, Font.Width1000(glyph), code));
            (ClusterTexts ??= []).Add(code, value);
        }

        internal void RegisterFallback(int scalar)
        {
            if (Codes.ContainsKey(scalar)) return;
            if (Characters.Count >= 65535) throw new FactsPdfException("FPDF1503", "Too many distinct scalars for a single embedded font resource.");
            if (Font.Cff is not null) throw new FactsPdfException("FPDF1504", "A used character has no glyph in its assigned font.");
            var code = checked((ushort)(Characters.Count + 1));
            Codes.Add(scalar, code);
            Characters.Add((scalar, 0, Font.Width1000(0), code));
        }

        internal ushort ClusterCode(ushort glyph, ReadOnlySpan<char> text)
        {
            foreach (var (existing, code) in Clusters![glyph]) if (text.SequenceEqual(existing)) return code;
            throw new InvalidOperationException("An unregistered shaped cluster.");
        }
    }

    // Walks a run's shaped clusters: each glyph that is no ligature tail, with the UTF-16 range of the text it
    // shows. A cluster is plain when it is one character drawn with that character's own glyph.
    private static void RegisterShaped(FontUse use, PlacedText run)
    {
        var shaped = TextShaping.ShapeRun(run.Font!, run.Style, run.Text);
        var offset = 0;
        for (var k = 0; k < shaped.Count;)
        {
            var glyph = shaped[k];
            var end = offset + (glyph.Scalar > 0xFFFF ? 2 : 1);
            var next = k + 1;
            while (next < shaped.Count && shaped[next].LigatureTail) end += shaped[next++].Scalar > 0xFFFF ? 2 : 1;
            if (next == k + 1 && glyph.GlyphId == use.Font.GlyphFor(glyph.Scalar)) use.Register(glyph.Scalar);
            else use.RegisterCluster(glyph.GlyphId, run.Text.AsSpan(offset, end - offset), glyph.Scalar);
            offset = end; k = next;
        }
    }

    // Shows a run's text: a string of codes for an unshaped font (Courier, or a font without layout tables), with
    // the word-spacing adjustment after each space; for a shaped font its clusters, with each glyph's kerning
    // (and word spacing) as a TJ adjustment. PDF positions every glyph by its /W width, so the adjustment is
    // exactly the kerning, in thousandths of the font size and of opposite sign.
    private static void AppendShowText(StringBuilder content, PlacedText run, FontUse? use)
    {
        if (use is null || run.Font?.Layout is null)
        {
            var spaced = run.Style.WordSpacing != 0 && run.Text.Contains(' ');
            content.Append(spaced ? "[<" : "<");
            foreach (var rune in run.Text.EnumerateRunes())
            {
                if (use is null) content.AppendHex(rune.Value, 2);
                else content.AppendHex(use.Codes[rune.Value], 4);
                if (spaced && rune.Value == 32)
                    content.Append("> ").AppendInvariant(-run.Style.WordSpacing * 1000 / run.Style.FontSize, Number).Append(" <");
            }
            content.Append(spaced ? ">] TJ ET\n" : "> Tj ET\n");
            return;
        }
        var shaped = TextShaping.ShapeRun(run.Font!, run.Style, run.Text);
        if (Bidi.IsRightToLeft(run.Text)) { AppendRightToLeft(content, run, use, shaped); return; }
        var spacing = run.Style.WordSpacing != 0 ? -run.Style.WordSpacing * 1000 / run.Style.FontSize : 0;
        var adjusted = false;
        for (var k = 0; k < shaped.Count - 1 && !adjusted; k++)
            adjusted = shaped[k].Kern1000 != 0 || spacing != 0 && shaped[k].Scalar == 32;
        content.Append(adjusted ? "[<" : "<");
        var offset = 0;
        for (var k = 0; k < shaped.Count;)
        {
            var glyph = shaped[k];
            var end = offset + (glyph.Scalar > 0xFFFF ? 2 : 1);
            var next = k + 1;
            while (next < shaped.Count && shaped[next].LigatureTail) end += shaped[next++].Scalar > 0xFFFF ? 2 : 1;
            var code = next == k + 1 && glyph.GlyphId == use.Font.GlyphFor(glyph.Scalar)
                ? use.Codes[glyph.Scalar] : use.ClusterCode(glyph.GlyphId, run.Text.AsSpan(offset, end - offset));
            content.AppendHex(code, 4);
            var adjustment = -glyph.Kern1000 + (glyph.Scalar == 32 ? spacing : 0);
            if (adjusted && adjustment != 0 && next < shaped.Count)
                content.Append("> ").AppendInvariant(adjustment, Number).Append(" <");
            offset = end; k = next;
        }
        content.Append(adjusted ? ">] TJ ET\n" : "> Tj ET\n");
    }

    // Shows a right-to-left run from the left, so its last cluster comes first. Each glyph's kerning and word
    // spacing still follow that glyph's own advance.
    private static void AppendRightToLeft(StringBuilder content, PlacedText run, FontUse use, List<TextLines.Glyph> shaped)
    {
        var spacing = run.Style.WordSpacing != 0 ? -run.Style.WordSpacing * 1000 / run.Style.FontSize : 0;
        content.Append("[<");
        var end = run.Text.Length;
        for (var k = shaped.Count - 1; k >= 0; k--)
        {
            var offset = end;
            var tail = false;
            for (; shaped[k].LigatureTail; k--) { offset -= shaped[k].Scalar > 0xFFFF ? 2 : 1; tail = true; }
            var glyph = shaped[k];
            offset -= glyph.Scalar > 0xFFFF ? 2 : 1;
            content.AppendHex(!tail && glyph.GlyphId == use.Font.GlyphFor(glyph.Scalar)
                ? use.Codes[glyph.Scalar] : use.ClusterCode(glyph.GlyphId, run.Text.AsSpan(offset, end - offset)), 4);
            var adjustment = -glyph.Kern1000 + (glyph.Scalar == 32 ? spacing : 0);
            if (adjustment != 0 && k > 0) content.Append("> ").AppendInvariant(adjustment, Number).Append(" <");
            end = offset;
        }
        content.Append(">] TJ ET\n");
    }

    private static void AppendEmphasis(StringBuilder content, PlacedText run, FontUse? use, ref PdfAlphaStates alpha)
    {
        if (use is null || run.Font is null || run.Style.Emphasis?.Mark is not { Length: > 0 } markText) return;
        var markInk = run.Style.Emphasis?.Color ?? run.Style.Color;
        if (markInk.IsInvisible) return;
        var markRunes = markText.EnumerateRunes();
        if (!markRunes.MoveNext()) return;
        var markScalar = markRunes.Current.Value;
        if (!use.Codes.TryGetValue(markScalar, out var markCode)) return;
        var size = run.Style.FontSize;
        var markSize = size * 0.5;
        var markGlyph = run.Font.GlyphFor(markScalar);
        var markWidth = run.Font.Width1000(markGlyph == 0 ? (ushort)0 : markGlyph) * markSize / 1000;
        var baseline = run.Baseline + size * 0.9375;
        var shaped = TextShaping.ShapeRun(run.Font, run.Style, run.Text);
        var pen = run.X;
        foreach (var glyph in shaped)
        {
            var advance = glyph.Width;
            if (!EmphasisSuppressed(glyph.Scalar) && !glyph.LigatureTail)
            {
                var markX = pen + advance / 2 - markWidth / 2;
                alpha.BeginPaint(content, markInk)
                    .AppendInvariant(markInk.R, Number).Append(' ').AppendInvariant(markInk.G, Number).Append(' ').AppendInvariant(markInk.B, Number)
                    .Append(" rg BT /").Append(use.Resource).Append(' ').AppendInvariant(markSize, Number).Append(" Tf 1 0 0 1 ")
                    .AppendInvariant(markX, Number).Append(' ').AppendInvariant(baseline, Number).Append(" Tm <")
                    .AppendHex(markCode, 4).Append("> Tj ET Q\n");
            }
            pen += advance;
        }
    }

    // Chrome does not place emphasis marks on spaces or punctuation (comma, full stop, brackets, dashes,
    // quotes and connectors). The PDF text still contains the punctuation itself, just no mark above it.
    private static bool EmphasisSuppressed(int scalar)
    {
        if (scalar <= 32) return true;
        if (scalar is 0x00a0 or 0x1680 or 0x202f or 0x205f or 0x3000) return true;
        var category = System.Text.Rune.GetUnicodeCategory(new System.Text.Rune(scalar));
        return category is System.Globalization.UnicodeCategory.SpaceSeparator
            or System.Globalization.UnicodeCategory.LineSeparator
            or System.Globalization.UnicodeCategory.ParagraphSeparator
            or System.Globalization.UnicodeCategory.ConnectorPunctuation
            or System.Globalization.UnicodeCategory.DashPunctuation
            or System.Globalization.UnicodeCategory.OpenPunctuation
            or System.Globalization.UnicodeCategory.ClosePunctuation
            or System.Globalization.UnicodeCategory.InitialQuotePunctuation
            or System.Globalization.UnicodeCategory.FinalQuotePunctuation
            or System.Globalization.UnicodeCategory.OtherPunctuation;
    }

    internal static PdfBuffer Build(List<LayoutPage> pages, PdfOptions o, CancellationToken cancellation)
    {
        var images = new PdfImageWriter(pages, o.MaxOutputBytes, cancellation);
        var hasCourier = false;
        var fonts = new List<FontUse>(); var byFont = new Dictionary<PdfFont, FontUse>();
        foreach (var layoutPage in pages)
            foreach (var run in layoutPage.Runs)
            {
                cancellation.ThrowIfCancellationRequested();
                if (run.Font is null) { hasCourier = true; continue; }
                // A synthetic bold/italic view embeds the program of the font it was made from.
                var font = run.Font.Program;
                if (!byFont.TryGetValue(font, out var use)) { use = new FontUse(font, fonts.Count); fonts.Add(use); byFont.Add(font, use); }
                if (font.Layout is null) foreach (var rune in run.Text.EnumerateRunes()) use.Register(rune.Value);
                else RegisterShaped(use, run);
                if (run.Style.Emphasis is { Mark: { Length: > 0 } emphasisMark } emphasisPaint
                    && !(emphasisPaint.Color ?? run.Style.Color).IsInvisible)
                {
                    var markRunes = emphasisMark.EnumerateRunes();
                    if (markRunes.MoveNext())
                    {
                        var markScalar = markRunes.Current.Value;
                        if (font.GlyphFor(markScalar) == 0) use.RegisterFallback(markScalar);
                        else use.Register(markScalar);
                    }
                }
            }
        var output = new PdfBuffer(o.MaxOutputBytes, cancellation); var offsets = new RentedList<long>(); offsets.Add(0);
        var content = ReusableBuilders.RentContent();
        var page = ReusableBuilders.RentObjects();
        // Tagged PDF: which structure element and marked-content sequence each painted item belongs to.
        var plan = TagPlan.Create(pages, o, hasCourier, cancellation);
        var marks = plan is null ? null : new MarkedContent();
        void Write(string value)
        {
            Span<byte> bytes = stackalloc byte[4096];
            for (var at = 0; at < value.Length;)
            { var length = Math.Min(4096, value.Length - at); Encoding.ASCII.GetBytes(value.AsSpan(at, length), bytes); output.Write(bytes[..length]); at += length; }
        }
        void Begin(int id)
        {
            if (id != offsets.Count) throw new InvalidOperationException("PDF object sequence is inconsistent.");
            offsets.Add(output.Position); Write(id.ToString(CultureInfo.InvariantCulture) + " 0 obj\n");
        }
        void Obj(int id, string value) { Begin(id); Write(value); Write("\nendobj\n"); }
        void StreamObject(int id, ReadOnlySpan<byte> bytes, string extra = "")
        {
            Begin(id); Write("<< /Length " + bytes.Length.ToString(CultureInfo.InvariantCulture) + extra + " >>\nstream\n");
            for (var at = 0; at < bytes.Length; at += Math.Min(16384, bytes.Length - at)) output.Write(bytes.Slice(at, Math.Min(16384, bytes.Length - at)));
            Write("\nendstream\nendobj\n");
        }
        try
        {
            Write("%PDF-1.7\n"); output.Write(new byte[] { 0x25, 0xe2, 0xe3, 0xcf, 0xd3, 0x0a });
            var courierId = 3 + fonts.Count * 6;
            var firstPage = courierId + (hasCourier ? 1 : 0);
            var firstImage = firstPage + 2 * pages.Count;
            images.FirstObject = firstImage;
            var links = new PdfLinkAnnotations(pages, o, firstImage + images.ObjectCount, cancellation, plan);
            // Opacity below 1 and transforms (PdfEffects); created only for pages that use them.
            var effects = pages.Exists(p => p.Effects.Count > 0) ? new PdfEffects(pages, firstImage + images.ObjectCount + links.Count) : null;
            List<int>? pageForms = null;
            if (plan is not null && effects is not null)
                throw new InvalidOperationException("Tagged PDF and paint effects cannot share the structure object range.");
            plan?.Finish(firstImage + images.ObjectCount + links.Count);
            if (plan is null && !links.HasDestinations) Obj(1, "<< /Type /Catalog /Pages 2 0 R >>");
            else
            {
                page.Clear().Append("<< /Type /Catalog /Pages 2 0 R");
                plan?.AppendCatalogEntries(page);
                links.AppendCatalogEntries(page, firstPage);
                Obj(1, page.Append(" >>").ToString());
            }
            page.Clear().Append("<< /Type /Pages /Count ").Append(pages.Count).Append(" /Kids [");
            for (var i = 0; i < pages.Count; i++) (i > 0 ? page.Append(' ') : page).Append(firstPage + 2 * i).Append(" 0 R");
            Begin(2); PdfAscii.Write(output, page.Append("] >>\nendobj\n"), cancellation);
            foreach (var use in fonts)
            {
                cancellation.ThrowIfCancellationRequested(); var id = use.ObjectId; var font = use.Font;
                // CFF outlines are embedded whole (FontFile3, subtype OpenType): there is no CFF subsetter.
                var cff = font.Cff is not null;
                var subset = o.SubsetFonts && font.AllowsSubsetting && !cff
                    ? TrueTypeSubsetter.Create(font, use.Characters.Select(c => c.Scalar).ToArray(),
                        use.Clusters is null ? null : use.Characters.Select(c => c.Glyph).Where(g => g != 0).ToArray(), allowNotdef: true, cancellation: cancellation) : null;
                var name = subset?.PostScriptName ?? font.PostScriptName;
                ReadOnlySpan<byte> embeddedData = subset is null ? font.Data : subset.Bytes.AsSpan();
                // The three font dictionaries are appended into the reused builder: no width string per
                // character, joined width list or interpolated object string (Z2g).
                Begin(id);
                page.Clear().Append("<< /Type /Font /Subtype /Type0 /BaseFont /").Append(name).Append(" /Encoding /Identity-H /DescendantFonts [")
                    .Append(id + 1).Append(" 0 R] /ToUnicode ").Append(id + 4).Append(" 0 R >>\nendobj\n");
                PdfAscii.Write(output, page, cancellation);
                Begin(id + 1);
                page.Clear().Append("<< /Type /Font /Subtype /").Append(cff ? "CIDFontType0" : "CIDFontType2").Append(" /BaseFont /").Append(name)
                    .Append(" /CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> /FontDescriptor ").Append(id + 2).Append(" 0 R");
                if (cff)
                {
                    // One width per CID, in CID order.
                    page.Append(" /DW 1000 /W [");
                    var byCode = use.Characters.OrderBy(c => c.Code).ToArray();
                    for (var i = 0; i < byCode.Length; i++)
                        (i > 0 ? page.Append(' ') : page).Append(byCode[i].Code).Append(" [").AppendInvariant(byCode[i].Width, Number).Append(']');
                    PdfAscii.Write(output, page.Append("] >>\nendobj\n"), cancellation);
                }
                else
                {
                    page.Append(" /CIDToGIDMap ").Append(id + 5).Append(" 0 R /DW 1000 /W [1 [");
                    for (var i = 0; i < use.Characters.Count; i++) (i > 0 ? page.Append(' ') : page).AppendInvariant(use.Characters[i].Width, Number);
                    PdfAscii.Write(output, page.Append("]] >>\nendobj\n"), cancellation);
                }
                Begin(id + 2);
                page.Clear().Append("<< /Type /FontDescriptor /FontName /").Append(name).Append(" /Flags 4 /FontBBox [")
                    .AppendInvariant(font.XMin1000, Number).Append(' ').AppendInvariant(font.YMin1000, Number).Append(' ')
                    .AppendInvariant(font.XMax1000, Number).Append(' ').AppendInvariant(font.YMax1000, Number)
                    .Append("] /ItalicAngle ").AppendInvariant(font.ItalicAngle, Number).Append(" /Ascent ").AppendInvariant(font.Ascent1000, Number)
                    .Append(" /Descent ").AppendInvariant(font.Descent1000, Number).Append(" /CapHeight ").AppendInvariant(font.CapHeight1000, Number)
                    .Append(cff ? " /StemV 80 /FontFile3 " : " /StemV 80 /FontFile2 ").Append(id + 3).Append(" 0 R >>\nendobj\n");
                PdfAscii.Write(output, page, cancellation);
                var length1 = cff ? " /Filter /FlateDecode /Subtype /OpenType"
                    : " /Filter /FlateDecode /Length1 " + embeddedData.Length.ToString(CultureInfo.InvariantCulture);
                if (subset is null)
                {
                    var program = font.CompressedData(cancellation);
                    if (program.Length > o.MaxOutputBytes) throw new FactsPdfException("FPDF1401", "PDF exceeds MaxOutputBytes.");
                    StreamObject(id + 3, program, length1);
                }
                else
                    using (var compressed = new PdfBuffer(o.MaxOutputBytes, cancellation))
                    {
                        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
                            for (var at = 0; at < embeddedData.Length; at += Math.Min(16384, embeddedData.Length - at))
                            { cancellation.ThrowIfCancellationRequested(); zlib.Write(embeddedData.Slice(at, Math.Min(16384, embeddedData.Length - at))); }
                        StreamObject(id + 3, compressed.WrittenSpan, length1);
                    }
                AppendToUnicode(page.Clear(), use);
                Begin(id + 4);
                Write("<< /Length " + PdfAscii.ByteCount(page).ToString(CultureInfo.InvariantCulture) + " >>\nstream\n");
                PdfAscii.Write(output, page, cancellation);
                Write("\nendstream\nendobj\n");
                if (cff)
                {
                    // A CIDFontType0 font takes no CIDToGIDMap; the object keeps the per-font numbering.
                    Obj(id + 5, "<< >>");
                    continue;
                }
                var map = new byte[(use.Characters.Count + 1) * 2];
                for (var i = 0; i < use.Characters.Count; i++)
                {
                    var oldGlyph = use.Characters[i].Glyph;
                    BinaryPrimitives.WriteUInt16BigEndian(map.AsSpan((i + 1) * 2, 2), subset is null ? oldGlyph : subset.GlyphMap[oldGlyph]);
                }
                StreamObject(id + 5, map);
            }
            var resources = string.Join(" ", fonts.Select(f => "/" + f.Resource + " " + f.ObjectId.ToString(CultureInfo.InvariantCulture) + " 0 R"));
            if (hasCourier)
            {
                Obj(courierId, "<< /Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding >>");
                resources += " /F0 " + courierId.ToString(CultureInfo.InvariantCulture) + " 0 R";
            }
            var alpha = new PdfAlphaStates();
            for (var i = 0; i < pages.Count; i++)
            {
                cancellation.ThrowIfCancellationRequested(); content.Clear(); alpha.Clear();
                marks?.Reset();
                if (o.PrintShrink != 1) content.Append("q ").AppendInvariant(1 / o.PrintShrink, "0.#######").Append(" 0 0 ").AppendInvariant(1 / o.PrintShrink, "0.#######").Append(" 0 0 cm\n");
                if (o.CutRight) content.Append("0 0 ").AppendInvariant(o.PageWidth - o.MarginRight, Number).Append(' ').AppendInvariant(o.PageHeight, Number).Append(" re W n\n");
                if (effects is null || pages[i].Effects.Count == 0)
                {
                    if (pages[i].PaintBoxes.Count > 0) marks?.Artifact(content);
                    PdfPaintSerializer.Append(content, pages[i].PaintBoxes, o.PageHeight, o.MaxOutputBytes, cancellation, ref alpha, pages[i].Clips, images, o);
                    var discClipping = pages[i].Clips.Count == 0 ? null : new PdfClipping(pages[i], PdfClipping.Kind.Discs, o.PageHeight);
                    if (plan is null) PdfPaintSerializer.AppendDiscs(content, pages[i].Discs, o.MaxOutputBytes, cancellation, ref alpha, discClipping);
                    else
                    {
                        for (var d = 0; d < pages[i].Discs.Count; d++)
                        {
                            cancellation.ThrowIfCancellationRequested();
                            discClipping?.Enter(content, d);
                            var discMcid = plan.DiscMcid(i, d);
                            if (discMcid >= 0) marks!.Content(content, discMcid, plan.DiscTag(i, d)); else marks!.Artifact(content);
                            PdfPaintSerializer.AppendDisc(content, pages[i].Discs[d], o.MaxOutputBytes, ref alpha);
                        }
                        discClipping?.Finish(content);
                    }
                    images.Append(content, pages[i], o, cancellation, ref alpha, plan, marks, i);
                    // Tc survives BT/ET in PDF text state. Track transitions,
                    // including back to zero, without touching legacy byte output.
                    var previousTracking = 0d;
                    var runClipping = pages[i].Clips.Count == 0 ? null : new PdfClipping(pages[i], PdfClipping.Kind.Runs, o.PageHeight);
                    for (var runIndex = 0; runIndex < pages[i].Runs.Count; runIndex++)
                    {
                        var run = pages[i].Runs[runIndex];
                        runClipping?.Enter(content, runIndex);
            if (run.Style.TextBackground is { IsInvisible: false } runBackground && run.Width > 0)
            {
                if (marks is not null) marks.Artifact(content);
                var (ascent, descent) = PdfPaintSerializer.TextBackgroundExtent(run, o.ChromePlatform);
                var backgroundHeight = ascent - descent;
                if (backgroundHeight > 0)
                    alpha.BeginPaint(content, runBackground).AppendInvariant(runBackground.R, Number).Append(' ')
                        .AppendInvariant(runBackground.G, Number).Append(' ').AppendInvariant(runBackground.B, Number).Append(" rg ")
                        .AppendInvariant(run.X, Number).Append(' ').AppendInvariant(run.Baseline + descent, Number).Append(' ')
                        .AppendInvariant(run.Width, Number).Append(' ').AppendInvariant(backgroundHeight, Number).Append(" re f Q\n");
            }
                        var use = run.Font is null ? null : byFont[run.Font.Program]; var color = run.Style.TextFillColor ?? run.Style.Color;
                        var fakeBold = run.Font?.SyntheticBold == true; var fakeItalic = run.Font?.SyntheticItalic == true;
                        if (color.IsInvisible)
                        {
                            if (marks is not null && PdfPaintSerializer.HasTextDecoration(run)) marks.Artifact(content);
                            PdfPaintSerializer.AppendTextDecoration(content, run, o.ChromePlatform, o.MaxOutputBytes, ref alpha);
                            continue;
                        }
                        if (marks is not null)
                        {
                            var runMcid = plan!.RunMcid(i, runIndex);
                            if (runMcid >= 0) marks.Content(content, runMcid, plan.RunTag(i, runIndex));
                            else marks.Artifact(content, pagination: run.Owner == RunOwner.Artifact);
                        }
                        // A translucent run selects its alpha inside q/Q, which also restores Tc. Chrome's fake bold strokes
                        // the outline as well as filling it (text render mode 2, so the text stays real and searchable),
                        // and q/Q restores the line width and render mode like Tc.
                        var strokeWidth = run.Style.TextStrokeWidth;
                        var strokeInk = run.Style.TextStrokeColor ?? run.Style.Color;
                        var hasStroke = strokeWidth > 0 && !strokeInk.IsInvisible;
                        var translucent = color.A < 1;
                        var wrapped = translucent || fakeBold;
                        var tracked = previousTracking != run.Style.LetterSpacing;
                        if (!wrapped) previousTracking = run.Style.LetterSpacing;
                        if (translucent) alpha.BeginPaint(content, color);
                        else if (fakeBold) content.Append("q\n");
                        content.Append("BT /").Append(use?.Resource ?? "F0").Append(' ').AppendInvariant(o.QuirksMode ? ChromeQuirksFontSize(run.Style.FontSize) : run.Style.FontSize, Number).Append(" Tf ");
                        if (tracked) content.AppendInvariant(run.Style.LetterSpacing, Number).Append(" Tc ");
                        content
                            .AppendInvariant(color.R, Number).Append(' ').AppendInvariant(color.G, Number).Append(' ').AppendInvariant(color.B, Number)
                            .Append(" rg ");
                        if (fakeBold)
                        {
                            content
                                .AppendInvariant(color.R, Number).Append(' ').AppendInvariant(color.G, Number).Append(' ').AppendInvariant(color.B, Number)
                                .Append(" RG ").AppendInvariant(PdfFont.FakeBoldStrokeWidth(run.Style.FontSize), Number).Append(" w 2 Tr ");
                        }
                        // Chrome's fake italic: a quarter horizontal skew in the text matrix; advances are unchanged.
                        content.Append(fakeItalic ? "1 0 0.25 1 " : "1 0 0 1 ")
                            .AppendInvariant(run.X, Number).Append(' ').AppendInvariant(run.Baseline, Number).Append(" Tm ");
                        AppendShowText(content, run, use);
                        if (wrapped) content.Append("Q\n");
                        if (hasStroke)
                        {
                            content.Append("q BT /").Append(use?.Resource ?? "F0").Append(' ').AppendInvariant(o.QuirksMode ? ChromeQuirksFontSize(run.Style.FontSize) : run.Style.FontSize, Number).Append(" Tf ");
                            content.AppendInvariant(run.Style.LetterSpacing, Number).Append(" Tc ");
                            content
                                .AppendInvariant(strokeInk.R, Number).Append(' ').AppendInvariant(strokeInk.G, Number).Append(' ').AppendInvariant(strokeInk.B, Number)
                                .Append(" RG ").AppendInvariant(strokeWidth, Number).Append(" w 4 M 1 Tr ");
                            content.Append(fakeItalic ? "1 0 0.25 1 " : "1 0 0 1 ")
                                .AppendInvariant(run.X, Number).Append(' ').AppendInvariant(run.Baseline, Number).Append(" Tm ");
                            AppendShowText(content, run, use);
                            content.Append("Q\n");
                        }
                        AppendEmphasis(content, run, use, ref alpha);
                        if (marks is not null && PdfPaintSerializer.HasTextDecoration(run)) marks.Artifact(content);
                        PdfPaintSerializer.AppendTextDecoration(content, run, o.ChromePlatform, o.MaxOutputBytes, ref alpha);
                        if (content.Length > o.MaxOutputBytes) throw new FactsPdfException("FPDF1401", "PDF content exceeds MaxOutputBytes.");
                    }
                    runClipping?.Finish(content);
                    images.AppendOutlines(content, pages[i], o, cancellation, ref alpha, marks);
                }
                else
                {
                    (pageForms ??= []).Clear();
                    effects.Append(content, pages[i], i, o, Writer(images, byFont, o, cancellation), ref alpha, pageForms);
                }
                marks?.Close(content);
                var pageId = firstPage + 2 * i;
                if (o.PrintShrink != 1) content.Append("Q\n");
                page.Clear().Append(pageId).Append(" 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 ").AppendInvariant(o.PageWidth / o.PrintShrink, Number).Append(' ')
                    .AppendInvariant(o.PageHeight / o.PrintShrink, Number).Append("] /Resources ");
                var resourcesStart = page.Length;
                page.Append("<< /Font << ").Append(resources).Append(" >>");
                var forms = effects is not null && pages[i].Effects.Count > 0 ? pageForms : null;
                images.AppendResources(page, pages[i], firstImage, o.MaxOutputBytes, cancellation, forms);
                alpha.AppendResources(page);
                page.Append(" >>");
                if (forms is { Count: > 0 }) effects!.SetResources(i, page.ToString(resourcesStart, page.Length - resourcesStart));
                page.Append(" /Contents ").Append(pageId + 1).Append(" 0 R");
                plan?.AppendPageEntries(page, i, links.HasAnnotations(i));
                links.AppendPageEntry(page, i);
                page.Append(" >>\nendobj\n");
                if (pageId != offsets.Count) throw new InvalidOperationException("PDF object sequence is inconsistent.");
                offsets.Add(output.Position);
                PdfAscii.Write(output, page, cancellation);
                if (pageId + 1 != offsets.Count) throw new InvalidOperationException("PDF object sequence is inconsistent.");
                offsets.Add(output.Position);
                PdfAscii.Write(output, page.Clear().Append(pageId + 1).Append(" 0 obj\n<< /Length ").Append(PdfAscii.ByteCount(content)).Append(" >>\nstream\n"), cancellation);
                PdfAscii.Write(output, content, cancellation);
                Write("\nendstream\nendobj\n");
            }
            for (var i = 0; i < images.ObjectCount; i++)
            {
                if (firstImage + i != offsets.Count) throw new InvalidOperationException("PDF object sequence is inconsistent.");
                offsets.Add(output.Position);
                images.WriteObject(output, i, firstImage + i, o.MaxOutputBytes, cancellation);
            }
            for (var i = 0; i < links.Count; i++)
            {
                if (firstImage + images.ObjectCount + i != offsets.Count) throw new InvalidOperationException("PDF object sequence is inconsistent.");
                offsets.Add(output.Position);
                links.AppendObject(page.Clear(), i, firstImage + images.ObjectCount + i);
                PdfAscii.Write(output, page, cancellation);
            }
            if (plan is not null)
            {
                plan.WriteObjects(output, ref offsets, page, firstPage, cancellation);
                output.PdfUa = plan.PdfUa;
            }
            effects?.WriteObjects(output, ref offsets, o, cancellation);
            int? infoId = null;
            var info = PdfDocumentMetadata.BuildInfo(o);
            if (info is not null)
            {
                infoId = offsets.Count;
                Obj(infoId.Value, info);
            }
            var xref = output.Position;
            Write("xref\n0 " + offsets.Count.ToString(CultureInfo.InvariantCulture) + "\n0000000000 65535 f \n");
            PdfAscii.WriteXrefEntries(output, offsets.Span);
            Write(FormattableString.Invariant($"trailer\n<< /Size {offsets.Count} /Root 1 0 R{(infoId is null ? "" : $" /Info {infoId.Value} 0 R")} >>\nstartxref\n{xref}\n%%EOF\n"));
            return output;
        }
        catch { output.Dispose(); throw; }
        finally
        {
            offsets.Release(); plan?.Release();
            ReusableBuilders.ReturnContent(content); ReusableBuilders.ReturnObjects(page);
        }
    }

    // One view of a page (PdfEffects): boxes, list markers, images and runs. Returns the Tc it leaves set.
    private static double Layer(StringBuilder content, LayoutPage view, PdfImageWriter images, Dictionary<PdfFont, FontUse> byFont,
        PdfOptions o, CancellationToken cancellation, ref PdfAlphaStates alpha)
    {
        PdfPaintSerializer.Append(content, view.PaintBoxes, o.PageHeight, o.MaxOutputBytes, cancellation, ref alpha, view.Clips, images,
            view.IsTransformed ? null : o);
        PdfPaintSerializer.AppendDiscs(content, view.Discs, o.MaxOutputBytes, cancellation, ref alpha,
            view.Clips.Count == 0 ? null : new PdfClipping(view, PdfClipping.Kind.Discs, o.PageHeight));
        images.Append(content, view, o, cancellation, ref alpha);
        // Tc survives BT/ET in PDF text state. Track transitions,
        // including back to zero, without touching legacy byte output.
        var previousTracking = 0d;
        var runClipping = view.Clips.Count == 0 ? null : new PdfClipping(view, PdfClipping.Kind.Runs, o.PageHeight);
        var runIndex = 0;
        foreach (var run in view.Runs)
        {
            runClipping?.Enter(content, runIndex++);
            if (run.Style.TextBackground is { IsInvisible: false } runBackground && run.Width > 0)
            {
                var (ascent, descent) = PdfPaintSerializer.TextBackgroundExtent(run, o.ChromePlatform);
                var backgroundHeight = ascent - descent;
                if (backgroundHeight > 0)
                    alpha.BeginPaint(content, runBackground).AppendInvariant(runBackground.R, Number).Append(' ')
                        .AppendInvariant(runBackground.G, Number).Append(' ').AppendInvariant(runBackground.B, Number).Append(" rg ")
                        .AppendInvariant(run.X, Number).Append(' ').AppendInvariant(run.Baseline + descent, Number).Append(' ')
                        .AppendInvariant(run.Width, Number).Append(' ').AppendInvariant(backgroundHeight, Number).Append(" re f Q\n");
            }
            var use = run.Font is null ? null : byFont[run.Font.Program]; var color = run.Style.TextFillColor ?? run.Style.Color;
            var fakeBold = run.Font?.SyntheticBold == true; var fakeItalic = run.Font?.SyntheticItalic == true;
            if (color.IsInvisible)
            {
                PdfPaintSerializer.AppendTextDecoration(content, run, o.ChromePlatform, o.MaxOutputBytes, ref alpha);
                continue;
            }
            // A translucent run selects its alpha inside q/Q, which also restores Tc. Chrome's fake bold strokes
            // the outline as well as filling it (text render mode 2, so the text stays real and searchable),
            // and q/Q restores the line width and render mode like Tc.
            var strokeWidth = run.Style.TextStrokeWidth;
            var strokeInk = run.Style.TextStrokeColor ?? run.Style.Color;
            var hasStroke = strokeWidth > 0 && !strokeInk.IsInvisible;
            var translucent = color.A < 1;
            var wrapped = translucent || fakeBold;
            var tracked = previousTracking != run.Style.LetterSpacing;
            if (!wrapped) previousTracking = run.Style.LetterSpacing;
            if (translucent) alpha.BeginPaint(content, color);
            else if (fakeBold) content.Append("q\n");
            content.Append("BT /").Append(use?.Resource ?? "F0").Append(' ').AppendInvariant(o.QuirksMode ? ChromeQuirksFontSize(run.Style.FontSize) : run.Style.FontSize, Number).Append(" Tf ");
            if (tracked) content.AppendInvariant(run.Style.LetterSpacing, Number).Append(" Tc ");
            content
                .AppendInvariant(color.R, Number).Append(' ').AppendInvariant(color.G, Number).Append(' ').AppendInvariant(color.B, Number)
                .Append(" rg ");
            if (fakeBold)
            {
                content
                    .AppendInvariant(color.R, Number).Append(' ').AppendInvariant(color.G, Number).Append(' ').AppendInvariant(color.B, Number)
                    .Append(" RG ").AppendInvariant(PdfFont.FakeBoldStrokeWidth(run.Style.FontSize), Number).Append(" w 2 Tr ");
            }
            // Chrome's fake italic: a quarter horizontal skew in the text matrix; advances are unchanged.
            content.Append(fakeItalic ? "1 0 0.25 1 " : "1 0 0 1 ")
                .AppendInvariant(run.X, Number).Append(' ').AppendInvariant(run.Baseline, Number).Append(" Tm ");
            AppendShowText(content, run, use);
            if (wrapped) content.Append("Q\n");
            if (hasStroke)
            {
                content.Append("q BT /").Append(use?.Resource ?? "F0").Append(' ').AppendInvariant(o.QuirksMode ? ChromeQuirksFontSize(run.Style.FontSize) : run.Style.FontSize, Number).Append(" Tf ");
                content.AppendInvariant(run.Style.LetterSpacing, Number).Append(" Tc ");
                content
                    .AppendInvariant(strokeInk.R, Number).Append(' ').AppendInvariant(strokeInk.G, Number).Append(' ').AppendInvariant(strokeInk.B, Number)
                    .Append(" RG ").AppendInvariant(strokeWidth, Number).Append(" w 4 M 1 Tr ");
                content.Append(fakeItalic ? "1 0 0.25 1 " : "1 0 0 1 ")
                    .AppendInvariant(run.X, Number).Append(' ').AppendInvariant(run.Baseline, Number).Append(" Tm ");
                AppendShowText(content, run, use);
                content.Append("Q\n");
            }
            AppendEmphasis(content, run, use, ref alpha);
            PdfPaintSerializer.AppendTextDecoration(content, run, o.ChromePlatform, o.MaxOutputBytes, ref alpha);
            if (content.Length > o.MaxOutputBytes) throw new FactsPdfException("FPDF1401", "PDF content exceeds MaxOutputBytes.");
        }
        runClipping?.Finish(content);
        images.AppendOutlines(content, view, o, cancellation, ref alpha);
        return previousTracking;
    }

    private static PdfLayerWriter Writer(PdfImageWriter images, Dictionary<PdfFont, FontUse> byFont, PdfOptions o, CancellationToken cancellation) =>
        (StringBuilder content, LayoutPage view, ref PdfAlphaStates alpha) => Layer(content, view, images, byFont, o, cancellation, ref alpha);

    // Appends the ToUnicode CMap: each code and the UTF-16BE hex of its scalar (a surrogate pair
    // for a supplementary-plane scalar), upper-case as Convert.ToHexString wrote them, with no
    // string per character (Z2g).
    private static void AppendToUnicode(StringBuilder text, FontUse use)
    {
        text.Append("/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n/CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def\n/CMapName /FactsPDF-UCS def\n/CMapType 2 def\n1 begincodespacerange\n<0000> <FFFF>\nendcodespacerange\n");
        Span<char> utf16 = stackalloc char[2];
        for (var start = 0; start < use.Characters.Count; start += 100)
        {
            var count = Math.Min(100, use.Characters.Count - start);
            text.Append(count).Append(" beginbfchar\n");
            for (var i = start; i < start + count; i++)
            {
                text.Append('<').AppendHex(use.Characters[i].Code, 4).Append("> <");
                if (use.ClusterTexts is { } clusters && clusters.TryGetValue(use.Characters[i].Code, out var cluster))
                    foreach (var unit in cluster) text.AppendHex(unit, 4);
                else
                {
                    var units = new Rune(use.Characters[i].Scalar).EncodeToUtf16(utf16);
                    for (var u = 0; u < units; u++) text.AppendHex(utf16[u], 4);
                }
                text.Append(">\n");
            }
            text.Append("endbfchar\n");
        }
        text.Append("endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend\n");
    }
    private const string Number = "0.######";

    // Chrome's PDF serializer writes font sizes in CSS pixels rounded to two decimal places
    // (14pt prints as 18.66px, not 18.666666...px); browser-recovery layout follows its own units.
    private static double ChromeQuirksFontSize(double points)
        => Math.Floor(points * 4d / 3d * 100d) / 100d * 3d / 4d;
}
