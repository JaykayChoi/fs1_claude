---
name: Art Rules
description: FS1 art style, sprite spec, asset pipeline, and references
type: reference
---

# Art Rules

## Art Style

- **View**: 2D QuarterView (isometric) — buildings show roof AND front wall on a 2:1 diamond grid
- **Reference games**: Hay Day, classic isometric farm-sim
- **Tone**: Cute, hand-painted, soft pastel colors
- **Archived TopDown**: the previous rectangular grid style is preserved under `*TopDown.cs` files + `IslandScene.unity` only. Do NOT author new assets in TopDown style.

## Tile Spec

- Tile: 64x64 px, PPU=64 (1 tile = 1 Unity unit)
- Grid: **Isometric** (`cellSize = (1, 0.5, 1)`, 2:1 diamond)
- Full spec: `tile_grid_system.md` (`.claude/memory/`)

## Character Spec

- Sprite sheet: 1 sheet per character
- Frame size: 150x162 px, PPU=200
- Mari sheet: 750x648 (5 cols x 4 rows, 19 frames)
- Animation order: idle(3) → walk(6) → walk_back(6) → touch(4)

## Facility/Object Spec

- All facilities: **NxM tile** units (CMS `Width × Height` = footprint cells = collision cells)

## Island Art Pipeline (AI-Generated)

Two-stage AI-assisted pipeline:

1. **Reference Art Map**: AI generates a detailed island illustration (top-down farm-sim style, NOT used in-game directly)
   - Shows terrain variety, tree/rock placement, elevation, paths, NPC settlements
   - `reference/stardew_valley/` is kept only for feature technique reference (e.g. translucent occlusion), not for view style
2. **Claude Analysis → Feature Map**: Claude analyzes the art to extract region types, object densities, elevation
3. **Procedural Generation**: Code uses feature map for tile variants + object spawning

### Ground Tiles
Multiple variants per terrain for natural variety (15+ terrain types). Full spec: `tile_grid_system.md`

### Clearable Objects (Facility System)
Trees, rocks, bushes, tall grass are placed ON TOP of ground tiles as **facilities** (not separate GameObjects).
- Uses existing facility system: footprint/sprite separation, HP, tool interaction
- Player clears with tools (axe, pickaxe, scythe) → flat ground → can build
- Spawn density varies by region (forests 40-60%, meadows 10-20%)
- May regrow on unoccupied tiles over time

### Tree Sprite Sizes

| Tree Type | Width | Height | Note |
|---|---|---|---|
| Palm tree | 192 px | varies | Tight crop, height depends on design |
| Broad-leaf tree | 192 px | varies | Tight crop, height depends on design |
| Pine tree | 128 px | varies | Narrower silhouette, tight crop |

- Width is fixed per type; height is not constrained (tight crop to content)
- All object sprites processed for transparency (white background removed)

### Elevation
4 levels (0=beach, 1=coastal, 2=jungle/grassland, 3=rocky). Slope tiles auto-placed at boundaries. Characters cannot jump.

## AI Image Processing

When using AI-generated images (Gemini, ChatGPT, etc.), **always read** `ai_image_processing.md` first for cropping, background removal, watermark handling, and resizing procedures.

## Asset Folder Structure

Domain-first layout. `Content/` is the umbrella for all Addressables-loaded assets, partitioned by domain.

```
FS1/Assets/
├── Content/                       # Code-loaded via IAssetLoader (Addressables-backed)
│   ├── Shared/                    # Cross-scene assets
│   │   ├── Art/Items/             # HUD resource icons + BuildCatalog cost icons
│   │   └── Config/                # GameConfig
│   ├── Login/                     # LoginScene assets
│   │   └── Art/
│   │       ├── Backgrounds/       # Login background
│   │       └── Icons/             # Social/system buttons (Google/Apple/Facebook/Globe/Settings)
│   ├── Homestead/                 # HomesteadScene assets
│   │   └── Art/
│   │       ├── BoundaryFence/     # Owned-area fence sprites
│   │       ├── Characters/        # Character sprite sheets (Mari etc.)
│   │       ├── Facility/          # Facility + world object sprites (NxM tile, AI-generated)
│   │       ├── FacilityEdit/      # Edit-mode iso overlay textures (GreenIsoBox, RedIsoBox)
│   │       └── Tiles/             # Iso collider tiles + Coast tile catalog
│   └── Ocean/                     # OceanScene assets
│       ├── Art/                   # worldTileset.png, worldShips.png
│       └── Data/                  # worldTilemap.bytes, windsCurrent.bytes, PortDatabase.asset, Ports.csv
├── Editor/
│   └── CmsRawData/                # CMS CSV (Editor-only, excluded from player build)
└── Resources/                     # Static-reference assets — see `client.md` "Asset Folder Policy"
    ├── Art/UI/Icons/              # main-view.uss `url()` HUD icons (event, mail, inven, unfold, extra-menu, construct, ocean, harvest-all, homestead, port-list)
    ├── Config/                    # HomesteadCloudOverlayProfile.asset (Inspector wire-up)
    ├── Data/                      # passability.json (TextAsset, file-system read by ConsoleCommand cheats)
    └── OceanMap/                  # OceanTilemap.mat (Inspector wire-up, paired with `Shaders/OceanTilemap.shader`)
```

Addressables groups are independent of folder paths. Current groups: `Cms`, `Art_Fences`, `Art_Characters`, `Art_Facility`, `Art_FacilityEdit`, `Art_Items`, `Art_UI`, `OceanMap`, `Config`. CMS table ScriptableObjects live in `FS1/Assets/Scripts/Cms/Tables/` under the `Cms` group.

- **Content/Homestead/Art/Facility/**: Facility sprites (NxM tile footprint, AI-generated, processed per `ai_image_processing.md`)
- **Content/Shared/Art/Items/**: Item icons for the HUD resource row + BuildCatalog cost icons
- **Resources/Art/UI/Icons/**: HUD icons referenced statically by `main-view.uss`. Stays under `Resources/` so USS `url()` resolves cleanly

## Asset Sources

- **Original assets**: `reference/nami/art_from_unity/` (sprites from previous project — isometric quarter-view style)
- These are **QV-style assets**: usable as-is for QV archive code only. New TopDown art must follow the TopDown sprite spec above.
