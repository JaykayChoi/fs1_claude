---
name: Homestead Sea Wave Animation
description: How the Homestead CoastIsometric water tiles animate (wave + foam wash) and how to regenerate their frames
type: reference
---

# Homestead Sea Wave Animation

The 8 water tiles of the Homestead `CoastIsometric` tileset (`tile_11`..`tile_18`)
ship as Unity `AnimatedTile` assets baked from N generated frames per tile. Boundary
tiles (`tile_11`..`tile_14`, sand-adjacent) additionally animate a foam band washing
up onto the sand and receding; the four fully-sea tiles (`tile_15`..`tile_18`) animate
only the water surface (undulation/fade/shimmer layers).

## Regeneration entry points

1. **Generate frames** (python): `tools/python/homestead_sea_wave_frames.py`. Reads
   the current `CoastIsometric` art and writes N PNGs per tile under
   `FS1/Assets/Content/Homestead/Art/Tiles/CoastIsometric/WaveFrames/`. Full mechanics
   (motion layers, toggles, pixel-classification guarantees): module docstring at the
   top of that file.
2. **Bake into Unity** (menu): `FS1 > Homestead Sea Wave Tiles...` — opens a window to
   pick motion-layer toggles / frame count / foam run-up and run the generator, or fires
   headlessly via `unity-cli menu "FS1/Build Homestead Sea Wave Tiles (Headless)"` (build
   step only; frames must already exist on disk). Full mechanics (GUID-preserving
   AnimatedTile bake, importer enforcement, scene Tilemap refresh, frame-count detection):
   class header comment on `HomesteadSeaWaveAnimatedTileBuilder`
   (`FS1/Assets/Scripts/Editor/Menus/HomesteadSeaWaveAnimatedTileBuilder.cs`).

## When to regenerate

Whenever the source `CoastIsometric` tile art changes, or the motion parameters
(frame count, foam run-up amplitude, which motion layers are active) need tuning.
Run step 1 (or let the window's "Generate & Build" button run both steps), then step 2
if not already chained. The frame rate is designer-tunable via
`HomesteadConfig.seaWaveFrameRate`, not the generator/builder.
