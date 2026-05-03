---
name: Game Concept
description: FS1 game genre, core systems, and worldbuilding summary (see fs1_design_docs/ for details)
type: project
---

# FS1 Game Concept Summary

> Detailed design: `fs1_design_docs/01. Concept/Concept.md`

## Basic Info

- **Genre:** Idle automation industrial town management simulation
- **Platform:** Mobile / PC
- **Graphics:** HomesteadScene — 2D QuarterView isometric grid (cellSize 1×0.5×1, diamond layout) + isometric composed sprites (tropical storybook style). OceanScene — top-down aerial view (screen-space per-pixel tile shader)
- **Reference Games:** Arknights: Endfield, EverTown, Hay Day, Factorio

## Core Systems

### Automation Industry (Core)
- 3-stage production chain: Raw materials → Processing → Finished goods
- Conveyor belt + transport pipe logistics system
- Power grid construction (windmill/waterwheel/steam generator)
- 24/7 non-stop idle production

### Island Unlock System
- Sequential unlock: Coastal plains → Jungle → Grassland → Rocky terrain
- Different resources and facilities per zone

### Economy System
- Limited skill tree (forced specialization → encourages player-to-player trading)
- Marketplace (P2P player trading)
- Trade content (NPC merchant ship deliveries, future maritime trade expansion)

### Character System
- Human characters (unlocked free via scenario progression)
- Passive skills + stats for production facility assignment
- SD 2.5~3 head ratio 2D Spine animation

### Social
- Cooperative deliveries, friend town visits
- Seasonal festival "Grand Artisan Championship" (quality competition)

## Worldbuilding
- Post-dystopia after AGI revolution + volcanic chain eruptions + ice age
- Polynesian island setting
- Multi-thread narrative (twist/growth/relationship/mystery types)

## Technical Design
- HomesteadScene: 2D QuarterView isometric grid (cellSize 1×0.5×1), Y-Sorting depth ordering. Building/character sprites composed for QuarterView 3/4 perspective (roof + front wall visible)
- OceanScene: top-down aerial view, rectangular grid (2160×1080), screen-space per-pixel tile shader
- Logistics items: grid movement between tile center points + visual interpolation
