"""F4 independent authored text, source-font, geometry and painting acceptance.
No generated reference images or corpus-generator expectations are consumed.
"""
import argparse
import io
import json
import math
from pathlib import Path
import re
import subprocess

from fontTools.ttLib import TTFont
from PIL import Image
from pypdf import PdfReader, PdfWriter
from pypdf.generic import ContentStream, FloatObject
from verify_font_styles import run, tool, sha, ROLES
from verify_page_margins import expected_baseline, font_metrics, inspect as inspect_margins
from verify_operations_report import compact

H = 841.89
PAGE_AREA = (36, 36, 595.28-72, H-72)
HEADER = 'FactsPDF | Quality review'
FOOTER = 'Internal copy'
INK = (24/255, 51/255, 72/255)
BORDER = (36/255, 68/255, 90/255)


def reference_status(): return 'pending-user-review'
def row_height(number): return 53.5 if number % 10 == 0 else 31.5


# Chrome's user-agent margin on the (outer) ol: 1em at the 11pt body size, above and below.
# The nested ul has none. List items move by one margin, everything after the list by two.
LIST_MARGIN = 11
# Chrome's user-agent padding-left of 40px (30pt) on every ol and ul indents the items. The body margin is
# authored zero. Marker geometry is Chrome's (wave C13): an outside text marker's box is its string with the
# suffix space ("1. ") rounded up to Blink's 1/64 px layout unit, ending at the item's border-box left edge;
# a disc is Blink's whole-pixel symbol square (see disc_geometry).
LIST_INDENT = 36 + 30
PX = 4 / 3  # CSS pixels per point


def ceil64(points):
    return math.ceil(points * PX * 64 - 1e-6) / 64 / PX


def line_units(size, ratio=2):
    """A line height in Chrome's layout units of 1/64 px: the font size is held to the nearest unit, and its
    product with the authored number is cut to one."""
    return math.floor(math.floor(size * PX * 64 + .5) * ratio + 1e-6)


def line_split(ascent, descent, size, ratio=2):
    """Chrome's line box for a specified line-height, in points above and below the baseline: the font's ascent
    and descent are whole pixels, the line height whole 1/64 px layout units, and half the leading gives its
    whole pixels to the ascent (Blink's FontHeight::AddLeading)."""
    a, d = (math.floor(v * size * PX + .5) for v in (ascent, descent))
    height = line_units(size, ratio)
    above = a + math.trunc((height - (a + d) * 64) / 2) // 64
    return above / PX, (height / 64 - above) / PX


def lost(size, ratio=2):
    """What layout units take off an authored line height, in points; negative where they add to it."""
    return size * ratio - line_units(size, ratio) / 64 / PX


# What the 16pt title line and each 11pt line before a position take off its authored distance from the
# page's top. The 12pt headings' 24pt lines are whole pixels.
TITLE_LOST = lost(16)
LINE_LOST = lost(11)


def below(top, lines):
    """An authored first-page position below the title and that many 11pt lines."""
    return top - TITLE_LOST - lines * LINE_LOST


def snapped(top):
    """Chrome paints the text of a line from the line's top rounded to a whole pixel."""
    return math.floor(top * PX + .5 + 1e-4) / PX


def edges(start, length):
    """Chrome paints a box from whole pixels: each edge rounds on its own. Returns the painted start and length."""
    return snapped(start), snapped(start+length)-snapped(start)


def is_han(char):
    return 0x2E80 <= ord(char) <= 0x9FFF or 0xF900 <= ord(char) <= 0xFAFF or ord(char) >= 0x20000


def row_groups(count, image_gap):
    # Authored 360pt introduction, plus the list margins and the line gap under the inline chart image,
    # + 31.5pt repeating header (1pt borders snap to 0.75pt). Whole-row greedy fill.
    groups = [[]]; top = 397 + image_gap + 31.5
    for number in range(1, count + 1):
        height = row_height(number)
        if top + height > H - 36:
            groups.append([]); top = 36 + 31.5
        groups[-1].append(number); top += height
    if top + 68 > H - 36: groups.append([])  # closing heading + two lines
    return groups


class Sources:
    def __init__(self, manifest):
        self.manifest = manifest
        self.fonts = {f['postscript']: TTFont(f['path']) for f in manifest['fonts']}
        self.by_path = {f['path']: f['postscript'] for f in manifest['fonts']}
        self.metrics = font_metrics(manifest['roles']['normal'])
        self.outlines = {}
        self.kerns = {}

    def font(self, role, char):
        return next(self.by_path[p] for p in self.manifest['roles'][role]
                    if ord(char) in self.fonts[self.by_path[p]].getBestCmap())

    def width(self, name, char, size):
        font = self.fonts[name]
        return font['hmtx'][font.getBestCmap()[ord(char)]][0] * size / font['head'].unitsPerEm

    def kern(self, name, left, right, size):
        """Pair kerning between two adjacent characters of one font run, read from the source font as
        HarfBuzz (Chrome) applies it: the GPOS kern feature's pair adjustments for the script's default
        language system, or the legacy kern table when the font has no GPOS."""
        key = (name, left, right)
        if key not in self.kerns:
            self.kerns[key] = self._kern_units(self.fonts[name], left, right)
        return self.kerns[key] * size / self.fonts[name]['head'].unitsPerEm

    @staticmethod
    def _kern_units(font, left, right):
        cmap = font.getBestCmap(); first, second = cmap[ord(left)], cmap[ord(right)]
        if 'GPOS' not in font:
            if 'kern' not in font: return 0
            return sum(t.kernTable.get((first, second), 0) for t in font['kern'].kernTables if hasattr(t, 'kernTable'))
        gpos = font['GPOS'].table
        if not gpos.ScriptList or not gpos.FeatureList or not gpos.LookupList: return 0
        scripts = {r.ScriptTag: r.Script for r in gpos.ScriptList.ScriptRecord}
        script = scripts.get('hani' if is_han(left) or is_han(right) else 'latn') or scripts.get('DFLT')
        if script is None or script.DefaultLangSys is None: return 0
        features = gpos.FeatureList.FeatureRecord
        lookups = sorted({index for f in script.DefaultLangSys.FeatureIndex if features[f].FeatureTag == 'kern'
                          for index in features[f].Feature.LookupListIndex})
        total = 0
        for index in lookups:
            lookup = gpos.LookupList.Lookup[index]
            for sub in lookup.SubTable:
                if lookup.LookupType == 9:
                    if sub.ExtensionLookupType != 2: break
                    sub = sub.ExtSubTable
                elif lookup.LookupType != 2: break
                if first not in sub.Coverage.glyphs: continue
                if sub.Format == 1:
                    pairs = sub.PairSet[sub.Coverage.glyphs.index(first)].PairValueRecord
                    record = next((r for r in pairs if r.SecondGlyph == second), None)
                    if record is None: continue
                    total += getattr(record.Value1, 'XAdvance', 0) or 0
                else:
                    class1 = sub.ClassDef1.classDefs.get(first, 0); class2 = sub.ClassDef2.classDefs.get(second, 0)
                    if class1 >= sub.Class1Count or class2 >= sub.Class2Count: continue
                    total += getattr(sub.Class1Record[class1].Class2Record[class2].Value1, 'XAdvance', 0) or 0
                break  # the first subtable that applies ends the lookup
        return total

    def advance(self, text, role, size):
        """A one-style text's advance: glyph widths plus the kerning between adjacent same-font characters."""
        total = 0; previous = None
        for char in text:
            name = self.font(role, char)
            if previous is not None and previous[0] == name: total += self.kern(name, previous[1], char, size)
            total += self.width(name, char, size); previous = (name, char)
        return total

    def ascent_ratio(self, role):
        font = self.fonts[self.by_path[self.manifest['roles'][role][0]]]
        os2 = font['OS/2']; typo = os2.version >= 4 and os2.fsSelection & 128
        return (os2.sTypoAscender if typo else font['hhea'].ascent) / font['head'].unitsPerEm

    def disc_geometry(self, item_left, baseline, size=11):
        """Blink's disc: from the marker font's ascent in whole pixels (a), a square of (a*2/3 + 1) / 2 px whose
        top is 3 * (a - a*2/3) / 2 px below the ascent line (integer division), set a*2/3 + 7 px left of the
        item's border box; the disc is its inscribed circle. The square is painted from a whole pixel. Returns
        centre x, centre y and radius in points."""
        ascent = math.floor(self.ascent_ratio('normal') * size * PX + .5)
        two_thirds = ascent * 2 // 3
        side = (two_thirds + 1) // 2; top = 3 * (ascent - two_thirds) // 2
        radius = side / PX / 2
        left, upper = snapped(item_left - (two_thirds + 7) / PX), snapped(H - baseline - (ascent - top) / PX)
        return left + radius, H - upper - radius, radius

    def line(self, role, size):
        font = self.fonts[self.by_path[self.manifest['roles'][role][0]]]
        os2 = font['OS/2']; metric = os2 if os2.version >= 4 and os2.fsSelection & 128 else font['hhea']
        a, d = (metric.sTypoAscender, metric.sTypoDescender) if metric is os2 else (metric.ascent, metric.descent)
        return line_split(a / font['head'].unitsPerEm, -d / font['head'].unitsPerEm, size)  # line-height:2

    def ascent(self, role, size):
        return self.line(role, size)[0]

    def image_line_gap(self):
        # The chart <img> is inline: it sits on the baseline of the body's 11pt,
        # line-height:2 strut, so its line box extends below the image by the
        # strut's descent plus half-leading.
        return self.line('normal', 11)[1]

    def check_embedded(self, resource):
        name = re.sub(r'^[A-Z]{6}\+', '', str(resource['/BaseFont']).lstrip('/'))
        assert name in self.fonts, 'unknown source font'
        original = self.fonts[name]; cid = resource['/DescendantFonts'][0].get_object()
        embedded = cid['/FontDescriptor']['/FontFile2'].get_data()
        mapping = resource['/ToUnicode'].get_data(); cmap = {}
        for block in re.findall(rb'beginbfchar\s+(.*?)\s+endbfchar', mapping, re.S):
            for code, utf16 in re.findall(rb'<([0-9A-F]+)>\s+<([0-9A-F]+)>', block):
                cmap[int(code, 16)] = bytes.fromhex(utf16.decode()).decode('utf-16-be')
        with TTFont(io.BytesIO(embedded)) as font:
            assert font['post'].italicAngle == original['post'].italicAngle, 'font slant'
            assert font['OS/2'].usWeightClass == original['OS/2'].usWeightClass, 'font weight'
            assert font['OS/2'].fsType == original['OS/2'].fsType, 'font permissions'
            assert set(font.getBestCmap()) == {ord(c) for c in cmap.values()}, 'subset cmap'
            gids = cid['/CIDToGIDMap'].get_data(); widths = cid['/W']
            assert int(widths[0]) == 1 and len(widths) == 2, 'CID widths structure'
            for code, char in cmap.items():
                old = original.getBestCmap()[ord(char)]; new = font.getBestCmap()[ord(char)]
                assert int.from_bytes(gids[code*2:code*2+2], 'big') == font.getGlyphID(new), 'CID glyph'
                assert font['hmtx'][new] == original['hmtx'][old], 'glyph advance'
                assert abs(float(widths[1][code-1]) - self.width(name, char, 1000)) < .00001, 'PDF glyph width'
                key = (name, char)
                if key not in self.outlines:
                    self.outlines[key] = tuple(map(list, original['glyf'][old].getCoordinates(original['glyf'])))
                assert tuple(map(list, font['glyf'][new].getCoordinates(font['glyf']))) == self.outlines[key], 'glyph outline'
        return name, cmap


def authored(count, sources, furniture=True, keep=True):
    gap = sources.image_line_gap() + 2 * LIST_MARGIN
    pages = [[] for _ in row_groups(count, gap)]; rectangles = [[] for _ in pages]
    page_text = [[] for _ in pages]

    def line(page, top, x, text, size=11, role='normal', segments=None, baseline=None, color=INK):
        segments = segments or [(text, role)]
        y = baseline if baseline is not None else H-snapped(top)-max(sources.ascent(r, size) for r in {role, *[r for _, r in segments]})
        page_text[page].append(''.join(t for t, _ in segments))
        for text, selected_role in segments:
            previous = None
            for char in text:
                font = sources.font(selected_role, char)
                # Adjacent characters of one font kern (Chrome's default font-kerning in print).
                if previous is not None and previous[0] == font: x += sources.kern(font, previous[1], char, size)
                pages[page].append((char, font, size, x, y, color)); x += sources.width(font, char, size)
                previous = (font, char)

    def box(page, x, top, width, height, fill=None):
        def rect(x, y, w, h, color): rectangles[page].append((x, H-y-h, w, h, color))
        (x, width), (top, height) = edges(x, width), edges(top, height)
        if fill is not None: rect(x, top, width, height, fill)
        rect(x, top, width, 0.75, BORDER); rect(x, top+height-0.75, width, 0.75, BORDER)
        rect(x, top+0.75, 0.75, height-1.5, BORDER); rect(x+width-0.75, top+0.75, 0.75, height-1.5, BORDER)

    line(0, 40, 36, '质量复核 / Quality review', 16, 'bold')
    line(0, below(72, 0), 36, f'REPORT-{count:03} 合成记录 / Synthetic records')
    line(0, below(102.75, 1), 44.75, '', segments=[('状态 ', 'normal'), ('通过', 'bold'), (' / ', 'normal'),
        ('Reviewed', 'italic'), (' / ', 'normal'), ('Priority', 'boldItalic')])
    box(0, 36, below(94, 1), 523.28, 39.5-LINE_LOST, (238/255,244/255,250/255))
    for text, top, x in [('核对记录 / Check records',below(133.5+LIST_MARGIN,2),LIST_INDENT),('保留证据 / Retain evidence',below(155.5+LIST_MARGIN,3),(LIST_INDENT+30)),('签署结论 / Sign decision',below(177.5+LIST_MARGIN,4),LIST_INDENT)]:
        if x == LIST_INDENT:
            marker = '1.' if text.startswith('核对') else '2.'
            line(0, top, x-ceil64(sources.advance(marker+' ', 'normal', 11)), marker)
        line(0, top, x, text)
    line(0, below(329+gap, 5), 36, 'CHART-01 合成示意 / Synthetic chart')
    line(0, below(351+gap, 6), 36, '记录明细 / Record details', 12, 'bold')
    line(0, below(375+gap, 6), 36, '逐行核对 / Review every row')
    groups = row_groups(count, gap); final_top = 0; page_ends = []
    for page, rows in enumerate(groups):
        top = below(397+gap, 7) if page == 0 else 36
        if rows:
            for index, cells, height in [(0, ['ID','状态 / Status','说明 / Description'],31.5-LINE_LOST)] + [
                (n, [f'R{n:03}', '通过 / Pass', f'检查 {n:03} / Check {n:03}'], row_height(n)-(2 if n % 10 == 0 else 1)*LINE_LOST) for n in rows]:
                x = 36
                for column, (width, text) in enumerate(zip((80,160,280),cells)):
                    box(page,x,top,width,height,(220/255,233/255,242/255) if index == 0 else (1,1,1))
                    role = 'bold' if index == 0 else 'normal'
                    # th defaults to text-align:center; td cells stay start-aligned.
                    indent = (width-9.5-sources.advance(text,role,11))/2 if index == 0 else 0
                    line(page,top+4.75,x+4.75+indent,text,role=role)
                    if index and index % 10 == 0 and column == 2:
                        line(page,top+26.75-LINE_LOST,x+4.75,f'NOTE-{index:03} 已复核 / reviewed')
                    x += width
                top += height
        final_top = top; page_ends.append(top)
    # The inline chart image paints its border with the line content, after every
    # block background and border of its page (CSS painting order, as in Chrome).
    box(0, 36, below(199.5 + 2 * LIST_MARGIN, 5), 249.5, 129.5)
    final = len(pages)-1
    # The closing heading is kept with its two-line paragraph (break-after:avoid): they follow
    # the last row, or open a page of their own when they do not fit under it (row_groups).
    # The counterfactual auto (only where they take their own page) leaves the heading alone
    # under the last row, and orphans 2 still moves both paragraph lines.
    if keep:
        line(final, final_top, 36, '复核结论 / Review decision', 12, 'bold')
        paragraph_top = final_top+24
    else:
        assert not groups[-1], 'the counterfactual needs the heading and paragraph on their own page'
        assert page_ends[final-1]+24 <= H-36, 'the counterfactual heading fits under the last row'
        line(final-1, page_ends[final-1], 36, '复核结论 / Review decision', 12, 'bold')
        paragraph_top = 36
    line(final,paragraph_top,36,'记录完整 / Records complete')
    line(final,paragraph_top+22-LINE_LOST,36,f'END-{count:03} 已核准 / Accepted')
    if furniture:
        for page in range(len(pages)):
            for text, top in [(HEADER,True),(f'{FOOTER} | {page+1}',False)]:
                width = sources.advance(text,'normal',10)
                line(page,0,(595.28-width)/2,text,10,baseline=expected_baseline(text,sources.metrics,H,top),color=(0,0,0))
    # The nested item's disc hangs on its first line, from the item's border box at LIST_INDENT + 30.
    disc_baseline = H-below(155.5+LIST_MARGIN,3)-sources.ascent('normal',11)
    return pages, rectangles, page_text, sources.disc_geometry(LIST_INDENT+30, disc_baseline)


def painted(page, reader):
    rectangles=[]; discs=[]; images=[]; color=(0,0,0); matrix=[1,0,0,1,0,0]; stack=[]; path=[]; seen_text=False
    for values, op in ContentStream(page.get_contents(),reader).operations:
        # Tagged PDF marked content (BMC, BDC, EMC) does not change what is painted.
        if op in (b'BMC',b'BDC',b'EMC'): continue
        assert op in (b'q',b'Q',b'rg',b'cm',b're',b'm',b'c',b'f',b'W',b'n',b'Do',b'BT',b'ET',b'Tf',b'Tm',b'Tj',b'TJ'), 'unexpected painting operator '+repr(op)
        if op == b'q': stack.append((color,matrix.copy()))
        elif op == b'Q': color,matrix=stack.pop()
        elif op == b'rg': color=tuple(map(float,values))
        elif op in (b'BT',b'Tj',b'TJ'):
            assert matrix == [1,0,0,1,0,0], 'text graphics transform'
            seen_text=True
        elif op == b'cm':
            assert matrix == [1,0,0,1,0,0], 'unexpected painting transform'
            matrix=list(map(float,values))
        elif op in (b're', b'm', b'c'): path.append((op,list(map(float,values))))
        elif op in (b'f',b'f*'):
            assert not seen_text, 'painting after text'
            assert matrix == [1,0,0,1,0,0], 'transformed painted path'
            if len(path) == 1 and path[0][0] == b're': rectangles.append((*path[0][1],color))
            else: discs.append((path,color))
            path=[]
        elif op == b'W':
            # Boxes painted from whole pixels can end a fraction of one past the page area, where Chrome cuts them.
            assert not seen_text and matrix == [1,0,0,1,0,0], 'clip among text'
            assert len(path) == 1 and path[0][0] == b're' and max(abs(a-b) for a,b in zip(path[0][1],PAGE_AREA))<.002, 'clip other than the page area'
        elif op == b'n': path=[]
        elif op == b'Do':
            assert not seen_text, 'painting after text'
            images.append((matrix.copy(),page['/Resources']['/XObject'][values[0]].get_object()))
    assert not stack and not path, 'unfinished painting state'
    return rectangles,discs,images


def actual_chars(page, reader, cache, sources):
    maps={}
    for key, ref in page['/Resources']['/Font'].items():
        resource=ref.get_object(); identity=ref.idnum
        if identity not in cache: cache[identity]=sources.check_embedded(resource)
        maps[key]=cache[identity]
    result=[]; matrix=None; font=None; size=None; color=(0,0,0); stack=[]
    for values,op in ContentStream(page.get_contents(),reader).operations:
        # TJ shows kerned text (its numbers move the next glyph); rendering modes, scaling and relative moves
        # would synthesize style or place text outside the authored model.
        assert op not in (b'Tr',b'Tz',b'Td',b'TD',b'T*'), 'unexpected text transform'
        if op == b'q': stack.append((color,font,size))
        elif op == b'Q': color,font,size=stack.pop()
        elif op == b'rg': color=tuple(map(float,values))
        elif op == b'Tf': font=maps[values[0]];size=float(values[1])
        elif op == b'Tm':
            matrix=list(map(float,values));assert matrix[:4]==[1,0,0,1], 'text matrix'
        elif op in (b'Tj',b'TJ'):
            name,cmap=font;x,y=matrix[4:]
            for item in (values[0] if op == b'TJ' else [values[0]]):
                if isinstance(item,(int,float)):
                    # A kerning adjustment in thousandths of the font size, subtracted from the next position.
                    x-=float(item)*size/1000;continue
                raw=item.original_bytes if hasattr(item,'original_bytes') else bytes(item)
                assert len(raw)%2 == 0, 'CID encoding'
                for i in range(0,len(raw),2):
                    char=cmap[int.from_bytes(raw[i:i+2],'big')]
                    result.append((char,name,size,x,y,color));x+=sources.width(name,char,size)
    assert not stack, 'unfinished text graphics state'
    return result


def inspect(pdf,count,sources,jpeg,furniture=True,keep=True,raster=True):
    run(tool('qpdf'),'--check',pdf)
    reader=PdfReader(pdf);expected,boxes,texts,disc=authored(count,sources,furniture,keep)
    assert len(reader.pages)==len(expected), 'authored page count'
    cache={};all_images=[]
    for index,page in enumerate(reader.pages):
        assert abs(float(page.mediabox.width)-595.28)<.001 and abs(float(page.mediabox.height)-H)<.001, 'page size'
        chars=actual_chars(page,reader,cache,sources)
        assert ''.join(c[0] for c in chars)==''.join(c[0] for c in expected[index]), 'authored text/order'
        assert [(c[1],c[2]) for c in chars]==[(c[1],c[2]) for c in expected[index]], 'authored font role/size'
        assert all(abs(a[3]-b[3])<.002 and abs(a[4]-b[4])<.002 for a,b in zip(chars,expected[index])), 'authored text baseline/position'
        assert all(max(abs(x-y) for x,y in zip(a[5],b[5]))<.00051 for a,b in zip(chars,expected[index])), 'authored text color'
        rectangles,discs,images=painted(page,reader)
        assert len(rectangles)==len(boxes[index]) and all(max(abs(x-y) for x,y in zip(a[:4],b[:4]))<.002
            and max(abs(x-y) for x,y in zip(a[4],b[4]))<.00051 for a,b in zip(rectangles,boxes[index])), 'authored filled rectangles/colors'
        assert len(discs)==(1 if index==0 else 0), 'authored disc count'
        if discs:
            (path,color),=discs; x,y,r=disc;k=r*.5522847498307936
            desired=[(b'm',[x+r,y]),(b'c',[x+r,y+k,x+k,y+r,x,y+r]),(b'c',[x-k,y+r,x-r,y+k,x-r,y]),
                     (b'c',[x-r,y-k,x-k,y-r,x,y-r]),(b'c',[x+k,y-r,x+r,y-k,x+r,y])]
            assert [p[0] for p in path]==[p[0] for p in desired] and all(abs(a-b)<.002 for actual,wanted in zip(path,desired) for a,b in zip(actual[1],wanted[1])), 'authored disc geometry'
            assert max(abs(a-b) for a,b in zip(color,INK))<.00051, 'disc color'
        assert len(images)==(1 if index==0 else 0), 'authored image count'
        for matrix,image in images:
            assert max(abs(a-b) for a,b in zip(matrix,[240,0,0,120,snapped(40.75),H-snapped(below(204.25+2*LIST_MARGIN,5))-120]))<.002, 'authored image geometry'
            assert image['/Subtype']=='/Image' and image['/Filter']=='/DCTDecode' and image['/Width']==320 and image['/Height']==160, 'image format'
            assert image._data==jpeg.read_bytes(), 'original JPEG bytes'
            all_images.append(matrix)
        # A second parser checks actual extraction, including English word separation.
        extracted=run(tool('pdftotext'),'-f',index+1,'-l',index+1,'-raw',pdf,'-').decode()
        assert compact(extracted)==compact('\n'.join(texts[index])), 'independent extracted text'
    result=dict(pages=len(expected),pdfSha256=sha(pdf.read_bytes()),bytes=pdf.stat().st_size,
        authoredTextAndPositions=True,sourceGlyphsAndRoles=True,paintedGeometryAndColors=True,
        jpegBytesAndPlacement=True,qpdf='pass',referenceApproval=reference_status())
    if raster:
        run(tool('pdftoppm'),'-png','-r','96',pdf,pdf.with_suffix(''))
        pngs=sorted(pdf.parent.glob(pdf.stem+'-*.png'));assert len(pngs)==len(expected),'raster page count'
        with Image.open(pngs[0]).convert('RGB') as image,Image.open(jpeg).convert('RGB') as original:
            for sx,sy in [(15,10),(304,10),(15,148),(304,148),(160,20)]:
                pixel=image.getpixel((round((40.75+(sx+.5)*240/320)*96/72),round((204.25+2*LIST_MARGIN+(sy+.5)*120/160)*96/72)))
                assert max(abs(a-b) for a,b in zip(pixel,original.getpixel((sx,sy))))<=12,'rendered JPEG color/orientation'
            gap=sources.image_line_gap()+2*LIST_MARGIN
            for x,y,color in [(38,96,(238,244,250)),(38,399+gap,(220,233,242)),(36.35,409+gap,(36,68,90))]:
                pixel=image.getpixel((int(x*96/72),int(y*96/72)))
                assert max(abs(a-b) for a,b in zip(pixel,color))<=4,'rendered panel/table paint'
        result['pageImages']=[dict(page=i+1,file=p.name,sha256=sha(p.read_bytes())) for i,p in enumerate(pngs)]
    return result


def mutation_checks(pdf,count,sources,jpeg,out):
    """Real PDFs, a passing unmodified rewrite, and diagnostic-specific rejection."""
    reasons={
        'missing-record':'authored text/order','duplicate-record':'authored text/order','reordered-record':'authored text/order',
        'missing-repeated-header':'authored text/order','collapsed-note':'authored text baseline/position',
        'wrong-font-role':'authored font role/size','missing-marker':'authored text/order','missing-disc':'authored disc count',
        'missing-image':'authored image count','image-geometry':'authored image geometry','image-data':'original JPEG bytes',
        'unpainted-cell':'authored filled rectangles/colors','white-header':'authored filled rectangles/colors','reordered-cell-paint':'authored filled rectangles/colors',
        'shift-header':'authored text baseline/position','shift-footer':'authored text baseline/position',
        'wrong-counter':'authored text/order','detached-heading':'authored text baseline/position',
        'text-ctm':'text graphics transform','occluded-records':'painting after text','restored-text-color':'authored text color'}
    results=[]
    # First-page header cell fill, below the inline chart image's line gap.
    header_top,header_height=edges(below(397+sources.image_line_gap()+2*LIST_MARGIN,7),31.5-LINE_LOST)
    header_left,header_width=edges(36,80)
    header_cell=[header_left,H-header_top-header_height,header_width,header_height]
    def is_header_cell(values,op):
        return op==b're' and all(abs(float(a)-b)<.002 for a,b in zip(values,header_cell))
    for mode in ['rewrite-control',*reasons]:
        reader=PdfReader(pdf);writer=PdfWriter();writer.append_pages_from_reader(reader)
        # The closing heading sits on the last page; the other page-two mutants need any continuation page.
        pageno=len(writer.pages)-1 if mode=='detached-heading' else 1 if mode in ('missing-repeated-header','wrong-counter','text-ctm','occluded-records','restored-text-color') else 0
        page=writer.pages[pageno];stream=ContentStream(page.get_contents(),writer);ops=stream.operations
        mappings={key:sources.check_embedded(ref.get_object()) for key,ref in page['/Resources']['/Font'].items()}
        blocks=[];start=None;font=None
        for i,(v,op) in enumerate(ops):
            if op==b'BT': start=i;text='';font=None
            elif op==b'Tf':font=v[0]
            elif op in (b'Tj',b'TJ'):
                for item in (v[0] if op==b'TJ' else [v[0]]):
                    if isinstance(item,(int,float)):continue  # kerning adjustment
                    raw=item.original_bytes if hasattr(item,'original_bytes') else bytes(item)
                    text+=''.join(mappings[font][1][int.from_bytes(raw[j:j+2],'big')] for j in range(0,len(raw),2))
            elif op==b'ET':blocks.append((start,i+1,text))
        def block(text):return next(b for b in blocks if b[2]==text)
        def at(block,operator):
            operators=(b'Tj',b'TJ') if operator==b'Tj' else (operator,)
            return next(i for i in range(block[0],block[1]) if ops[i][1] in operators)
        if mode in ('missing-record','missing-repeated-header','missing-marker'):
            b=block({'missing-record':'R001','missing-repeated-header':'ID','missing-marker':'1.'}[mode]);del ops[b[0]:b[1]]
        elif mode=='duplicate-record':
            b=block('R001');ops[b[1]:b[1]]=ops[b[0]:b[1]]
        elif mode=='reordered-record':
            a,b=block('R001'),block('R002');ops[a[0]:b[1]]=ops[b[0]:b[1]]+ops[a[1]:b[0]]+ops[a[0]:a[1]]
        elif mode in ('collapsed-note','shift-header','shift-footer','detached-heading'):
            target={'collapsed-note':'NOTE-010 ','shift-header':HEADER,'shift-footer':FOOTER+' | 1',
                    'detached-heading':'Review decision'}[mode]
            b=next(b for b in blocks if target in b[2]);i=at(b,b'Tm')
            ops[i][0][5]=FloatObject(float(ops[i][0][5])+(22 if mode=='collapsed-note' else 3))
        elif mode in ('wrong-font-role','wrong-counter'):
            b=block('ID' if mode=='wrong-font-role' else FOOTER+' | 2');tf=at(b,b'Tf');tj=at(b,b'Tj')
            resource=next(key for key,(name,_) in mappings.items() if name=='DejaVuSans') if mode=='wrong-font-role' else ops[tf][0][0]
            inverse={char:code for code,char in mappings[resource][1].items()};text=b[2] if mode=='wrong-font-role' else FOOTER+' | 1'
            from pypdf.generic import ByteStringObject
            # Replace the shown text (Tj or kerned TJ) with one unkerned string in the other resource.
            ops[tf][0][0]=resource;ops[tj]=([ByteStringObject(b''.join(inverse[c].to_bytes(2,'big') for c in text))],b'Tj')
        elif mode=='missing-disc':
            i=next(i for i,(_,op) in enumerate(ops) if op==b'c');j=next(j for j in range(i,len(ops)) if ops[j][1]==b'f');ops[j]=([],b'n')
        elif mode=='missing-image':ops[:]=[(v,op) for v,op in ops if op!=b'Do']
        elif mode=='image-geometry':
            i=next(i for i,(_,op) in enumerate(ops) if op==b'cm');ops[i][0][0]=FloatObject(241)
        elif mode=='image-data':next(iter(page['/Resources']['/XObject'].values())).get_object()._data+=b'X'
        elif mode in ('unpainted-cell','white-header'):
            i=next(i for i,(v,op) in enumerate(ops) if is_header_cell(v,op))
            if mode=='unpainted-cell':ops[i+1]=([],b'n')
            else:ops[i-1]=([FloatObject(1)]*3,b'rg')
        elif mode=='restored-text-color':
            changed=[];active=False
            for values,op in ops:
                if op==b'BT':active=True
                if active and op==b'rg':changed.extend([([FloatObject(1)]*3,b'rg'),([],b'q'),(values,op),([],b'Q')])
                else:changed.append((values,op))
                if op==b'ET':active=False
            stream.operations=changed
        elif mode=='reordered-cell-paint':
            i=next(i for i,(v,op) in enumerate(ops) if is_header_cell(v,op))-2
            assert ops[i][1]==b'q' and ops[i+4][1]==b'Q', 'paint mutation group'
            ops[i:i+25]=ops[i+5:i+25]+ops[i:i+5]
        elif mode=='text-ctm':
            changed=[]
            for values,op in ops:
                if op==b'BT':changed.extend([([],b'q'),([FloatObject(v) for v in (1,0,0,1,30,0)],b'cm')])
                changed.append((values,op))
                if op==b'ET':changed.append(([],b'Q'))
            stream.operations=changed
        elif mode=='occluded-records':
            text_ops=[];painting=[];active=False
            for values,op in ops:
                if op==b'BT':active=True
                (text_ops if active else painting).append((values,op))
                if op==b'ET':active=False
            # Retain correct text colors while moving opaque cell fills last.
            changed=[]
            for values,op in text_ops:
                if op==b'BT':changed.append(([FloatObject(v) for v in INK],b'rg'))
                if op==b'Tf' and float(values[1])==10:changed.append(([FloatObject(0)]*3,b'rg'))
                changed.append((values,op))
            stream.operations=changed+painting
        page.replace_contents(stream);path=out/f'mutant-{mode}.pdf'
        with path.open('wb') as f:writer.write(f)
        try:inspect(path,count,sources,jpeg,raster=False)
        except AssertionError as error:
            assert mode!='rewrite-control' and str(error)==reasons[mode],(mode,str(error))
            results.append(dict(mutation=mode,rejectedBy=str(error)))
        else:assert mode=='rewrite-control','accepted mutant '+mode
        path.unlink()
    return dict(unmodifiedRewrite='pass',rejected=results)


def baseline_approvals(root):
    registry=json.loads((root/'docs/acceptance/reference-reviews.json').read_text())
    # Record the existing approval registry unchanged; its original source binding
    # does not transfer human approval to this run or these new combined pages.
    approved = []
    for review in registry['reviews']:
        assert review['approval']=='approved' and review['reviewer_kind']=='human', 'original human approval'
        folder=root/review['artifact_location']
        assert sha((folder/'native.pdf').read_bytes())==review['pdf_sha256'], 'approved PDF hash'
        assert sha((folder/'text.txt').read_bytes())==review['text_sha256'], 'approved text hash'
        assert len(review['page_image_sha256'])==review['pages'], 'approved page count'
        for i,digest in enumerate(review['page_image_sha256'],1):
            assert sha((folder/f'page-{i}.png').read_bytes())==digest, 'approved page image hash'
        approved.append(dict(case=review['case_id'],pages=review['pages'],sourceSha=review['source_sha'],hashesVerified=True))
    assert len(approved)==6 and sum(r['pages'] for r in approved)==10, 'original approval denominator'
    return dict(originalReferences=approved,registrySha256=sha((root/'docs/acceptance/reference-reviews.json').read_bytes()),
                humanApprovedCases=sum(r['approval']=='approved' and r['reviewer_kind']=='human' for r in registry['reviews']),
                originalTargetDenominator=9,newCombinationApproval=reference_status())


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    for name in ('manifest','output','cli-dll','api-dll','native-cli'):parser.add_argument('--'+name,type=Path,required=True)
    parser.add_argument('--dotnet',required=True);args=parser.parse_args()
    root=Path(__file__).resolve().parents[1];out=args.output.resolve();out.mkdir(parents=True,exist_ok=False)
    manifest=json.loads(args.manifest.read_text());sources=Sources(manifest)
    assert all(sha(Path(f['path']).read_bytes())==f['sha256'] for f in manifest['fonts']),'source font hashes'
    jpeg=root/'tests/fixtures/jpeg/rgb-420.jpg'
    fonts=[v for role,paths in manifest['roles'].items() for path in paths for v in (ROLES[role],path)]
    common=['--subset-fonts','--image',f'quality-chart={jpeg}',*fonts]
    furniture=['--page-numbers','--header-text',HEADER,'--footer-text',FOOTER]
    entries={'managed':[args.dotnet,args.cli_dll],'native':[args.native_cli]}
    evidence=dict(sourceHead=run('git','rev-parse','HEAD').decode().strip(),
        dirty=bool(run('git','status','--porcelain').strip()),fonts=[{k:v for k,v in f.items() if k!='path'} for f in manifest['fonts']],
        approvals=baseline_approvals(root),cases=[],negativeCases=[],visualReview='pending',browserPrint='not run')
    for count in (10,30,100):
        source=root/f'examples/combined-report-{count}.html'
        # The 30-row report leaves room for the closing heading alone under its last row.
        for variant in (['positive','body','auto'] if count==30 else ['positive','body']):
            name=f'report-{count}-{variant}';enabled=variant!='body'
            # The authored model pins the record table's 80/160/280pt cells abutting at x=36. Chrome's default
            # 2px border-spacing leaves those authored columns 6pt too wide for the 520pt table, so Chrome (and
            # FactsPDF) shrink them by automatic layout from content minimums, which this model does not author;
            # the inspected copy therefore sets border-spacing:0. Spacing has its own table evidence.
            html=source.read_text().replace('table{width:520pt','table{border-spacing:0;width:520pt')
            assert 'border-spacing:0' in html,'combined example table rule changed'
            if variant=='auto':html=html.replace('break-after:avoid','break-after:auto')
            input_path=out/(name+'.html');input_path.write_text(html)
            pdf=out/(name+'-api.pdf');meta=json.loads(run(args.dotnet,args.api_dll,input_path,pdf,args.manifest,jpeg,'on' if enabled else 'off'))
            for entry,command in entries.items():
                path=out/(name+'-'+entry+'.pdf');run(*command,input_path,path,*common,*(furniture if enabled else []))
                assert path.read_bytes()==pdf.read_bytes(),'API/CLI/NativeAOT bytes'
            # Inspect/rasterize the actual NativeAOT output, not just the API file.
            native=out/(name+'-native.pdf')
            result=inspect(native,count,sources,jpeg,enabled,variant!='auto')
            evidence['cases'].append(dict(name=name,records=count,variant=variant,inputSha256=sha(input_path.read_bytes()),
                api=meta,apiCliNativeBytesEqual=True,**result))
        positive=out/f'report-{count}-positive-native.pdf';plain=out/f'report-{count}-body-native.pdf'
        inspect_margins(positive,plain,dict(pages=len(row_groups(count,sources.image_line_gap()+2*LIST_MARGIN)),header=HEADER,footer=FOOTER,numbers=True),sources.metrics,False)
        for a,b in zip(sorted(out.glob(positive.stem+'-*.png')),sorted(out.glob(plain.stem+'-*.png'))):
            with Image.open(a) as x,Image.open(b) as y:
                crop=(0,48,x.width,round((H-36)*96/72))
                assert x.crop(crop).tobytes()==y.crop(crop).tobytes(),'disabled furniture body raster'
    evidence['mutations']=mutation_checks(out/'report-30-positive-native.pdf',30,sources,jpeg,out)
    # Missing bold fonts are no refusal: bold is synthesized from the normal fonts as Chrome does.
    negatives={'missing-image':'FPDF1604','wide-row':'FPDF1302','tall-row':'FPDF1302',
               'long-footer':'FPDF1302','oversize-footer':'FPDF1001','page-limit':'FPDF1303','output-limit':'FPDF1401','display-limit':'FPDF1401'}
    original=(root/'examples/combined-report-10.html').read_text()
    for mode,code in negatives.items():
        html=original
        if mode=='wide-row':html=html.replace('<td>R001</td>','<td>'+'W'*200+'</td>')
        elif mode=='tall-row':html=html.replace('<td>R001</td>','<td style="font-size:80pt;line-height:10">X</td>')
        source=out/(mode+'.html');source.write_text(html)
        api=json.loads(run(args.dotnet,args.api_dll,source,out/'must-not-exist.pdf',args.manifest,jpeg,'on',mode))
        assert not (out/'must-not-exist.pdf').exists(),'negative API wrote a file'
        evidence['negativeCases'].append(dict(entry='api',**api))
        if mode in ('page-limit','output-limit','display-limit'):continue  # API-only options
        flags=[v for role,paths in manifest['roles'].items() for path in paths for v in (ROLES[role],path)]
        flags=['--subset-fonts',*flags,*([] if mode=='missing-image' else ['--image',f'quality-chart={jpeg}']),
               '--page-numbers','--header-text',HEADER,'--footer-text','W'*(1025 if mode=='oversize-footer' else 100) if mode in ('oversize-footer','long-footer') else FOOTER]
        for entry,command in entries.items():
            for target in ('stdout','existing','new'):
                path=out/f'{mode}-{entry}-{target}.pdf'
                if target=='existing':path.write_bytes(b'sentinel')
                process=subprocess.run([str(v) for v in [*command,source,'-' if target=='stdout' else path,'--overwrite',*flags]],capture_output=True,timeout=120)
                assert process.returncode==3 and code.encode() in process.stderr and not process.stdout,(mode,process.stderr)
                assert path.read_bytes()==b'sentinel' if target=='existing' else not path.exists(),'partial output'
                assert not list(out.glob('.factspdf-*.tmp')),'temporary output leak'
                if target=='existing':path.unlink()
            evidence['negativeCases'].append(dict(mode=mode,entry=entry,code=code,stdoutEmpty=True,existingPreserved=True,newAbsent=True))
    for entry,command in entries.items():
        path=out/f'recovery-{entry}.pdf'
        run(*command,out/'report-10-positive.html',path,*common,*furniture)
        assert path.read_bytes()==(out/'report-10-positive-native.pdf').read_bytes(),'recovery byte equality'
    evidence['positivePages']=sum(c['pages'] for c in evidence['cases'] if c['variant']=='positive')
    evidence['allGeneratedVariantPages']=sum(c['pages'] for c in evidence['cases'])
    (out/'report.json').write_text(json.dumps(evidence,indent=2,ensure_ascii=False)+'\n')
    print(json.dumps(dict(cases=len(evidence['cases']),pages=evidence['allGeneratedVariantPages'],report=str(out/'report.json'))))


if __name__=='__main__':main()
