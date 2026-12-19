"""Gera o ICO, o PNG e as imagens do instalador a partir do SVG Eco.

Requer Pillow, Playwright e Microsoft Edge apenas para regenerar os assets.
"""

from io import BytesIO
from pathlib import Path

from PIL import Image, ImageDraw, ImageFilter
from playwright.sync_api import sync_playwright

ROOT = Path(__file__).resolve().parent.parent
DARK_BASE = (13, 13, 13)
DARK_TINT = (19, 30, 29)
MINT = (100, 220, 184)


def render_icon(path: Path) -> Image.Image:
    """Rasteriza o SVG em 4× para preservar os segmentos diagonais."""
    with sync_playwright() as playwright:
        browser = playwright.chromium.launch(channel="msedge")
        page = browser.new_page(viewport={"width": 1024, "height": 1024})
        page.set_content('<style>body{margin:0} svg{width:100%;height:100%}</style>'
                         + path.read_text(encoding="utf-8"))
        data = page.screenshot(omit_background=True)
        browser.close()
    return Image.open(BytesIO(data)).convert("RGBA")


def render_wizard_small(icon_img: Image.Image) -> Image.Image:
    """55x58 BMP 24-bit (fundo escuro #121212 com ícone centralizado)."""
    w, h = 55, 58
    canvas = Image.new("RGBA", (w, h), (18, 18, 18, 255))
    icon = icon_img.resize((44, 44), Image.Resampling.LANCZOS)
    canvas.alpha_composite(icon, ((w - 44) // 2, (h - 44) // 2))
    return canvas.convert("RGB")


def render_wizard_banner(icon_img: Image.Image) -> Image.Image:
    """164x314 BMP 24-bit (gradiente Ultra-Dark Studio + brilho sutil menta + ícone)."""
    w, h = 164, 314
    canvas = Image.new("RGBA", (w, h), (*DARK_BASE, 255))
    px = canvas.load()

    for y in range(h):
        t = y / (h - 1)
        r = round(DARK_BASE[0] + (DARK_TINT[0] - DARK_BASE[0]) * t)
        g = round(DARK_BASE[1] + (DARK_TINT[1] - DARK_BASE[1]) * t)
        b = round(DARK_BASE[2] + (DARK_TINT[2] - DARK_BASE[2]) * t)
        for x in range(w):
            px[x, y] = (r, g, b, 255)

    # Glow suave verde atrás do ícone
    glow = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    gdraw = ImageDraw.Draw(glow)
    icon_size = 92
    cx = w // 2
    cy = 132
    gdraw.ellipse([cx - 58, cy - 58, cx + 58, cy + 58], fill=(*MINT, 52))
    glow = glow.filter(ImageFilter.GaussianBlur(24))
    canvas = Image.alpha_composite(canvas, glow)

    # Linha vertical sutil à direita (separador especular)
    line_draw = ImageDraw.Draw(canvas)
    line_draw.line([(w - 1, 0), (w - 1, h)], fill=(255, 255, 255, 36), width=1)
    # Detalhe minimalista de onda sonora abaixo do ícone
    bar_heights = [6, 12, 18, 24, 14, 22, 16, 10, 6]
    start_x = cx - ((len(bar_heights) - 1) * 7) // 2
    bar_cy = 216
    for i, bh in enumerate(bar_heights):
        bx = start_x + i * 7
        line_draw.rounded_rectangle(
            [bx - 1.5, bar_cy - bh // 2, bx + 1.5, bar_cy + bh // 2],
            radius=2,
            fill=(*MINT, 110 if i in (3, 5) else 65),
        )

    icon = icon_img.resize((icon_size, icon_size), Image.Resampling.LANCZOS)
    canvas.alpha_composite(icon, (cx - icon_size // 2, cy - icon_size // 2))
    return canvas.convert("RGB")


def main() -> None:
    app_assets = ROOT / "src" / "Mirror8.App" / "Assets"
    docs_assets = ROOT / "docs" / "assets"
    installer_dir = ROOT / "installer"

    app_assets.mkdir(parents=True, exist_ok=True)
    docs_assets.mkdir(parents=True, exist_ok=True)
    installer_dir.mkdir(parents=True, exist_ok=True)

    svg_path = docs_assets / "mirror8-icon.svg"
    master = render_icon(svg_path)

    # 1. Ícone multi-resolução .ico para .exe, janela WPF, instalador e janela de setup
    ico_sizes = [(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)]
    ico_images = [master.resize(size, Image.Resampling.LANCZOS) for size in ico_sizes]
    ico_path = app_assets / "mirror8.ico"
    ico_images[-1].save(ico_path, format="ICO", sizes=ico_sizes, append_images=ico_images[:-1])

    # 2. PNG 256x256 para README no GitHub e reuso
    png_path = docs_assets / "mirror8-icon.png"
    ico_images[-1].save(png_path, format="PNG")

    # 3. BMPs para Inno Setup 6 (modern wizard)
    small_path = installer_dir / "wizard-small.bmp"
    render_wizard_small(master).save(small_path, format="BMP")

    banner_path = installer_dir / "wizard-banner.bmp"
    render_wizard_banner(master).save(banner_path, format="BMP")

    print(f"OK ico={ico_path} ({ico_path.stat().st_size} B)")
    print(f"OK png={png_path} ({png_path.stat().st_size} B)")
    print(f"OK svg={svg_path} ({svg_path.stat().st_size} B)")
    print(f"OK small={small_path} ({small_path.stat().st_size} B)")
    print(f"OK banner={banner_path} ({banner_path.stat().st_size} B)")


if __name__ == "__main__":
    main()
