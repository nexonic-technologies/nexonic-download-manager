#!/usr/bin/env python3
"""Draw the animated README artwork in docs/img/readme/ (light and dark copies of each picture).

Plain SVG with CSS animation, so GitHub shows it in the README without scripts. Colours follow the Nexonic
Technologies website (ink, indigo, orange) and the app icon (blue, cyan). Run: python3 scripts/make-readme-art.py
"""
from pathlib import Path

OUT = Path(__file__).resolve().parent.parent / 'docs/img/readme'
SANS = "Inter, -apple-system, 'Segoe UI', Roboto, Helvetica, Arial, sans-serif"
SERIF = "Fraunces, Georgia, 'Times New Roman', serif"
MONO = "'SF Mono', Menlo, Consolas, 'Liberation Mono', monospace"

THEMES = {
    'light': dict(bg='#ffffff', card='#f6f7fb', line='#e4e6ef', ink='#16171c', soft='#5b5f6e', faint='#9ca0ae',
                  indigo='#3730a3', blue='#1a2bf0', cyan='#0fb5cc', orange='#e0571b', track='#e9ebf3',
                  grid='#3730a3', grid_op='0.07', chip='#ffffff', tape1='#16171c', tape2='#3730a3', tape_txt='#ffffff'),
    'dark': dict(bg='#0d1117', card='#161b22', line='#262c36', ink='#f2f3f7', soft='#a3a9b8', faint='#6b7280',
                 indigo='#8b85ff', blue='#5b6cff', cyan='#49ebfe', orange='#ff7a3d', track='#21262d',
                 grid='#8b85ff', grid_op='0.10', chip='#0d1117', tape1='#1f2433', tape2='#3730a3', tape_txt='#f2f3f7'),
}

BASE_CSS = """
@media (prefers-reduced-motion: reduce) { * { animation: none !important; } }
.rise { opacity: 0; animation: rise .9s cubic-bezier(.2,.7,.2,1) forwards; }
@keyframes rise { from { opacity: 0; transform: translateY(14px); } to { opacity: 1; transform: none; } }
.fade { opacity: 0; animation: fade 1s ease forwards; }
@keyframes fade { to { opacity: 1; } }
"""


def svg(w, h, body, css, title):
    return (f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {w} {h}" width="{w}" height="{h}" role="img" '
            f'aria-label="{title}"><title>{title}</title><style>{BASE_CSS}{css}</style>{body}</svg>\n')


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
    # The download card: eight connection lanes filling at their own pace.
    lanes = []
    for i in range(8):
        y = 196 + i * 13
        dur = 2.6 + (i * 0.37) % 1.6
        lanes.append(f'<rect x="704" y="{y}" width="404" height="7" rx="3.5" fill="{t["track"]}"/>'
                     f'<rect x="704" y="{y}" width="404" height="7" rx="3.5" fill="url(#lane)" class="lane" '
                     f'style="animation-duration:{dur:.2f}s;animation-delay:{i*.18:.2f}s"/>')
    speeds = ['48.2', '51.7', '49.9', '53.4']
    speed_txt = ''.join(f'<text x="1108" y="166" text-anchor="end" font-family="{MONO}" font-size="15" font-weight="600" '
                        f'fill="{t["indigo"]}" class="spd" style="animation-delay:{i*1.5:.1f}s">{s} MB/s</text>'
                        for i, s in enumerate(speeds))
    body = f'''
<defs>
  <linearGradient id="lane" x1="0" x2="1"><stop offset="0" stop-color="{t['blue']}"/><stop offset="1" stop-color="{t['cyan']}"/></linearGradient>
  <linearGradient id="glow" x1="0" x2="1" y1="0" y2="1"><stop offset="0" stop-color="{t['blue']}" stop-opacity=".16"/><stop offset="1" stop-color="{t['orange']}" stop-opacity=".10"/></linearGradient>
  <filter id="soft" x="-20%" y="-20%" width="140%" height="140%"><feGaussianBlur stdDeviation="30"/></filter>
</defs>
<rect width="{w}" height="{h}" rx="24" fill="{t['bg']}"/>
<ellipse cx="900" cy="250" rx="300" ry="190" fill="url(#glow)" filter="url(#soft)" class="breathe"/>
{lines}
<text x="72" y="112" font-family="{SANS}" font-size="14" font-weight="700" letter-spacing="2.4" fill="{t['orange']}" class="rise">FREE · OPEN SOURCE · NO ADS</text>
<text x="72" y="182" font-family="{SANS}" font-size="54" font-weight="800" letter-spacing="-1.4" fill="{t['ink']}" class="rise" style="animation-delay:.15s">Nexonic Download</text>
<text x="72" y="248" font-family="{SERIF}" font-style="italic" font-size="62" font-weight="600" fill="{t['indigo']}" class="rise" style="animation-delay:.3s">Manager</text>
<path d="M74 262 C150 252 230 254 300 260" fill="none" stroke="{t['orange']}" stroke-width="5" stroke-linecap="round" pathLength="100" class="draw"/>
<text font-family="{SANS}" font-size="19" fill="{t['soft']}" class="rise" style="animation-delay:.55s"><tspan x="72" y="310">Faster, resumable downloads, every video and photo</tspan><tspan x="72" y="338">of a profile in one click, and a built-in converter.</tspan></text>
{''.join(chip_svg)}
<g class="rise" style="animation-delay:.45s">
  <rect x="672" y="92" width="468" height="316" rx="20" fill="{t['card']}" stroke="{t['line']}"/>
  <circle cx="700" cy="118" r="5.5" fill="#ff5f57"/><circle cx="718" cy="118" r="5.5" fill="#febc2e"/><circle cx="736" cy="118" r="5.5" fill="#28c840"/>
  <text x="704" y="166" font-family="{SANS}" font-size="17" font-weight="700" fill="{t['ink']}">ubuntu-24.04-desktop.iso</text>
  {speed_txt}
  <text x="704" y="186" font-family="{SANS}" font-size="13" fill="{t['faint']}">8 of up to 256 connections · resumable</text>
  {''.join(lanes)}
  <rect x="704" y="318" width="404" height="1" fill="{t['line']}"/>
  <g font-family="{SANS}" font-size="14">
    <circle cx="712" cy="346" r="5" fill="{t['cyan']}" class="blink"/><text x="726" y="351" fill="{t['soft']}">clip.mkv → MP4 (H.265)</text>
    <text x="1108" y="351" text-anchor="end" fill="{t['faint']}">Converter</text>
    <circle cx="712" cy="378" r="5" fill="{t['orange']}" class="blink" style="animation-delay:.6s"/><text x="726" y="383" fill="{t['soft']}">@studio · 214 photos and videos</text>
    <text x="1108" y="383" text-anchor="end" fill="{t['faint']}">Download all</text>
  </g>
</g>'''
    css = lcss + f"""
.draw {{ stroke-dasharray: 100; stroke-dashoffset: 100; animation: draw 1.1s .75s ease forwards; }}
@keyframes draw {{ to {{ stroke-dashoffset: 0; }} }}
.lane {{ transform-box: fill-box; transform-origin: left; transform: scaleX(0); animation: lane 3s ease-in-out infinite alternate; }}
@keyframes lane {{ 0% {{ transform: scaleX(.08); }} 100% {{ transform: scaleX(1); }} }}
.spd {{ opacity: 0; animation: spd 6s infinite; }}
@keyframes spd {{ 0%, 24% {{ opacity: 1; }} 25%, 100% {{ opacity: 0; }} }}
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


def card(t, key, title, line1, line2):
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
<clipPath id="cc"><rect x="1" y="1" width="{w-2}" height="{h-2}" rx="20"/></clipPath></defs>
<rect x="1" y="1" width="{w-2}" height="{h-2}" rx="20" fill="{t['card']}"/>
<rect x="0" y="0" width="{w}" height="4" fill="url(#accent)" clip-path="url(#cc)"/>
<rect x="1" y="1" width="{w-2}" height="{h-2}" rx="20" fill="none" stroke="{t['line']}"/>
<g>{art}</g>
<text x="38" y="160" font-family="{SANS}" font-size="21" font-weight="800" letter-spacing="-.3" fill="{t['ink']}">{title}</text>
<text font-family="{SANS}" font-size="14.5" fill="{t['soft']}"><tspan x="38" y="186">{line1}</tspan><tspan x="38" y="206">{line2}</tspan></text>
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
"""
    return svg(w, h, body, css, f'{title}: {line1} {line2}')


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
        for key, *text in CARDS:
            (OUT / f'card-{key}-{name}.svg').write_text(card(t, key, *text))
    print('Wrote', len(list(OUT.glob('*.svg'))), 'files to', OUT)


if __name__ == '__main__':
    main()
