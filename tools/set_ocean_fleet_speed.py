#!/usr/bin/env python3
"""Set the ocean fleet speed (tiles/sec) consistently across client, server, and test.

OceanFleetSpeed is mirrored in THREE places that MUST stay identical. A client/server
drift makes fleet positions and ETAs disagree, firing the OceanSceneManager divergence
fallback. This script changes all three at once so they never drift:

  1. client  FS1/Assets/Scripts/Core/Ocean/OceanConstants.cs            (const ... = Nf)
  2. server  go/lobbyd/genv/fleet.go                                    (const ... float64 = N)
  3. test    FS1/Assets/Scripts/Editor/Diagnostics/RunFleetStoreTests.cs (assert == Nf)

Usage:
  python tools/set_ocean_fleet_speed.py            # show the current values (and sync status)
  python tools/set_ocean_fleet_speed.py 1          # set to 1
  python tools/set_ocean_fleet_speed.py 2.5        # set to 2.5
  python tools/set_ocean_fleet_speed.py --dry-run 5

After changing:
  - Online play: the go const is compiled in, so RESTART lobbyd to pick it up.
  - Offline (Steam/LocalBackend) reads the client const directly — no restart needed.
  - Verify the client guard: unity-cli menu "FS1/Test/Run FleetStore Tests".
"""
import argparse
import re
import sys
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[1]

# (label, repo-relative path, regex with named pre/val/post groups, language).
# `val` captures only the bare number; the `f` suffix (C#) or nothing (Go) is in `post`.
TARGETS = [
    ("client const", "FS1/Assets/Scripts/Core/Ocean/OceanConstants.cs",
     re.compile(r"(?P<pre>public const float OceanFleetSpeed\s*=\s*)(?P<val>[0-9]*\.?[0-9]+)(?P<post>f\s*;)"),
     "cs"),
    ("server const", "go/lobbyd/genv/fleet.go",
     re.compile(r"(?P<pre>const OceanFleetSpeed float64\s*=\s*)(?P<val>[0-9]*\.?[0-9]+)(?P<post>)"),
     "go"),
    ("guard test", "FS1/Assets/Scripts/Editor/Diagnostics/RunFleetStoreTests.cs",
     re.compile(r"(?P<pre>FleetStore\.OceanFleetSpeedDefault,\s*)(?P<val>[0-9]*\.?[0-9]+)(?P<post>f)"),
     "cs"),
]


def number(value, kind):
    """Format the bare numeric literal per language. Go keeps a ".0" on integers to
    match the existing float64 style; C# integers stay bare (the `f` suffix is separate)."""
    is_int = value == int(value)
    if kind == "go":
        return f"{int(value)}.0" if is_int else f"{value:g}"
    return f"{int(value)}" if is_int else f"{value:g}"


def locate():
    """Read each file and find its single OceanFleetSpeed literal. Aborts if any file is
    missing or does not contain exactly one match (so a renamed/duplicated site is caught
    instead of silently skipped)."""
    plans = []
    for label, rel, rx, kind in TARGETS:
        path = REPO_ROOT / rel
        if not path.exists():
            sys.exit(f"ERROR: {label}: file not found: {path}")
        # newline="" disables universal-newline translation so the file's existing
        # line endings (LF for go, CRLF for the Unity C# files) are preserved on write
        # — otherwise a round-trip would rewrite every line and produce a noisy diff.
        text = path.read_text(encoding="utf-8", newline="")
        matches = list(rx.finditer(text))
        if len(matches) != 1:
            sys.exit(f"ERROR: {label}: expected exactly 1 OceanFleetSpeed literal in "
                     f"{rel}, found {len(matches)}.")
        plans.append((label, path, rel, text, matches[0], kind))
    return plans


def main():
    ap = argparse.ArgumentParser(description="Sync OceanFleetSpeed across client/server/test.")
    ap.add_argument("value", nargs="?", help="new speed in tiles/sec (e.g. 1 or 2.5). Omit to just show current.")
    ap.add_argument("--dry-run", action="store_true", help="print the planned changes without writing.")
    args = ap.parse_args()

    plans = locate()

    if args.value is None:
        print("Current OceanFleetSpeed:")
        for label, _p, rel, _t, m, _k in plans:
            print(f"  {label:<13}= {m.group('val'):<6} ({rel})")
        in_sync = len({float(m.group('val')) for _l, _p, _r, _t, m, _k in plans}) == 1
        print("\n[ok] all three in sync." if in_sync else "\n[WARN] DRIFT — values are not identical!")
        return 0 if in_sync else 1

    try:
        value = float(args.value)
    except ValueError:
        sys.exit(f"ERROR: '{args.value}' is not a number.")
    if value <= 0:
        sys.exit(f"ERROR: speed must be > 0 (got {value:g}).")

    print(f"Setting OceanFleetSpeed -> {value:g} tiles/sec\n")
    changed = False
    for label, path, rel, text, m, kind in plans:
        new_full = m.group("pre") + number(value, kind) + m.group("post")
        if new_full == m.group(0):
            print(f"  {label:<13}{rel}\n        (already {m.group('val')})")
            continue
        changed = True
        print(f"  {label:<13}{rel}\n        {m.group(0).strip()}  ->  {new_full.strip()}")
        if not args.dry_run:
            path.write_text(text[:m.start()] + new_full + text[m.end():],
                            encoding="utf-8", newline="")

    if args.dry_run:
        print("\n(dry-run: nothing written)")
    elif changed:
        print("\n[ok] Updated client + server + test.")
        print("  - Online play: restart lobbyd to apply the new server const.")
        print('  - Verify client: unity-cli menu "FS1/Test/Run FleetStore Tests".')
    else:
        print("\nNothing to change.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
