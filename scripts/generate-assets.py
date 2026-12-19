"""Gera os assets oficiais do ícone Mirror 8 fiel ao desenho de TrayIconService.cs.

Saídas:
  - src/Mirror8.App/Assets/mirror8.ico   (multi-resolução: 16..256 px)
  - docs/assets/mirror8-icon.png         (256x256 RGBA transparente)
  - docs/assets/mirror8-icon.svg         (versão vetorial SVG)
  - installer/wizard-small.bmp           (55x58 BMP 24-bit para Inno Setup)
  - installer/wizard-banner.bmp          (164x314 BMP 24-bit para Inno Setup)
"""

from pathlib import Path
from PIL import Image, ImageDraw, ImageFilter

ROOT = Path(__file__).resolve().parent.parent

ACCENT = (30, 215, 96, 255)      # #1ED760
ACCENT_SOFT = (30, 215, 96, 95)  # anel externo translúcido
BG_CIRCLE = (18, 18, 18, 250)    # #121212
DARK_BASE = (13, 13, 13)         # #0D0D0D
DARK_TINT = (20, 28, 23)         # #141C17


def render_icon(size: int) -> Image.Image:
    """Renderiza o ícone circular ultra-dark com duplo aro '8' usando supersampling 4x."""
    ss = 4
    canvas_size = max(size * ss, 256)
    scale = canvas_size / 32.0

    img = Image.new("RGBA", (canvas_size, canvas_size), (0, 0, 0, 0))
    draw = ImageDraw.Draw(img)

    # Fundo circular ultra-dark
    draw.ellipse([1 * scale, 1 * scale, 31 * scale, 31 * scale], fill=BG_CIRCLE)

    # Anel externo translúcido (#1ED760) composto corretamente sobre o disco escuro
    outer_layer = Image.new("RGBA", (canvas_size, canvas_size), (0, 0, 0, 0))
    outer_draw = ImageDraw.Draw(outer_layer)
    outer_width = max(1, round(1.6 * scale))
    outer_draw.ellipse(
        [2.2 * scale, 2.2 * scale, 29.8 * scale, 29.8 * scale],
        outline=ACCENT_SOFT,
        width=outer_width,
    )
    img = Image.alpha_composite(img, outer_layer)
    draw = ImageDraw.Draw(img)

    # Duplo aro "8" espelhado (mesmas proporções de TrayIconService.cs)
    glyph_width = max(1, round(2.6 * scale))
    draw.ellipse(
        [10.5 * scale, 6.5 * scale, 21.5 * scale, 16.0 * scale],
        outline=ACCENT,
        width=glyph_width,
    )
    draw.ellipse(
        [9.5 * scale, 15.0 * scale, 22.5 * scale, 25.5 * scale],
        outline=ACCENT,
        width=glyph_width,
    )

    return img.resize((size, size), Image.Resampling.LANCZOS)


def write_svg(path: Path) -> None:
    svg = """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 32 32" width="256" height="256" role="img" aria-label="Mirror 8">
  <circle cx="16" cy="16" r="15" fill="#121212" />
  <circle cx="16" cy="16" r="13.8" fill="none" stroke="#1ED760" stroke-opacity="0.37" stroke-width="1.6" />
  <ellipse cx="16" cy="11.25" rx="5.5" ry="4.75" fill="none" stroke="#1ED760" stroke-width="2.6" />
  <ellipse cx="16" cy="20.25" rx="6.5" ry="5.25" fill="none" stroke="#1ED760" stroke-width="2.6" />
</svg>
"""
    path.write_text(svg, encoding="utf-8", newline="\n")


def render_wizard_small(icon_img: Image.Image) -> Image.Image:
    """55x58 BMP 24-bit (fundo escuro #121212 com ícone centralizado)."""
    w, h = 55, 58
    canvas = Image.new("RGBA", (w, h), (*BG_CIRCLE[:3], 255))
    icon = icon_img.resize((44, 44), Image.Resampling.LANCZOS)
    canvas.alpha_composite(icon, ((w - 44) // 2, (h - 44) // 2))
    return canvas.convert("RGB")


def render_wizard_banner(icon_img: Image.Image) -> Image.Image:
    """164x314 BMP 24-bit (gradiente Ultra-Dark Studio + brilho sutil #1ED760 + ícone)."""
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
    gdraw.ellipse([cx - 58, cy - 58, cx + 58, cy + 58], fill=(30, 215, 96, 52))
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
            fill=(30, 215, 96, 110 if i in (3, 5) else 65),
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

    master = render_icon(256)

    # 1. Ícone multi-resolução .ico para .exe, janela WPF, instalador e janela de setup
    ico_sizes = [(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)]
    ico_images = [render_icon(s[0]) for s in ico_sizes]
    ico_path = app_assets / "mirror8.ico"
    ico_images[-1].save(ico_path, format="ICO", sizes=ico_sizes, append_images=ico_images[:-1])

    # 2. PNG 256x256 para README no GitHub e reuso
    png_path = docs_assets / "mirror8-icon.png"
    master.save(png_path, format="PNG")

    # 3. SVG vetorial fiel
    svg_path = docs_assets / "mirror8-icon.svg"
    write_svg(svg_path)

    # 4. BMPs para Inno Setup 6 (modern wizard)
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
