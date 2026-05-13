"""Repair broken sprite-Multiple .meta indentation for 5 Facility PNGs.

The originals were committed with a broken YAML structure where each sprite
list item used `- rect:` directly (instead of `- serializedVersion: 2` with
`rect:` as a nested key) and the sibling fields landed at the wrong indent.
Unity ignored the spriteSheet entirely, dropped the original GUID, and
re-imported with a fresh GUID. This invalidated the .anim references.

This script reformats each sprite entry to the canonical layout used by every
other Facility .meta in the project, preserving names, sprite IDs, and
internal IDs verbatim. After running, Unity must reimport the assets.
"""

import re
import sys
from pathlib import Path

SPRITE_PATTERN = re.compile(
    r"^  - rect:\n"
    r"      serializedVersion: 2\n"
    r"      x: (-?\d+)\n"
    r"      y: (-?\d+)\n"
    r"      width: (-?\d+)\n"
    r"      height: (-?\d+)\n"
    r"    alignment: (-?\d+)\n"
    r"    pivot: (\{[^}]*\})\n"
    r"    border: (\{[^}]*\})\n"
    r"    outline: \[\]\n"
    r"    physicsShape: \[\]\n"
    r"    tessellationDetail: -1\n"
    r"    name: ([^\n]+)\n"
    r"    spriteID: ([^\n]*)\n"
    r"    internalID: (-?\d+)\n"
    r"    vertices: \[\]\n"
    r"    indices: ?\n"
    r"    edges: \[\]\n"
    r"    weights: \[\]\n",
    re.MULTILINE,
)


def fix_meta(path: Path) -> int:
    content = path.read_text(encoding="utf-8")
    sprites = []

    def replace(m: re.Match) -> str:
        x, y, w, h, alignment, pivot, border, name, sprite_id, internal_id = m.groups()
        sprites.append((name, internal_id))
        return (
            "    - serializedVersion: 2\n"
            f"      name: {name}\n"
            "      rect:\n"
            "        serializedVersion: 2\n"
            f"        x: {x}\n"
            f"        y: {y}\n"
            f"        width: {w}\n"
            f"        height: {h}\n"
            f"      alignment: {alignment}\n"
            f"      pivot: {pivot}\n"
            f"      border: {border}\n"
            "      outline: []\n"
            "      physicsShape: []\n"
            "      tessellationDetail: -1\n"
            "      bones: []\n"
            f"      spriteID: {sprite_id}\n"
            f"      internalID: {internal_id}\n"
            "      vertices: []\n"
            "      indices: \n"
            "      edges: []\n"
            "      weights: []\n"
        )

    new_content = SPRITE_PATTERN.sub(replace, content)

    if sprites:
        table = "    nameFileIdTable:\n" + "".join(
            f"      {name}: {iid}\n" for name, iid in sprites
        )
        new_content = new_content.replace("    nameFileIdTable: {}\n", table)

        id_table = "  internalIDToNameTable:\n" + "".join(
            f"  - first:\n      213: {iid}\n    second: {name}\n"
            for name, iid in sprites
        )
        new_content = new_content.replace("  internalIDToNameTable: []\n", id_table)

    path.write_text(new_content, encoding="utf-8")
    return len(sprites)


if __name__ == "__main__":
    targets = [
        "FS1/Assets/Resources/Art/Facility/Facility_Deco_IceFishing.png.meta",
        "FS1/Assets/Resources/Art/Facility/Facility_Deco_NeolttwigiSheep.png.meta",
        "FS1/Assets/Resources/Art/Facility/Facility_Deco_NewYearBalloon.png.meta",
        "FS1/Assets/Resources/Art/Facility/Facility_Deco_RiceCakeSoupIronPot.png.meta",
        "FS1/Assets/Resources/Art/Facility/Facility_Deco_ShieldKite.png.meta",
    ]
    for t in targets:
        p = Path(t)
        if not p.exists():
            print(f"{t}: missing")
            continue
        n = fix_meta(p)
        print(f"{p.name}: fixed {n} sprites")
