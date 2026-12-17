#!/usr/bin/env python3
"""Draw the animated README artwork in docs/img/readme/ (light and dark copies of each picture).

Plain SVG with CSS animation, so GitHub shows it in the README without scripts. Colours follow the Nexonic
Technologies website (ink, indigo, orange) and the app icon (blue, cyan). Needs fontTools and brotli (pip install fonttools brotli).
Run: python3 scripts/make-readme-art.py
"""
import base64
import html
import io
import re
from pathlib import Path

from fontTools import subset
from fontTools.ttLib import TTFont

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / 'docs/img/readme'
FONTS = ROOT / 'scripts/readme-fonts'
SANS = "Nx, Inter, -apple-system, 'Segoe UI', Roboto, Helvetica, Arial, sans-serif"
SERIF = "NxAccent, Fraunces, Georgia, 'Times New Roman', serif"
MONO = "NxMono, 'SF Mono', Menlo, Consolas, 'Liberation Mono', monospace"
# (family, weight range, file). Bricolage Grotesque for text and headings, Fraunces for the italic accent words,
# JetBrains Mono for numbers. See scripts/readme-fonts/README.md.
FACES = [('Nx', '100 599', 'body'), ('Nx', '600 749', 'bodyb'), ('Nx', '750 900', 'display'),
         ('NxAccent', '100 900', 'accent'), ('NxMono', '100 900', 'mono')]


def font_css(doc):
    """@font-face rules carrying only the letters this picture uses, so it looks the same everywhere."""
    chars = set(html.unescape(''.join(re.findall(r'>([^<>]+)<', doc)))) | set(' ')
    out = []
    for fam, weight, name in FACES:
        if f'{fam},' not in doc and f'{fam} ' not in doc:
            continue
        font = TTFont(FONTS / f'{name}.woff2')
        opts = subset.Options()
        opts.flavor, opts.name_IDs, opts.layout_features = 'woff2', [], ['kern', 'liga', 'calt']
        sub = subset.Subsetter(opts)
        sub.populate(text=''.join(chars))
        sub.subset(font)
        buf = io.BytesIO()
        font.flavor = 'woff2'
        font.save(buf)
        data = base64.b64encode(buf.getvalue()).decode()
        out.append(f"@font-face {{ font-family: {fam}; font-weight: {weight}; src: url(data:font/woff2;base64,{data}) format('woff2'); }}")
    return ''.join(out)

THEMES = {
    'light': dict(bg='#ffffff', card='#f6f7fb', line='#e4e6ef', ink='#16171c', soft='#5b5f6e', faint='#9ca0ae',
                  indigo='#3730a3', blue='#1a2bf0', cyan='#0fb5cc', orange='#e0571b', track='#e9ebf3',
                  grid='#3730a3', grid_op='0.07', chip='#ffffff', tape1='#16171c', tape2='#3730a3', tape_txt='#ffffff',
                  shadow='0.10', ok='#047857', ok_bg='#d1fae5', btn='#16171c', btn_txt='#ffffff', cta='#16171c'),
    'dark': dict(bg='#0d1117', card='#161b22', line='#262c36', ink='#f2f3f7', soft='#a3a9b8', faint='#6b7280',
                 indigo='#8b85ff', blue='#5b6cff', cyan='#49ebfe', orange='#ff7a3d', track='#21262d',
                 grid='#8b85ff', grid_op='0.10', chip='#0d1117', tape1='#1f2433', tape2='#3730a3', tape_txt='#f2f3f7',
                 shadow='0.35', ok='#34d399', ok_bg='#06392b', btn='#f2f3f7', btn_txt='#0d1117', cta='#161b22'),
}

BASE_CSS = """
@media (prefers-reduced-motion: reduce) { * { animation: none !important; } }
.rise { opacity: 0; animation: rise .9s cubic-bezier(.2,.7,.2,1) forwards; }
@keyframes rise { from { opacity: 0; transform: translateY(14px); } to { opacity: 1; transform: none; } }
.fade { opacity: 0; animation: fade 1s ease forwards; }
@keyframes fade { to { opacity: 1; } }
"""


def svg(w, h, body, css, title):
    fonts = font_css(body)
    return (f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {w} {h}" width="{w}" height="{h}" role="img" '
            f'aria-label="{title}"><title>{title}</title><style>{fonts}{BASE_CSS}{css}</style>{body}</svg>\n')


def esc(s):
    return s.replace('&', '&amp;').replace('<', '&lt;').replace('>', '&gt;')


def circuit(t, w, h, seed=0):
    """Faint circuit lines with small lights travelling along them (as on the Nexonic website)."""
    paths = [
        f'M0 {h*.05:.0f} H{w*.20:.0f} L{w*.25:.0f} {h*.12:.0f} H{w*.40:.0f}',
        f'M{w:.0f} {h*.16:.0f} H{w*.80:.0f} L{w*.74:.0f} {h*.28:.0f} H{w*.60:.0f}',
        f'M0 {h*.95:.0f} H{w*.14:.0f} L{w*.19:.0f} {h*.88:.0f} H{w*.36:.0f}',
        f'M{w:.0f} {h*.86:.0f} H{w*.88:.0f} L{w*.83:.0f} {h*.74:.0f} H{w*.66:.0f}',
        f'M{w*.50:.0f} 0 V{h*.10:.0f} L{w*.54:.0f} {h*.18:.0f} H{w*.58:.0f}',
    ]
    out = [f'<g stroke="{t["grid"]}" stroke-opacity="{t["grid_op"]}" fill="none" stroke-width="1.5">']
    out += [f'<path d="{p}"/>' for p in paths]
    out.append('</g>')
    for i, p in enumerate(paths):
        d = 3.5 + (i + seed) % 3
        out.append(f'<path d="{p}" fill="none" stroke="{t["cyan"] if i % 2 else t["orange"]}" stroke-width="2" '
                   f'stroke-linecap="round" pathLength="100" stroke-dasharray="6 94" class="pulse" '
                   f'style="animation-duration:{d}s;animation-delay:{i*0.7:.1f}s"/>')
    return ''.join(out), '.pulse { stroke-dashoffset: 100; animation: pulse 4s linear infinite; opacity:.85 } @keyframes pulse { to { stroke-dashoffset: 0; } }'


def hero(t):
    w, h = 1200, 500
    lines, lcss = circuit(t, w, h)
    chips = ['macOS', 'Windows', 'Linux', 'Android', 'iPhone &amp; iPad']
    cx, chip_svg = 72, []
    for i, c in enumerate(chips):
        cw = 22 + len(c.replace('&amp;', '&')) * 8.6
        chip_svg.append(f'<g class="rise" style="animation-delay:{1.15 + i*.08:.2f}s"><rect x="{cx}" y="378" width="{cw:.0f}" height="34" rx="17" '
                        f'fill="{t["chip"]}" stroke="{t["line"]}"/><text x="{cx + cw/2:.0f}" y="400" text-anchor="middle" '
                        f'font-family="{SANS}" font-size="14" font-weight="600" fill="{t["soft"]}">{c}</text></g>')
        cx += cw + 10
    # The download card plays one download from start to finish: a link is typed, the pointer clicks
    # Download, eight connections fill, the percentage counts up and the file is marked as done.
    L = 10  # seconds per loop
    lanes = []
    for i in range(8):
        y = 238 + i * 9
        end = 62 + (i * 5) % 11
        lanes.append(f'<rect x="704" y="{y}" width="404" height="5" rx="2.5" fill="{t["track"]}"/>'
                     f'<rect x="704" y="{y}" width="404" height="5" rx="2.5" fill="url(#lane)" class="ln{i}"/>')
    lane_css = ''.join(
        f'.ln{i} {{ transform-box: fill-box; transform-origin: left; transform: scaleX(0); animation: ln{i} {L}s cubic-bezier(.4,.1,.3,1) infinite; }}'
        f'@keyframes ln{i} {{ 0%, 30% {{ transform: scaleX(0); }} {62 + (i * 5) % 11}%, 94% {{ transform: scaleX(1); }} 100% {{ transform: scaleX(0); }} }}'
        for i in range(8))
    pcts = [0, 9, 23, 38, 52, 66, 79, 91, 100]
    marks = [30 + k * 4.4 for k in range(len(pcts))] + [96]
    pct_txt, pct_css = [], []
    for k, v in enumerate(pcts):
        a, b = marks[k], marks[k + 1]
        pct_txt.append(f'<text x="1108" y="204" text-anchor="end" font-family="{MONO}" font-size="16" font-weight="700" '
                       f'fill="{t["indigo"] if v < 100 else t["orange"]}" class="pc{k}">{v}%</text>')
        pct_css.append(f'.pc{k} {{ opacity: 0; animation: pc{k} {L}s infinite; }}'
                       f'@keyframes pc{k} {{ 0%, {a:.2f}% {{ opacity: 0; }} {a + .01:.2f}%, {b:.2f}% {{ opacity: 1; }} {b + .01:.2f}%, 100% {{ opacity: 0; }} }}')
    speeds = ['48.2 MB/s', '53.4 MB/s', '61.0 MB/s', '57.8 MB/s']
    spd_txt = ''.join(f'<text x="1108" y="224" text-anchor="end" font-family="{MONO}" font-size="12.5" fill="{t["faint"]}" '
                      f'class="sp{i}">{v}</text>' for i, v in enumerate(speeds))
    spd_css = ''.join(f'.sp{i} {{ opacity: 0; animation: sp{i} {L}s infinite; }}'
                      f'@keyframes sp{i} {{ 0%, {32 + i*9}% {{ opacity: 0; }} {32.01 + i*9}%, {41 + i*9}% {{ opacity: 1; }} {41.01 + i*9}%, 100% {{ opacity: 0; }} }}'
                      for i in range(4))
    url = 'releases.ubuntu.com/noble/ubuntu-24.04.iso'
    body = f'''
<defs>
  <linearGradient id="lane" x1="0" x2="1"><stop offset="0" stop-color="{t['blue']}"/><stop offset="1" stop-color="{t['cyan']}"/></linearGradient>
  <linearGradient id="glow" x1="0" x2="1" y1="0" y2="1"><stop offset="0" stop-color="{t['blue']}" stop-opacity=".18"/><stop offset="1" stop-color="{t['orange']}" stop-opacity=".12"/></linearGradient>
  <linearGradient id="sheen" x1="0" x2="1"><stop offset="0" stop-color="#fff" stop-opacity="0"/><stop offset=".5" stop-color="#fff" stop-opacity=".22"/><stop offset="1" stop-color="#fff" stop-opacity="0"/></linearGradient>
  <filter id="soft" x="-20%" y="-20%" width="140%" height="140%"><feGaussianBlur stdDeviation="30"/></filter>
  <filter id="shadow" x="-10%" y="-10%" width="120%" height="130%"><feDropShadow dx="0" dy="14" stdDeviation="18" flood-color="{t['indigo']}" flood-opacity="{t['shadow']}"/></filter>
  <clipPath id="typed"><rect x="704" y="138" width="292" height="34" class="type"/></clipPath>
  <clipPath id="btn"><rect x="1010" y="138" width="98" height="34" rx="9"/></clipPath>
  <pattern id="dots" width="22" height="22" patternUnits="userSpaceOnUse"><circle cx="2" cy="2" r="1.2" fill="{t['grid']}" fill-opacity="{t['grid_op']}"/></pattern>
</defs>
<rect width="{w}" height="{h}" rx="24" fill="{t['bg']}"/>
<rect width="{w}" height="{h}" rx="24" fill="url(#dots)"/>
<ellipse cx="900" cy="250" rx="300" ry="190" fill="url(#glow)" filter="url(#soft)" class="breathe"/>
{lines}
<g class="rise"><rect x="72" y="88" width="226" height="30" rx="15" fill="{t['chip']}" stroke="{t['line']}"/>
<circle cx="90" cy="103" r="4.5" fill="{t['orange']}" class="blink"/>
<text x="103" y="108" font-family="{SANS}" font-size="12.5" font-weight="700" letter-spacing="1.8" fill="{t['soft']}">FREE · OPEN SOURCE · NO ADS</text></g>
<text x="72" y="182" font-family="{SANS}" font-size="54" font-weight="800" letter-spacing="-1.4" fill="{t['ink']}" class="rise" style="animation-delay:.15s">Nexonic Download</text>
<text x="72" y="248" font-family="{SERIF}" font-style="italic" font-size="62" font-weight="600" fill="{t['indigo']}" class="rise" style="animation-delay:.3s">Manager</text>
<path d="M74 262 C150 252 230 254 300 260" fill="none" stroke="{t['orange']}" stroke-width="5" stroke-linecap="round" pathLength="100" class="draw"/>
<text font-family="{SANS}" font-size="19" fill="{t['soft']}" class="rise" style="animation-delay:.55s"><tspan x="72" y="310">Fast, resumable downloads, every video and photo</tspan><tspan x="72" y="338">of a profile in one click, and a built-in converter.</tspan></text>
{''.join(chip_svg)}
<g class="rise" style="animation-delay:.45s">
  <rect x="672" y="92" width="468" height="316" rx="20" fill="{t['card']}" stroke="{t['line']}" filter="url(#shadow)"/>
  <circle cx="700" cy="118" r="5.5" fill="#ff5f57"/><circle cx="718" cy="118" r="5.5" fill="#febc2e"/><circle cx="736" cy="118" r="5.5" fill="#28c840"/>
  <text x="1108" y="122" text-anchor="end" font-family="{SANS}" font-size="12" font-weight="600" fill="{t['faint']}">Nexonic Download Manager</text>
  <rect x="696" y="138" width="306" height="34" rx="9" fill="{t['bg']}" stroke="{t['line']}"/>
  <g clip-path="url(#typed)"><text x="708" y="160" font-family="{MONO}" font-size="11.5" fill="{t['soft']}">{url}</text></g>
  <rect x="708" y="146" width="1.6" height="18" fill="{t['indigo']}" class="caret"/>
  <g class="press" style="transform-origin:1059px 155px">
    <rect x="1010" y="138" width="98" height="34" rx="9" fill="{t['orange']}"/>
    <g clip-path="url(#btn)"><rect x="980" y="138" width="40" height="34" fill="url(#sheen)" class="shine"/></g>
    <text x="1059" y="160" text-anchor="middle" font-family="{SANS}" font-size="13.5" font-weight="700" fill="#fff">Download</text>
  </g>
  <text x="704" y="204" font-family="{SANS}" font-size="16.5" font-weight="700" fill="{t['ink']}">ubuntu-24.04-desktop.iso</text>
  {''.join(pct_txt)}
  <text x="704" y="224" font-family="{SANS}" font-size="12.5" fill="{t['faint']}">5.7 GB · 8 of up to 256 connections · resumable</text>
  {spd_txt}
  <g class="done"><rect x="1032" y="211" width="76" height="20" rx="10" fill="{t['ok_bg']}"/>
  <text x="1070" y="225" text-anchor="middle" font-family="{SANS}" font-size="11.5" font-weight="700" fill="{t['ok']}">✓ Checked</text></g>
  {''.join(lanes)}
  <rect x="704" y="322" width="404" height="1" fill="{t['line']}"/>
  <g font-family="{SANS}" font-size="14">
    <circle cx="712" cy="346" r="5" fill="{t['cyan']}" class="blink"/><text x="726" y="351" fill="{t['soft']}">clip.mkv → MP4 (H.265)</text>
    <text x="1108" y="351" text-anchor="end" fill="{t['faint']}">Converter</text>
    <circle cx="712" cy="378" r="5" fill="{t['orange']}" class="blink" style="animation-delay:.6s"/><text x="726" y="383" fill="{t['soft']}">@studio · 214 photos and videos</text>
    <text x="1108" y="383" text-anchor="end" fill="{t['faint']}">Download all</text>
  </g>
  <g class="pointer"><path d="M0 0 L0 19 L5 14.5 L8.6 22 L11.6 20.6 L8 13.4 L14.4 13.4 Z" fill="{t['ink']}" stroke="{t['bg']}" stroke-width="1.6" stroke-linejoin="round"/></g>
  <circle cx="1060" cy="156" r="8" fill="none" stroke="{t['orange']}" stroke-width="2" class="ripple" style="transform-origin:1060px 156px"/>
</g>'''
    css = lcss + lane_css + ''.join(pct_css) + spd_css + f"""
.draw {{ stroke-dasharray: 100; stroke-dashoffset: 100; animation: draw 1.1s .75s ease forwards; }}
@keyframes draw {{ to {{ stroke-dashoffset: 0; }} }}
.type {{ transform-box: fill-box; transform-origin: left; animation: type {L}s steps(43) infinite; }}
@keyframes type {{ 0%, 4% {{ transform: scaleX(0); }} 20%, 96% {{ transform: scaleX(1); }} 100% {{ transform: scaleX(0); }} }}
.caret {{ animation: caret {L}s linear infinite; }}
@keyframes caret {{ 0%, 4% {{ transform: translateX(0); opacity: 1; }} 20% {{ transform: translateX(283px); opacity: 1; }} 21%, 100% {{ transform: translateX(283px); opacity: 0; }} }}
.pointer {{ animation: pointer {L}s cubic-bezier(.5,0,.2,1) infinite; }}
@keyframes pointer {{ 0%, 18% {{ transform: translate(1150px, 420px); opacity: 0; }} 20% {{ opacity: 1; }}
  27%, 29% {{ transform: translate(1056px, 152px); opacity: 1; }} 36% {{ transform: translate(1090px, 260px); opacity: 1; }} 40%, 100% {{ transform: translate(1090px, 260px); opacity: 0; }} }}
.press {{ animation: press {L}s infinite; }}
@keyframes press {{ 0%, 27.5% {{ transform: scale(1); }} 28.5% {{ transform: scale(.93); }} 30%, 100% {{ transform: scale(1); }} }}
.ripple {{ opacity: 0; animation: ripple {L}s infinite; }}
@keyframes ripple {{ 0%, 28% {{ opacity: 0; transform: scale(.5); }} 28.5% {{ opacity: 1; transform: scale(.6); }} 33%, 100% {{ opacity: 0; transform: scale(3.2); }} }}
.shine {{ animation: shine 3.2s ease-in-out infinite; }} @keyframes shine {{ 0% {{ transform: translateX(0); }} 60%, 100% {{ transform: translateX(140px); }} }}
.done {{ opacity: 0; animation: done {L}s infinite; }}
@keyframes done {{ 0%, 69% {{ opacity: 0; transform: translateY(4px); }} 71%, 94% {{ opacity: 1; transform: none; }} 96%, 100% {{ opacity: 0; }} }}
.blink {{ animation: blink 1.6s ease-in-out infinite; }}
@keyframes blink {{ 50% {{ opacity: .25; }} }}
.breathe {{ transform-origin: 900px 250px; animation: breathe 7s ease-in-out infinite; }}
@keyframes breathe {{ 50% {{ transform: scale(1.08); opacity: .8; }} }}
"""
    return svg(w, h, body, css, 'Nexonic Download Manager: free, open-source download manager')


def ribbon(t):
    w, h = 1200, 210
    words = ['Up to 256 connections', 'Resume anything', 'Download all from a profile', 'Video from 1,000+ sites',
             'Built-in converter', 'BitTorrent', 'Queues &amp; scheduler', 'Browser extension', '110 languages']
    def tape(y, angle, fill, rev, size):
        items, x = [], 0
        seq = words if not rev else words[::-1]
        for k in range(2):
            for wd in seq:
                items.append(f'<text x="{x}" y="0" font-family="{SANS}" font-size="{size}" font-weight="800" fill="{t["tape_txt"]}">{wd}</text>')
                x += len(wd.replace('&amp;', '&')) * size * .58 + 34
                items.append(f'<text x="{x - 24}" y="0" font-family="{SERIF}" font-style="italic" font-size="{size}" fill="{t["orange"]}">✦</text>')
        half = x / 2
        cls = 'tapeR' if rev else 'tapeL'
        return (f'<g transform="translate(600 {y}) rotate({angle})"><rect x="-760" y="-26" width="1520" height="46" fill="{fill}"/>'
                f'<g class="{cls}" transform="translate(-700 8)">{"".join(items)}</g></g>'), half
    t1, h1 = tape(105, -7, t['tape1'], False, 20)
    t2, h2 = tape(105, 7, t['tape2'], True, 20)
    badge_txt = 'FAST · FREE · OPEN SOURCE · PRIVATE · '
    body = f'''
<defs><path id="ring" d="M600 105 m-52 0 a52 52 0 1 1 104 0 a52 52 0 1 1 -104 0"/><clipPath id="clip"><rect width="{w}" height="{h}" rx="24"/></clipPath></defs>
<g clip-path="url(#clip)"><rect width="{w}" height="{h}" fill="{t['bg']}"/>
{t1}{t2}</g>
<g class="spin" style="transform-origin:600px 105px">
  <circle cx="600" cy="105" r="66" fill="{t['orange']}"/>
  <text font-family="{SANS}" font-size="12.5" font-weight="800" letter-spacing="2.2" fill="#fff"><textPath href="#ring">{badge_txt}</textPath></text>
</g>
<text x="600" y="116" text-anchor="middle" font-family="{SERIF}" font-style="italic" font-size="30" fill="#fff">N</text>'''
    css = f"""
.tapeL {{ animation: tapeL 38s linear infinite; }} .tapeR {{ animation: tapeR 42s linear infinite; }}
@keyframes tapeL {{ from {{ transform: translate(-700px, 8px); }} to {{ transform: translate({-700 - h1:.0f}px, 8px); }} }}
@keyframes tapeR {{ from {{ transform: translate({-700 - h2:.0f}px, 8px); }} to {{ transform: translate(-700px, 8px); }} }}
.spin {{ animation: spin 16s linear infinite; }} @keyframes spin {{ to {{ transform: rotate(360deg); }} }}
"""
    return svg(w, h, body, css, 'Up to 256 connections, resume, download all, video, converter, BitTorrent, scheduler')


def stats(t):
    w, h = 1200, 150
    data = [('256', 'connections per file'), ('1,000+', 'video sites'), ('30+', 'convert formats'), ('110', 'languages')]
    cells = []
    for i, (n, label) in enumerate(data):
        x = 150 + i * 300
        cells.append(f'''<g class="rise" style="animation-delay:{i*.15:.2f}s">
  <text x="{x}" y="80" text-anchor="middle" font-family="{SERIF}" font-style="italic" font-size="50" font-weight="600" fill="{t['indigo']}">{n}</text>
  <path d="M{x-34} 96 H{x+34}" stroke="{t['orange']}" stroke-width="4" stroke-linecap="round" pathLength="100" class="draw" style="animation-delay:{.4 + i*.15:.2f}s"/>
  <text x="{x}" y="124" text-anchor="middle" font-family="{SANS}" font-size="15" fill="{t['soft']}">{label}</text></g>''')
        if i:
            cells.append(f'<rect x="{x-150}" y="40" width="1" height="80" fill="{t["line"]}"/>')
    body = f'<rect width="{w}" height="{h}" rx="24" fill="{t["card"]}" stroke="{t["line"]}"/>' + ''.join(cells)
    css = """.draw { stroke-dasharray: 100; stroke-dashoffset: 100; animation: draw .9s ease forwards; }
@keyframes draw { to { stroke-dashoffset: 0; } }"""
    return svg(w, h, body, css, '256 connections per file, 1,000+ video sites, 30+ convert formats, 110 languages')


def card(t, key, title, line1, line2, num='', delay=0):
    w, h = 400, 236
    art = {
        'profile': ''.join(
            f'<rect x="{38 + (i % 4) * 30}" y="{40 + (i // 4) * 30}" width="24" height="24" rx="6" fill="{t["blue"] if i % 3 else t["orange"]}" '
            f'class="pop" style="animation-delay:{i*.18:.2f}s"/>' for i in range(12)),
        'speed': ''.join(
            f'<rect x="38" y="{42 + i*11}" width="112" height="6" rx="3" fill="{t["track"]}"/>'
            f'<rect x="38" y="{42 + i*11}" width="112" height="6" rx="3" fill="{t["cyan"] if i % 2 else t["blue"]}" class="lane" '
            f'style="animation-duration:{1.8 + i*.23:.2f}s"/>' for i in range(8)),
        'convert': f'''<rect x="38" y="46" width="44" height="56" rx="8" fill="{t['track']}" stroke="{t['line']}"/>
<text x="60" y="80" text-anchor="middle" font-family="{SANS}" font-size="12" font-weight="800" fill="{t['soft']}">MKV</text>
<path d="M90 74 H112" stroke="{t['orange']}" stroke-width="3" stroke-linecap="round" class="arrow"/><path d="M106 68 L113 74 L106 80" fill="none" stroke="{t['orange']}" stroke-width="3" stroke-linecap="round" class="arrow"/>
<rect x="120" y="46" width="44" height="56" rx="8" fill="{t['blue']}" class="flip"/>
<text x="142" y="80" text-anchor="middle" font-family="{SANS}" font-size="12" font-weight="800" fill="#fff" class="cyc">MP4</text>
<text x="142" y="80" text-anchor="middle" font-family="{SANS}" font-size="12" font-weight="800" fill="#fff" class="cyc" style="animation-delay:1.5s">MP3</text>
<text x="142" y="80" text-anchor="middle" font-family="{SANS}" font-size="12" font-weight="800" fill="#fff" class="cyc" style="animation-delay:3s">PDF</text>''',
        'video': f'''<circle cx="64" cy="74" r="28" fill="{t['orange']}" class="beat"/><path d="M57 62 L75 74 L57 86 Z" fill="#fff"/>''' + ''.join(
            f'<rect x="{104 + i*8}" y="{74 - 18}" width="4" height="36" rx="2" fill="{t["indigo"]}" class="wave" style="animation-delay:{i*.09:.2f}s;transform-origin:{106 + i*8}px 74px"/>' for i in range(7)),
        'torrent': ''.join(
            f'<rect x="{38 + (i % 8) * 15}" y="{44 + (i // 8) * 15}" width="11" height="11" rx="2.5" fill="{t["cyan"]}" class="piece" '
            f'style="animation-delay:{(i*37 % 23)*.12:.2f}s"/>' for i in range(32)),
        'schedule': f'''<circle cx="74" cy="74" r="34" fill="none" stroke="{t['line']}" stroke-width="4"/>
<circle cx="74" cy="74" r="34" fill="none" stroke="{t['blue']}" stroke-width="4" pathLength="100" stroke-dasharray="100" class="ring" transform="rotate(-90 74 74)"/>
<path d="M74 74 V52" stroke="{t['ink']}" stroke-width="4" stroke-linecap="round" class="hand" style="transform-origin:74px 74px"/>
<path d="M74 74 H90" stroke="{t['orange']}" stroke-width="4" stroke-linecap="round"/><circle cx="74" cy="74" r="4" fill="{t['ink']}"/>
<text x="124" y="70" font-family="{MONO}" font-size="15" font-weight="700" fill="{t['indigo']}">02:00</text>
<text x="124" y="90" font-family="{SANS}" font-size="12" fill="{t['faint']}">Night queue</text>''',
    }[key]
    body = f'''<defs><linearGradient id="accent" x1="0" x2="1"><stop offset="0" stop-color="{t['blue']}"/><stop offset="1" stop-color="{t['orange']}"/></linearGradient>
<linearGradient id="sheen" x1="0" x2="1"><stop offset="0" stop-color="{t['indigo']}" stop-opacity="0"/><stop offset=".5" stop-color="{t['indigo']}" stop-opacity=".07"/><stop offset="1" stop-color="{t['indigo']}" stop-opacity="0"/></linearGradient>
<clipPath id="cc"><rect x="1" y="1" width="{w-2}" height="{h-2}" rx="20"/></clipPath></defs>
<rect x="1" y="1" width="{w-2}" height="{h-2}" rx="20" fill="{t['card']}"/>
<rect x="0" y="0" width="{w}" height="4" fill="url(#accent)" clip-path="url(#cc)"/>
<rect x="1" y="1" width="{w-2}" height="{h-2}" rx="20" fill="none" stroke="{t['line']}"/>
<g>{art}</g>
<text x="38" y="160" font-family="{SANS}" font-size="21" font-weight="800" letter-spacing="-.3" fill="{t['ink']}">{title}</text>
<text font-family="{SANS}" font-size="14.5" fill="{t['soft']}"><tspan x="38" y="186">{line1}</tspan><tspan x="38" y="206">{line2}</tspan></text>
<g clip-path="url(#cc)"><rect x="-160" y="0" width="120" height="{h}" fill="url(#sheen)" class="sweep"/></g>
<text x="362" y="62" text-anchor="end" font-family="{SANS}" font-size="12" font-weight="700" letter-spacing="1.4" fill="{t['faint']}">{num}</text>
<text x="362" y="160" text-anchor="end" font-family="{SANS}" font-size="20" fill="{t['orange']}" class="nudge">→</text>'''
    css = """
.pop { opacity: .15; animation: pop 2.6s ease-in-out infinite; } @keyframes pop { 30%, 70% { opacity: 1; } }
.lane { transform-box: fill-box; transform-origin: left; animation: lane 2s ease-in-out infinite alternate; }
@keyframes lane { from { transform: scaleX(.1); } to { transform: scaleX(1); } }
.arrow { animation: arrow 1.5s ease-in-out infinite; } @keyframes arrow { 50% { transform: translateX(4px); } }
.cyc { opacity: 0; animation: cyc 4.5s infinite; } @keyframes cyc { 0%, 30% { opacity: 1; } 33.3%, 100% { opacity: 0; } }
.flip { animation: flip 1.5s ease-in-out infinite; } @keyframes flip { 50% { opacity: .85; } }
.beat { transform-box: fill-box; transform-origin: center; animation: beat 1.4s ease-in-out infinite; }
@keyframes beat { 50% { transform: scale(1.08); } }
.wave { animation: wave 1s ease-in-out infinite alternate; } @keyframes wave { from { transform: scaleY(.3); } to { transform: scaleY(1); } }
.piece { opacity: .18; animation: piece 3.2s ease-in-out infinite; } @keyframes piece { 40%, 100% { opacity: 1; } }
.ring { stroke-dashoffset: 100; animation: ring 6s linear infinite; } @keyframes ring { to { stroke-dashoffset: 0; } }
.hand { animation: hand 6s linear infinite; } @keyframes hand { to { transform: rotate(360deg); } }
.nudge { animation: nudge 1.8s ease-in-out infinite; } @keyframes nudge { 50% { transform: translateX(5px); } }
.sweep { transform: skewX(-18deg); animation: sweep 7s ease-in-out infinite; animation-delay: var(--d); }
@keyframes sweep { 0%, 55% { transform: translateX(0) skewX(-18deg); } 85%, 100% { transform: translateX(720px) skewX(-18deg); } }
"""
    body = body.replace('class="sweep"', f'class="sweep" style="--d:{delay:.1f}s"')
    return svg(w, h, body, css, f'{title}: {line1} {line2}')


def steps(t):
    """How it works: a light travels along the line and wakes each step in turn."""
    w, h, L = 1200, 250, 8
    items = [('01', 'Copy a link', 'or click one in your browser'), ('02', 'Nexonic catches it', 'the extension hands it over'),
             ('03', 'Split into parts', 'up to 256 at once, resumable'), ('04', 'Saved and checked', 'joined, verified, ready')]
    xs = [150, 450, 750, 1050]
    icons = [
        lambda x: f'<rect x="{x-17}" y="88" width="20" height="13" rx="6.5" fill="none" stroke="currentColor" stroke-width="3"/><rect x="{x-3}" y="99" width="20" height="13" rx="6.5" fill="none" stroke="currentColor" stroke-width="3"/>',
        lambda x: f'<rect x="{x-18}" y="86" width="36" height="28" rx="5" fill="none" stroke="currentColor" stroke-width="3"/><path d="M{x-18} 94 H{x+18}" stroke="currentColor" stroke-width="3"/><path d="M{x} 99 V110 M{x-5} 105 L{x} 110 L{x+5} 105" fill="none" stroke="currentColor" stroke-width="3" stroke-linecap="round" stroke-linejoin="round"/>',
        lambda x: ''.join(f'<rect x="{x-18}" y="{87 + k*7}" width="{36 - (k % 2) * 10}" height="4" rx="2" fill="currentColor"/>' for k in range(4)),
        lambda x: f'<path d="M{x-14} 100 L{x-4} 110 L{x+16} 89" fill="none" stroke="currentColor" stroke-width="4" stroke-linecap="round" stroke-linejoin="round"/>',
    ]
    nodes, css = [], []
    for i, (n, title, sub) in enumerate(items):
        x = xs[i]
        a = i * 25
        nodes.append(f'''<g class="nd{i}" style="color:{t['soft']}">
  <circle cx="{x}" cy="100" r="40" fill="{t['card']}" stroke="{t['line']}" stroke-width="1.5"/>
  <circle cx="{x}" cy="100" r="40" fill="none" stroke="{t['orange']}" stroke-width="3" class="halo{i}" style="transform-origin:{x}px 100px"/>
  <g class="ic{i}">{icons[i](x)}</g></g>
<text x="{x}" y="172" text-anchor="middle" font-family="{MONO}" font-size="12" fill="{t['orange']}" letter-spacing="1">{n}</text>
<text x="{x}" y="198" text-anchor="middle" font-family="{SANS}" font-size="20" font-weight="800" letter-spacing="-.3" fill="{t['ink']}">{title}</text>
<text x="{x}" y="222" text-anchor="middle" font-family="{SANS}" font-size="14" fill="{t['soft']}">{sub}</text>''')
        css.append(f'''.halo{i} {{ opacity: 0; animation: halo{i} {L}s infinite; }}
@keyframes halo{i} {{ 0%, {a}% {{ opacity: 0; transform: scale(.9); }} {a + 2}% {{ opacity: 1; transform: scale(1); }} {a + 20}% {{ opacity: 1; transform: scale(1); }} {a + 25}%, 100% {{ opacity: 0; transform: scale(1.25); }} }}
.ic{i} {{ animation: ic{i} {L}s infinite; }}
@keyframes ic{i} {{ 0%, {a}% {{ color: {t['soft']}; }} {a + 2}%, {a + 20}% {{ color: {t['indigo']}; }} {a + 25}%, 100% {{ color: {t['soft']}; }} }}''')
    body = f'''<rect width="{w}" height="{h}" rx="24" fill="{t['bg']}"/>
<path d="M190 100 H1010" stroke="{t['line']}" stroke-width="2" stroke-dasharray="2 8" stroke-linecap="round"/>
<path d="M150 100 H1050" stroke="{t['orange']}" stroke-width="3" stroke-linecap="round" pathLength="100" stroke-dasharray="8 92" class="travel"/>
{''.join(nodes)}'''
    css.append(f'''.travel {{ stroke-dashoffset: 8; animation: travel {L}s linear infinite; }}
@keyframes travel {{ 0% {{ stroke-dashoffset: 8; }} 75% {{ stroke-dashoffset: -92; }} 75.01%, 100% {{ stroke-dashoffset: 8; opacity: 0; }} }}''')
    return svg(w, h, body, ''.join(css), 'How it works: copy a link, Nexonic catches it, splits it into parts, saves and checks it')


def convert_flow(t):
    """The converter: files go in on the left, new formats come out on the right."""
    w, h, L = 1200, 300, 6
    ins = [('MKV', t['indigo']), ('MOV', t['blue']), ('JPG', t['cyan']), ('DOCX', t['indigo']), ('PDF', t['orange'])]
    outs = [('MP4', 'H.265'), ('MP3', '320 kbps'), ('PNG', 'resized'), ('PDF', 'merged')]
    parts, css = [], []
    for i, (lab, col) in enumerate(ins):
        y = 42 + i * 46
        parts.append(f'''<g class="in" style="animation-delay:{i * L / len(ins):.2f}s">
<rect x="90" y="{y}" width="120" height="36" rx="10" fill="{t['card']}" stroke="{t['line']}"/>
<rect x="102" y="{y + 10}" width="16" height="16" rx="4" fill="{col}"/>
<text x="128" y="{y + 23}" font-family="{MONO}" font-size="14" fill="{t['ink']}">{lab}</text></g>
<path d="M214 {y + 18} C320 {y + 18} 360 150 470 150" fill="none" stroke="{t['line']}" stroke-width="1.5"/>
<path d="M214 {y + 18} C320 {y + 18} 360 150 470 150" fill="none" stroke="{col}" stroke-width="2.5" stroke-linecap="round" pathLength="100" stroke-dasharray="10 90" class="flow" style="animation-delay:{i * L / len(ins):.2f}s"/>''')
    for i, (lab, sub) in enumerate(outs):
        y = 56 + i * 52
        d = 1.2 + i * L / len(outs)
        parts.append(f'''<path d="M730 150 C840 150 880 {y + 20} 980 {y + 20}" fill="none" stroke="{t['line']}" stroke-width="1.5"/>
<path d="M730 150 C840 150 880 {y + 20} 980 {y + 20}" fill="none" stroke="{t['orange']}" stroke-width="2.5" stroke-linecap="round" pathLength="100" stroke-dasharray="10 90" class="flow" style="animation-delay:{d:.2f}s"/>
<g class="out" style="animation-delay:{d + .9:.2f}s">
<rect x="984" y="{y}" width="140" height="40" rx="10" fill="{t['blue']}"/>
<text x="1000" y="{y + 26}" font-family="{MONO}" font-size="15" fill="#fff">{lab}</text>
<text x="1110" y="{y + 25}" text-anchor="end" font-family="{SANS}" font-size="12" fill="#fff" fill-opacity=".8">{sub}</text></g>''')
    body = f'''<defs><linearGradient id="core" x1="0" x2="1" y1="0" y2="1"><stop offset="0" stop-color="#3730a3"/><stop offset="1" stop-color="#1a2bf0"/></linearGradient>
<filter id="sh" x="-20%" y="-20%" width="140%" height="160%"><feDropShadow dx="0" dy="12" stdDeviation="16" flood-color="{t['indigo']}" flood-opacity="{t['shadow']}"/></filter></defs>
<rect width="{w}" height="{h}" rx="24" fill="{t['bg']}"/>
{''.join(parts)}
<rect x="470" y="70" width="260" height="160" rx="26" fill="url(#core)" filter="url(#sh)"/>
<circle cx="600" cy="128" r="30" fill="none" stroke="#fff" stroke-opacity=".35" stroke-width="3" stroke-dasharray="6 8" class="spin" style="transform-origin:600px 128px"/>
<path d="M588 116 L614 128 L588 140 Z" fill="#fff"/>
<text x="600" y="190" text-anchor="middle" font-family="{SERIF}" font-style="italic" font-size="26" font-weight="600" fill="#fff">Converter</text>
<text x="600" y="213" text-anchor="middle" font-family="{SANS}" font-size="12.5" font-weight="600" letter-spacing="1.2" fill="#fff" fill-opacity=".75">OFFLINE · NOTHING UPLOADED</text>'''
    css = f'''.flow {{ stroke-dashoffset: 100; opacity: 0; animation: flow {L}s ease-in-out infinite; }}
@keyframes flow {{ 0% {{ stroke-dashoffset: 100; opacity: 1; }} 22% {{ stroke-dashoffset: 0; opacity: 1; }} 23%, 100% {{ stroke-dashoffset: 0; opacity: 0; }} }}
.in {{ animation: inn {L}s ease-in-out infinite; }}
@keyframes inn {{ 0% {{ transform: translateX(0); }} 6% {{ transform: translateX(8px); }} 14%, 100% {{ transform: translateX(0); }} }}
.out {{ animation: out {L}s ease-out infinite; transform-box: fill-box; transform-origin: left center; }}
@keyframes out {{ 0% {{ transform: scale(1); }} 5% {{ transform: scale(1.06); }} 12%, 100% {{ transform: scale(1); }} }}
.spin {{ animation: spin 9s linear infinite; }} @keyframes spin {{ to {{ transform: rotate(360deg); }} }}'''
    return svg(w, h, body, css, 'The converter: MKV, MOV, JPG, DOCX and PDF in; MP4, MP3, PNG and PDF out, offline')


def button(t, key, label, sub):
    """A download button. The README makes each one a link to the right file."""
    w, h = 290, 76
    body = f'''<defs><clipPath id="b"><rect width="{w}" height="{h}" rx="18"/></clipPath>
<linearGradient id="s" x1="0" x2="1"><stop offset="0" stop-color="{t['btn_txt']}" stop-opacity="0"/><stop offset=".5" stop-color="{t['btn_txt']}" stop-opacity=".16"/><stop offset="1" stop-color="{t['btn_txt']}" stop-opacity="0"/></linearGradient></defs>
<g clip-path="url(#b)"><rect width="{w}" height="{h}" fill="{t['btn']}"/>
<rect x="-120" width="90" height="{h}" fill="url(#s)" class="sweep"/>
<rect x="0" y="{h-4}" width="{w}" height="4" fill="{t['orange']}"/></g>
<circle cx="42" cy="37" r="20" fill="{t['orange']}"/>
<g class="bob"><path d="M42 26 V44 M35 37 L42 44 L49 37" fill="none" stroke="#fff" stroke-width="3" stroke-linecap="round" stroke-linejoin="round"/><path d="M34 49 H50" stroke="#fff" stroke-width="3" stroke-linecap="round"/></g>
<text x="76" y="32" font-family="{SANS}" font-size="12.5" font-weight="600" letter-spacing=".6" fill="{t['btn_txt']}" fill-opacity=".7">{sub}</text>
<text x="76" y="56" font-family="{SANS}" font-size="22" font-weight="800" letter-spacing="-.4" fill="{t['btn_txt']}">{label}</text>
<text x="266" y="50" text-anchor="end" font-family="{SANS}" font-size="20" fill="{t['orange']}" class="nudge">→</text>'''
    css = '''.sweep { transform: skewX(-18deg); animation: sweep 4.5s ease-in-out infinite; }
@keyframes sweep { 0%, 50% { transform: translateX(0) skewX(-18deg); } 80%, 100% { transform: translateX(520px) skewX(-18deg); } }
.bob { animation: bob 1.6s ease-in-out infinite; } @keyframes bob { 50% { transform: translateY(3px); } }
.nudge { animation: nudge 1.8s ease-in-out infinite; } @keyframes nudge { 50% { transform: translateX(4px); } }'''
    return svg(w, h, body, css, f'{sub} {label}')


def cta(t):
    """Closing banner: a short line and a download button."""
    w, h = 1200, 300
    lines, lcss = circuit(dict(t, grid='#ffffff', grid_op='0.12', cyan='#49ebfe', orange='#ff7a3d'), w, h, seed=1)
    body = f'''<defs><linearGradient id="bg" x1="0" x2="1" y1="0" y2="1"><stop offset="0" stop-color="#16171c"/><stop offset=".55" stop-color="#2a2580"/><stop offset="1" stop-color="#3730a3"/></linearGradient>
<radialGradient id="o" cx=".85" cy=".2" r=".6"><stop offset="0" stop-color="#e0571b" stop-opacity=".45"/><stop offset="1" stop-color="#e0571b" stop-opacity="0"/></radialGradient>
<clipPath id="c"><rect width="{w}" height="{h}" rx="28"/></clipPath>
<linearGradient id="s" x1="0" x2="1"><stop offset="0" stop-color="#fff" stop-opacity="0"/><stop offset=".5" stop-color="#fff" stop-opacity=".35"/><stop offset="1" stop-color="#fff" stop-opacity="0"/></linearGradient></defs>
<g clip-path="url(#c)"><rect width="{w}" height="{h}" fill="url(#bg)"/><rect width="{w}" height="{h}" fill="url(#o)" class="breathe"/>{lines}</g>
<text x="80" y="116" font-family="{SANS}" font-size="44" font-weight="800" letter-spacing="-1.2" fill="#fff" class="rise">Every download,</text>
<text x="80" y="172" font-family="{SERIF}" font-style="italic" font-size="52" font-weight="600" fill="#ffb38f" class="rise" style="animation-delay:.2s">on every device.</text>
<text x="80" y="222" font-family="{SANS}" font-size="17" fill="#fff" fill-opacity=".72" class="rise" style="animation-delay:.4s">Free and open source for macOS, Windows, Linux and Android. No account, no ads, no tracking.</text>
<g class="pulse2" style="transform-origin:1000px 150px">
<rect x="870" y="116" width="260" height="68" rx="34" fill="#e0571b"/>
<g clip-path="url(#pill)"><rect x="830" y="116" width="70" height="68" fill="url(#s)" class="sweep"/></g>
<text x="980" y="158" text-anchor="middle" font-family="{SANS}" font-size="21" font-weight="800" fill="#fff">Download free</text>
<text x="1096" y="158" text-anchor="middle" font-family="{SANS}" font-size="21" fill="#fff" class="nudge">→</text></g>
<defs><clipPath id="pill"><rect x="870" y="116" width="260" height="68" rx="34"/></clipPath></defs>'''
    css = lcss + '''.breathe { animation: breathe 7s ease-in-out infinite; } @keyframes breathe { 50% { opacity: .55; } }
.pulse2 { animation: pulse2 2.8s ease-in-out infinite; } @keyframes pulse2 { 50% { transform: scale(1.035); } }
.sweep { animation: sweep 3.6s ease-in-out infinite; } @keyframes sweep { 0%, 40% { transform: translateX(0); } 80%, 100% { transform: translateX(340px); } }
.nudge { animation: nudge 1.8s ease-in-out infinite; } @keyframes nudge { 50% { transform: translateX(5px); } }'''
    return svg(w, h, body, css, 'Every download, on every device. Download free for macOS, Windows, Linux and Android.')


def follow(t):
    """A "Follow on GitHub" button. Following the organization brings new releases into people's GitHub feed."""
    w, h = 420, 76
    body = f'''<defs><clipPath id="b"><rect width="{w}" height="{h}" rx="18"/></clipPath>
<linearGradient id="g" x1="0" x2="1"><stop offset="0" stop-color="#3730a3"/><stop offset="1" stop-color="#1a2bf0"/></linearGradient>
<linearGradient id="s" x1="0" x2="1"><stop offset="0" stop-color="#fff" stop-opacity="0"/><stop offset=".5" stop-color="#fff" stop-opacity=".25"/><stop offset="1" stop-color="#fff" stop-opacity="0"/></linearGradient></defs>
<g clip-path="url(#b)"><rect width="{w}" height="{h}" fill="url(#g)"/><rect x="-120" width="90" height="{h}" fill="url(#s)" class="sweep"/>
<rect x="0" y="{h-4}" width="{w}" height="4" fill="{t['orange']}"/></g>
<circle cx="42" cy="37" r="21" fill="#fff" fill-opacity=".14"/>
<g class="bob"><circle cx="39" cy="31" r="6.5" fill="none" stroke="#fff" stroke-width="2.6"/><path d="M28 48 C28 40 50 40 50 48" fill="none" stroke="#fff" stroke-width="2.6" stroke-linecap="round"/>
<path d="M53 30 V40 M48 35 H58" stroke="{t['orange']}" stroke-width="2.8" stroke-linecap="round"/></g>
<text x="78" y="32" font-family="{SANS}" font-size="12.5" font-weight="700" letter-spacing="1.4" fill="#fff" fill-opacity=".78">NEW RELEASES IN YOUR FEED</text>
<text x="78" y="57" font-family="{SANS}" font-size="21" font-weight="800" letter-spacing="-.3" fill="#fff">Follow Nexonic on GitHub</text>
<text x="396" y="50" text-anchor="end" font-family="{SANS}" font-size="20" fill="#fff" class="nudge">→</text>'''
    css = """.sweep { transform: skewX(-18deg); animation: sweep 4.8s ease-in-out infinite; }
@keyframes sweep { 0%, 50% { transform: translateX(0) skewX(-18deg); } 82%, 100% { transform: translateX(680px) skewX(-18deg); } }
.bob { animation: bob 2s ease-in-out infinite; } @keyframes bob { 50% { transform: translateY(-2px); } }
.nudge { animation: nudge 1.8s ease-in-out infinite; } @keyframes nudge { 50% { transform: translateX(4px); } }"""
    return svg(w, h, body, css, 'Follow Nexonic Technologies on GitHub for new releases')


BUTTONS = [('mac', 'macOS', 'DOWNLOAD FOR'), ('windows', 'Windows', 'DOWNLOAD FOR'),
           ('linux', 'Linux', 'DOWNLOAD FOR'), ('android', 'Android', 'DOWNLOAD FOR'),
           ('ios', 'iPhone &amp; iPad', 'DOWNLOAD FOR')]


CARDS = [
    ('profile', 'Download all', 'Every photo and video of a profile,', 'found and saved in one click.'),
    ('speed', 'Up to 256 connections', 'Adaptive, resumable downloads that', 'speed up while the server keeps up.'),
    ('convert', 'Built-in converter', 'Convert, cut and combine video,', 'sound, pictures and PDFs offline.'),
    ('video', 'Video and audio', 'YouTube and 1,000+ sites, in the', 'quality you choose, or sound only.'),
    ('torrent', 'BitTorrent built in', 'Magnet links and .torrent files,', 'every piece checked.'),
    ('schedule', 'Queues and scheduler', 'Start at night, cap the speed, set', 'a data budget, then sleep or shut down.'),
]


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    for name, t in THEMES.items():
        (OUT / f'hero-{name}.svg').write_text(hero(t))
        (OUT / f'ribbon-{name}.svg').write_text(ribbon(t))
        (OUT / f'stats-{name}.svg').write_text(stats(t))
        (OUT / f'steps-{name}.svg').write_text(steps(t))
        (OUT / f'convert-{name}.svg').write_text(convert_flow(t))
        (OUT / f'cta-{name}.svg').write_text(cta(t))
        (OUT / f'follow-{name}.svg').write_text(follow(t))
        for key, label, sub in BUTTONS:
            (OUT / f'button-{key}-{name}.svg').write_text(button(t, key, label, sub))
        for i, (key, *text) in enumerate(CARDS):
            (OUT / f'card-{key}-{name}.svg').write_text(card(t, key, *text, num=f'0{i + 1}', delay=i * .6))
    print('Wrote', len(list(OUT.glob('*.svg'))), 'files to', OUT)


if __name__ == '__main__':
    main()
