# Tile & Grid System Specification

## Basic Settings

| Item | Value | Note |
|---|---|---|
| Tile Image Size | **64x64 px** | RGBA, transparent background |
| Pixels Per Unit (PPU) | **64** | 1 tile = 1 Unity unit |
| Grid Cell Size | **1 x 1** | Unity Tilemap default grid |
| Camera | **Orthographic** | size = 10 |
| View Style | **2D top-down orthographic grid + Pseudo-3D sprites (3/4 view)** | Stardew Valley style |
| Rendering | **Y-sort** | Characters walk behind upper portion of buildings |

## Character

| Item | Value |
|---|---|
| Sprite Size | 150x162 px (sheet: 750x648, 5 cols x 4 rows) |
| PPU | 100 |
| Size Relative to Tile | ~1.5 x 1.6 tiles |
| Management | 1 sprite sheet per character |

## Camera Visible Area (Orthographic Size = 10)

| Resolution | Horizontal (tiles) | Vertical (tiles) |
|---|---|---|
| 1920x1080 (16:9) | ~35.6 | 20 |
| 1080x1920 (9:16, mobile portrait) | ~11.25 | 20 |

## 64x64 Tile Size Rationale

1. **GPU Optimization**: Power of 2 (2^6), efficient texture memory alignment
2. **Detail vs Performance Balance**: 32px lacks detail, 128px is excessive for mobile memory
3. **PPU Mapping Convenience**: PPU=64 -> 1 tile = 1 unit for intuitive coordinate calculation
4. **Atlas Efficiency**: 256 tiles at 64x64 = fits in a single 1024x1024 atlas

## Facility/Object Sprite Specification

**Rules:**
- All facilities are created in **NxM tile** units
- Pixel width = tile count x 64px
- No width/height restrictions
- **Footprint (collision) and sprite size are separate:**
  - Footprint: base tiles that are impassable
  - Sprite: can extend above footprint for roof/height
  - Characters walk behind the upper portion via Y-sort rendering

**Examples:**

| Facility | Footprint (tiles) | Sprite Size (tiles) | Sprite Pixels |
|---|---|---|---|
| Fence | 1x1 | 1x1 | 64x64 |
| Long Fence | 5x1 | 5x1 | 320x64 |
| Well | 2x2 | 2x2 | 128x128 |
| Glasshouse | 2x2 | 2x3 | 128x192 |
| Large Barn | 5x2 | 5x3 | 320x192 |
| Main Building | 3x3 | 3x4 | 192x256 |
