#!/usr/bin/env python3
"""Génère les icônes publiques de l'installateur et du désinstallateur.

Deux icônes volontairement très différentes l'une de l'autre, et
différentes de l'icône de l'application elle-même :

- installateur  : carré arrondi dégradé violet -> cyan, flèche blanche
  descendante vers un socle (télécharger / installer) ;
- désinstallateur : disque sombre bordé d'orange, croix orange
  (retirer / supprimer).

Aucune marque du laboratoire n'apparaît dans ces icônes publiques.
Usage : python3 make_icons.py [dossier_sortie]
Par défaut, écrit dans ../InstallLauncher/Assets et
../UninstallLauncher/Assets.
"""

from __future__ import annotations

import sys
from pathlib import Path

from PIL import Image, ImageDraw

SIZES = [(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)]
SS = 4  # supersampling pour des bords propres


def lerp(a: tuple[int, int, int], b: tuple[int, int, int], t: float) -> tuple[int, int, int]:
    return tuple(round(a[i] + (b[i] - a[i]) * t) for i in range(3))


def installer_image(size: int = 256) -> Image.Image:
    s = size * SS
    img = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    # Dégradé diagonal violet électrique -> cyan.
    violet = (124, 58, 237)
    cyan = (34, 211, 238)
    grad = Image.new("RGB", (s, s))
    px = grad.load()
    for y in range(s):
        for x in range(s):
            px[x, y] = lerp(violet, cyan, (x + y) / (2 * s))
    mask = Image.new("L", (s, s), 0)
    md = ImageDraw.Draw(mask)
    margin = int(s * 0.04)
    md.rounded_rectangle(
        [margin, margin, s - margin, s - margin],
        radius=int(s * 0.22),
        fill=255,
    )
    img.paste(grad, (0, 0), mask)
    d = ImageDraw.Draw(img)
    white = (255, 255, 255, 255)
    cx = s // 2
    # Flèche descendante.
    shaft_w = int(s * 0.11)
    top = int(s * 0.16)
    shaft_bottom = int(s * 0.52)
    d.rounded_rectangle(
        [cx - shaft_w, top, cx + shaft_w, shaft_bottom],
        radius=shaft_w,
        fill=white,
    )
    head_half = int(s * 0.24)
    head_top = int(s * 0.44)
    head_bottom = int(s * 0.72)
    d.polygon(
        [(cx - head_half, head_top), (cx + head_half, head_top), (cx, head_bottom)],
        fill=white,
    )
    # Socle (plateau d'installation).
    tray_y = int(s * 0.80)
    tray_h = int(s * 0.07)
    tray_half = int(s * 0.30)
    d.rounded_rectangle(
        [cx - tray_half, tray_y, cx + tray_half, tray_y + tray_h],
        radius=tray_h // 2,
        fill=white,
    )
    return img.resize((size, size), Image.LANCZOS)


def uninstaller_image(size: int = 256) -> Image.Image:
    s = size * SS
    img = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    margin = int(s * 0.05)
    # Disque sombre, bordure orange : forme et couleurs opposées à
    # l'installateur (carré violet-cyan).
    d.ellipse(
        [margin, margin, s - margin, s - margin],
        fill=(30, 32, 44, 255),
        outline=(249, 115, 22, 255),
        width=int(s * 0.055),
    )
    orange = (249, 115, 22, 255)
    inset = int(s * 0.30)
    width = int(s * 0.11)
    d.line([inset, inset, s - inset, s - inset], fill=orange, width=width)
    d.line([s - inset, inset, inset, s - inset], fill=orange, width=width)
    # Arrondir les extrémités de la croix.
    r = width // 2
    for x, y in [(inset, inset), (s - inset, inset), (inset, s - inset), (s - inset, s - inset)]:
        d.ellipse([x - r, y - r, x + r, y + r], fill=orange)
    return img.resize((size, size), Image.LANCZOS)


def save_ico(img: Image.Image, path: Path) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    img.save(path, format="ICO", sizes=SIZES)


def main() -> int:
    here = Path(__file__).resolve().parent
    if len(sys.argv) > 1:
        out = Path(sys.argv[1])
        installer_path = out / "installer.ico"
        uninstaller_path = out / "uninstaller.ico"
    else:
        installer_path = here.parent / "InstallLauncher" / "Assets" / "installer.ico"
        uninstaller_path = here.parent / "UninstallLauncher" / "Assets" / "uninstaller.ico"
    save_ico(installer_image(), installer_path)
    save_ico(uninstaller_image(), uninstaller_path)
    print(installer_path)
    print(uninstaller_path)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
