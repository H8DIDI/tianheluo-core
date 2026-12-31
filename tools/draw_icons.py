"""按 THL.Host/IconSet.cs 里的路径画功能区图标样图（浅色、深色各一张，实际 32 和 16 像素）。用法：python tools/draw_icons.py out.png"""
import pathlib, re, sys
from playwright.sync_api import sync_playwright

root = pathlib.Path(__file__).resolve().parent.parent
arts = re.findall(r'\["([\w-]+)"\] = new\("([^"]*)", "([^"]*)"(, true)?\)', (root / "THL.Host/IconSet.cs").read_text(encoding="utf-8"))
names = dict(re.findall(r'I\("([\w-]+)", "([^"]+)"', (root / "THL.Host/Preset.cs").read_text(encoding="utf-8")))
names["ai-port"] = "AI 端口"


def svg(ink, acc, warn, px, dark):
    w = 1.5 if px <= 20 else 1.25
    i, a = ("#E6E9EE", "#3B9BFF") if dark else ("#1D232B", "#006EDC")
    if warn:
        a = "#D9650A"
    paths = "".join(f'<path d="{d}" stroke="{c}"/>' for d, c in ((ink, i), (acc, a)))
    return f'<svg width="{px}" height="{px}" viewBox="0 0 16 16" fill="none" stroke-width="{w}" stroke-linecap="round" stroke-linejoin="round">{paths}</svg>'


def panel(dark):
    bg, fg = ("#14141A", "#E6E9EE") if dark else ("#FFFFFF", "#1D232B")
    cells = "".join(
        f'<div class="c">{svg(i, a, w, 32, dark)}<span>{names.get(k, k)}</span>{svg(i, a, w, 16, dark)}</div>' for k, i, a, w in arts if k in names)
    return f'<div class="p" style="background:{bg};color:{fg}">{cells}</div>'


html = ('<meta charset="utf-8"><style>body{margin:0;width:760px;font:12px "Microsoft YaHei UI","WenQuanYi Zen Hei",sans-serif}'
        '.p{display:grid;grid-template-columns:repeat(4,1fr);padding:10px}.c{display:flex;align-items:center;gap:8px;height:40px}.c span{flex:1}.c svg:last-child{margin-right:22px}</style>'
        + panel(False) + panel(True))
with sync_playwright() as p:
    b = p.chromium.launch()
    page = b.new_page(viewport={"width": 760, "height": 100}, device_scale_factor=2)
    page.set_content(html)
    page.screenshot(path=sys.argv[1], full_page=True)
    b.close()
