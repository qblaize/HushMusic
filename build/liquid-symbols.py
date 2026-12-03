"""Builds Hush Liquid's symbol font: Phosphor icons (MIT) at the Segoe Fluent Icons code points the app uses, so the
same glyph strings draw Apple-like rounded icons in Hush Liquid (its SymbolThemeFontFamily lists this font first and
Segoe Fluent Icons after it for anything not mapped here).

Outline icons come from Phosphor Bold (its stroke is close to SF Symbols' regular weight at UI sizes), filled ones
(play, pause, the liked heart...) from Phosphor Fill. Each Phosphor icon is scaled and centred like the Segoe icon it
replaces, using the same vertical metrics as Segoe Fluent Icons, so layouts don't move.

Usage: python build/liquid-symbols.py <dir> src/HushMusic.App/Assets/Fonts/HushLiquidSymbols.ttf
  <dir> holds @phosphor-icons/web 2.1.1 (npm): src_bold_Phosphor-Bold.ttf, src_bold_style.css,
  src_fill_Phosphor-Fill.ttf and src_fill_style.css (the package's src/bold and src/fill files). Needs fontTools.
"""
import re
import statistics
import sys

from fontTools.fontBuilder import FontBuilder
from fontTools.pens.cu2quPen import Cu2QuPen
from fontTools.pens.recordingPen import DecomposingRecordingPen
from fontTools.pens.transformPen import TransformPen
from fontTools.pens.ttGlyphPen import TTGlyphPen
from fontTools.pens.boundsPen import BoundsPen
from fontTools.ttLib import TTFont

src, out = sys.argv[1], sys.argv[2]
SEGOE = r'C:\Windows\Fonts\SegoeIcons.ttf'

# Segoe Fluent code point -> (Phosphor icon, weight)
B, F = 'bold', 'fill'
MAP = {
    0xE706: ('sun', B),                        # early bird achievement
    0xE708: ('moon', B),                       # sleep timer, night owl
    0xE70D: ('caret-down', B),                 # close Now Playing, chart down
    0xE70E: ('caret-up', B),                   # chart up
    0xE70F: ('pencil-simple', B),              # edit
    0xE710: ('plus', B),                       # add
    0xE711: ('x', B),                          # close, remove
    0xE712: ('dots-three', B),                 # more
    0xE713: ('gear-six', B),                   # settings
    0xE714: ('monitor-play', B),               # video
    0xE718: ('push-pin', B),                   # pin
    0xE721: ('magnifying-glass', B),           # search
    0xE72C: ('arrow-clockwise', B),            # refresh, another one
    0xE72E: ('lock-simple', B),                # locked
    0xE738: ('minus', B),                      # chart unchanged
    0xE73A: ('check-circle', B),               # select
    0xE73E: ('check', B),                      # check mark
    0xE74A: ('arrow-up', B),                   # move up, sort ascending
    0xE74B: ('arrow-down', B),                 # move down, sort descending
    0xE74D: ('trash', B),                      # delete, remove from playlist
    0xE74E: ('download-simple', B),            # save image
    0xE74F: ('speaker-simple-slash', B),       # muted
    0xE762: ('list-checks', B),                # select several
    0xE765: ('keyboard', B),                   # hotkeys
    0xE768: ('play', F),                       # play
    0xE769: ('pause', F),                      # pause
    0xE76B: ('caret-left', B),                 # back, previous slide
    0xE76C: ('caret-right', B),                # forward, chevron
    0xE76F: ('dots-six-vertical', B),          # drag handle
    0xE774: ('globe', B),                      # website
    0xE77A: ('push-pin-slash', B),             # unpin
    0xE77B: ('user', B),                       # artist, account
    0xE783: ('warning-circle', B),             # error
    0xE787: ('calendar-blank', B),             # streak
    0xE7BA: ('warning', B),                    # warning
    0xE7C1: ('flag', B),                       # marathon
    0xE80F: ('house', B),                      # home
    0xE81C: ('clock-counter-clockwise', B),    # history
    0xE893: ('queue', B),                      # play next
    0xE8B1: ('shuffle', B),                    # shuffle
    0xE8B9: ('image', B),                      # artwork accent
    0xE8BB: ('x', B),                          # close (mini player)
    0xE8BD: ('chat-centered-text', B),         # lyrics
    0xE8CB: ('arrows-down-up', B),             # sort
    0xE8D6: ('music-note', B),                 # song, start radio
    0xE8E0: ('thumbs-down', B),                # dislike
    0xE8E6: ('x-circle', B),                   # deselect
    0xE8ED: ('repeat-once', B),                # repeat one
    0xE8EE: ('repeat', B),                     # repeat all
    0xE8F1: ('books', B),                      # library
    0xE8F8: ('prohibit', B),                   # don't play artist
    0xE8FD: ('list-bullets', B),               # up next, add to queue
    0xE909: ('compass', B),                    # explore
    0xE90B: ('playlist', B),                   # playlist placeholder
    0xE90D: ('sidebar-simple', B),             # show / hide panel
    0xE916: ('timer', B),                      # listening hours
    0xE92C: ('picture-in-picture', B),         # mini player
    0xE930: ('check-circle', B),               # done
    0xE93C: ('vinyl-record', B),               # album
    0xE93E: ('broadcast', B),                  # artist radio
    0xE946: ('info', B),                       # information
    0xE993: ('speaker-simple-none', B),        # volume low
    0xE994: ('speaker-simple-low', B),         # volume medium
    0xE995: ('speaker-simple-high', B),        # volume high
    0xE9CE: ('smiley-sad', B),                 # no match
    0xE9D2: ('chart-bar', B),                  # your stats
    0xEA39: ('x-circle', B),                   # failed
    0xEB51: ('heart', B),                      # like
    0xEB52: ('heart', F),                      # liked
    0xEB55: ('cloud-slash', B),                # couldn't connect
    0xEC05: ('broadcast', B),                  # radio
    0xEC4F: ('music-notes', B),                # artwork placeholder
    0xEDE1: ('export', B),                     # export
    0xEE49: ('arrows-out-simple', B),          # back to full window
    0xF5B0: ('play', F),                       # play (solid)
    0xF8AC: ('rewind', F),                     # previous
    0xF8AD: ('fast-forward', F),               # next
    0xF8AE: ('pause', F),                      # pause (solid)
}


def css_codes(path):
    css = open(path, encoding='utf-8').read()
    return {name: int(code, 16) for name, code in re.findall(r'\.ph-[a-z]+\.ph-([a-z0-9-]+):before\s*\{\s*content:\s*"\\([0-9a-f]+)"', css)}


fonts = {B: TTFont(f'{src}\\src_bold_Phosphor-Bold.ttf'), F: TTFont(f'{src}\\src_fill_Phosphor-Fill.ttf')}
codes = {B: css_codes(f'{src}\\src_bold_style.css'), F: css_codes(f'{src}\\src_fill_style.css')}
segoe = TTFont(SEGOE)

upem = segoe['head'].unitsPerEm
p_upem = fonts[B]['head'].unitsPerEm
print('Segoe upem', upem, 'ascent', segoe['hhea'].ascent, 'descent', segoe['hhea'].descent,
      '| Phosphor upem', p_upem, 'ascent', fonts[B]['hhea'].ascent, 'descent', fonts[B]['hhea'].descent)


def bounds(glyphset, name):
    pen = BoundsPen(glyphset)
    glyphset[name].draw(pen)
    return pen.bounds


# How big Segoe draws its icons (and where their centre is), against Phosphor's: from icons both fonts have.
s_cmap, s_gs = segoe.getBestCmap(), segoe.getGlyphSet()
ratios, s_centers = [], []
for code, (name, weight) in MAP.items():
    if code not in s_cmap or weight != B:
        continue
    sb = bounds(s_gs, s_cmap[code])
    pf = fonts[weight]
    pb = bounds(pf.getGlyphSet(), pf.getBestCmap()[codes[weight][name]])
    if sb and pb:
        ratios.append(max(sb[2] - sb[0], sb[3] - sb[1]) / max(pb[2] - pb[0], pb[3] - pb[1]))
        s_centers.append(((sb[0] + sb[2]) / 2, (sb[1] + sb[3]) / 2))
# Bold strokes read larger than Segoe's thin ones at the same box size: 6 % smaller keeps the same visual size.
scale = statistics.median(ratios) * 0.94
s_cx = statistics.median(c[0] for c in s_centers)
s_cy = statistics.median(c[1] for c in s_centers)
# Phosphor draws every icon on the same square grid: its centre is the middle of the em box.
p_box = fonts[B]['head']
p_cx = p_upem / 2
p_cy = (fonts[B]['hhea'].ascent + fonts[B]['hhea'].descent) / 2 if fonts[B]['hhea'].descent < 0 else p_upem / 2
print(f'scale {scale:.4f}  Segoe icon centre ({s_cx:.0f}, {s_cy:.0f})  Phosphor centre ({p_cx:.0f}, {p_cy:.0f})')
transform = (scale, 0, 0, scale, s_cx - p_cx * scale, s_cy - p_cy * scale)

glyph_order = ['.notdef']
glyphs = {'.notdef': TTGlyphPen(None).glyph()}
metrics = {'.notdef': (upem, 0)}
cmap = {}
made = {}
for code, (name, weight) in sorted(MAP.items()):
    key = f'{name}.{weight}'
    if key not in made:
        pf = fonts[weight]
        source = pf.getBestCmap()[codes[weight][name]]
        rec = DecomposingRecordingPen(pf.getGlyphSet())
        pf.getGlyphSet()[source].draw(rec)
        tt = TTGlyphPen(None)
        rec.replay(TransformPen(Cu2QuPen(tt, max_err=1.0, reverse_direction=False), transform))
        glyph = tt.glyph()
        glyph.recalcBounds(None)
        glyph_name = f'{name.replace("-", "_")}_{weight}'
        glyphs[glyph_name] = glyph
        metrics[glyph_name] = (upem, getattr(glyph, 'xMin', 0))
        glyph_order.append(glyph_name)
        made[key] = glyph_name
    cmap[code] = made[key]

fb = FontBuilder(upem, isTTF=True)
fb.setupGlyphOrder(glyph_order)
fb.setupCharacterMap(cmap)
fb.setupGlyf(glyphs)
fb.setupHorizontalMetrics(metrics)
fb.setupHorizontalHeader(ascent=segoe['hhea'].ascent, descent=segoe['hhea'].descent)
os2 = segoe['OS/2']
fb.setupOS2(sTypoAscender=os2.sTypoAscender, sTypoDescender=os2.sTypoDescender, sTypoLineGap=os2.sTypoLineGap,
            usWinAscent=os2.usWinAscent, usWinDescent=os2.usWinDescent, fsType=0, achVendID='HUSH')
fb.setupNameTable({
    'familyName': 'Hush Liquid Symbols',
    'styleName': 'Regular',
    'uniqueFontIdentifier': 'Hush Liquid Symbols',
    'fullName': 'Hush Liquid Symbols',
    'psName': 'HushLiquidSymbols-Regular',
    'version': 'Version 1.0',
    'copyright': 'Icons: Phosphor Icons (c) 2020-2021 Phosphor Icons, MIT License.',
    'licenseDescription': 'MIT License (Phosphor Icons). See THIRD-PARTY-NOTICES.md.',
})
fb.setupPost()
fb.save(out)
print('wrote', out, len(cmap), 'code points,', len(glyph_order) - 1, 'glyphs')
