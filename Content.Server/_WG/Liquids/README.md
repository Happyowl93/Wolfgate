# Liquids

Neris is a freshwater archipelago with a diveable seabed. Fly there in Kyphrus with planet networks enabled,
or run `wgplanet spawn WGSurfaceNeris` on a development server. The wooden pontoon has a skiff to the west
and a bathyscaphe to the east. Buckle into the pilot seat and steer with movement keys. Open the seat's
menu for ballast controls. Land on the dry central island. Bring internals to dive. In deep water
use the arrow on the action bar or right-click yourself to dive or surface.

Print recessed tiles, lay them edge to edge, then use an open bucket on the floor. A filled vessel pours
and an empty one draws. A 3 by 3 bed holds 9,000 units. The Homestead guide covers filling and rescue.
Admins can use `wgliquid` at their feet or `wgliquid x y` on the current grid. `wgliquid sample`
logs 300 tick intervals and aggregate outbound bytes.

## Mapping an ocean

Start with [WGSurfaceNeris](../../../Resources/Prototypes/_WG/Liquids/neris.yml). Set
`automaticSeabed: true` on a `wgPlanetSurface` with its lower level free. Use direct
`BiomeTileLayer` entries with a full base layer as in
[WGArchipelago](../../../Resources/Prototypes/_WG/Liquids/archipelago.yml).
The bottom follows the same seed, thresholds and landing island. Only terrain is copied.
Use `seabed:` alone to supply an independent underwater planet.

| Surface brush | Generated bottom |
| --- | --- |
| `WGSeaShallows` | `WGSandBed` |
| `WGSeaReef` | `WGReefBed` |
| `WGSea` | `WGChannelBed` |
| `WGSeaTrench` | `WGTrenchBed` |
| Land | `WGIslandBase` |

The pairs come from `wgSeabedTile` in [terrain.yml](../../../Resources/Prototypes/_WG/Liquids/terrain.yml).
Paint over existing planet terrain to change the water depth. The bottom updates unless a different
floor type already occupies it. Separate grids such as a dock or `groundGrid` stay independent.
Live edits last for the current map. Edit the biome YAML to reproduce changes on each spawn.

## Storage and simulation

- `WGLiquidSystem.At` reads depth, height, tint and source type from terrain unless a cell has changed.
  `Contact` checks the traveller's own grid, gravity, airborne status and catwalks. The client draws a
  water batch and a bounded ring buffer of wakes. Generated lakes have paired ice terrain.
- `WGBasinSystem` discovers four-way connected recessed tiles on first fill. One active pool owns one
  solution entity. One unit covers one tile to a depth of one millimetre. The waterline solver uses
  integer millimetres plus a fractional remainder. A split assigns volume by wet depth and gives the
  last portion the rounding remainder. Ordinary puddles retain their mopping and evaporation systems.
- `WGSeaSpillSystem` tracks at most 512 local patches, with a 200-unit limit per patch. It processes
  up to 64 per second. Each step blends 10 units into the sea and carries the rest one cell in deep
  water. The inspection counter includes both dilution and amounts over either limit. The background
  source remains effectively infinite. Local tint and touch exposure last until dilution.
- `WGFloodSystem` admits water through open hull edges underwater and follows open paths until a
  closed bulkhead. Flood water stays on the grid. A connected floor drain pumps it out. A change to a
  seal or floor wakes the compartment. The flood front processes up to 64 cells per half second.
- `WGLiquidNetworkSystem` publishes 16 by 16 replacement snapshots for changed chunks within three
  chunks of the viewer, at most four times a second. Ordinary water uses tile replication.
- `WGOceanSystem` pairs the CE levels and places the island refuge, pontoon, launches and wreck.
  Wildlife encounters use the planet manager's visitor and retirement rules. Site selection only
  probes local footprints. Neris has no road network.
- The landing island is part of both terrain recipes after biome initialization. Radar samples the
  same surface. Sand, reef, channel and trench share sprite variants with the bed at 0.25, 0.85,
  3 and 8 metres. The overlay shows generated terrain. Moving objects on the other map stay hidden.
- `WGBeachSand` uses the existing sand variants on both the landing island and the outer
  islands. The water batch draws damp sand and wash on the land side of the coastline.
- `WGOceanSystem.Sinking` checks loose bodies after movement and landing. Below a metre,
  objects rest within wading reach. In deeper water the same entity moves to the seabed.
  Add `WGBuoyant` to a prototype to keep it afloat. Living swimmers tread water, while
  critical and dead bodies sink. Cargo on boat decks and anchored catwalks stays dry.
- `WGOceanSystem.Actions` grants a swimmer one reusable action when they reach deep water on
  Neris. Its icon and tooltip change underwater. Leaving the water removes it from the bar.
  The action stays in the character's container for reuse. No swim hotkeys are registered.
- `WGLiquidVisualsSystem` measures wading depth from the feet and uses the sprite's vertical
  scale for the floating waterline. The renderer follows cosmetic pixel shifts. Contact and
  breathing depend on the character's actual tile. Height changes appearance only.
- `WGLiquidImmersionSystem` fades one local water loop between beach, shallows and open sea.
  Submersion muffles spatial sounds. Global cues and sounds attached to the listener stay clear.
  The loop follows the ambience slider. Existing internals supply the breathing sound.
- `WGOceanOverlay` draws up to nine nearby schools of six fish. They scatter around the local
  swimmer and have no collision or interaction. Diving adds bubbles, drifting silt, disturbed
  sediment and a peripheral haze that deepens in trenches. Walking ashore leaves a few seconds
  of drips and up to eight fading prints visible only to the local player.
- Treading deep open water costs three
  stamina per second. Exhaustion lets water reach unprotected lungs. The respirator handles oxygen
  loss and WGOceanSystem plays bubbles on asphyxiation damage. Wading restores normal recovery.

See the [checklist](../../../Docs/_WG/Liquids/TASKS.md) and [measurements](../../../Docs/_WG/Liquids/BENCHMARKS.md).
All maps were built in this checkout using existing Wolfgate prototypes and art.
The schools reuse the Fishing module's sea bass and sunfish from Paragon Moon and Meridian
(CC-BY-SA-3.0). The water loop reuses jackthemurray's CC0 recording in `Audio/_CE/Ambience`.

<!-- WOLFGATE-GENERATED START -->
<!-- Generated by python Tools/_WG/Ci/modules.py --write. Don't edit by hand. -->

## Files

### Server

- [`Content.Server/_WG/Liquids/BiomeSystem.Liquids.cs`](BiomeSystem.Liquids.cs)
- [`Content.Server/_WG/Liquids/CEZLevelsSystem.Dive.cs`](CEZLevelsSystem.Dive.cs)
- [`Content.Server/_WG/Liquids/WGBasinSystem.cs`](WGBasinSystem.cs)
- [`Content.Server/_WG/Liquids/WGBasinSystem.Weather.cs`](WGBasinSystem.Weather.cs)
- [`Content.Server/_WG/Liquids/WGFloodSystem.cs`](WGFloodSystem.cs)
- [`Content.Server/_WG/Liquids/WGLiquidCommand.cs`](WGLiquidCommand.cs)
- [`Content.Server/_WG/Liquids/WGLiquidContactSystem.cs`](WGLiquidContactSystem.cs)
- [`Content.Server/_WG/Liquids/WGLiquidNetworkSystem.cs`](WGLiquidNetworkSystem.cs)
- [`Content.Server/_WG/Liquids/WGOceanSystem.Actions.cs`](WGOceanSystem.Actions.cs)
- [`Content.Server/_WG/Liquids/WGOceanSystem.Craft.cs`](WGOceanSystem.Craft.cs)
- [`Content.Server/_WG/Liquids/WGOceanSystem.cs`](WGOceanSystem.cs)
- [`Content.Server/_WG/Liquids/WGOceanSystem.Diving.cs`](WGOceanSystem.Diving.cs)
- [`Content.Server/_WG/Liquids/WGOceanSystem.Sinking.cs`](WGOceanSystem.Sinking.cs)
- [`Content.Server/_WG/Liquids/WGOceanSystem.Sites.cs`](WGOceanSystem.Sites.cs)
- [`Content.Server/_WG/Liquids/WGSeaSpillSystem.cs`](WGSeaSpillSystem.cs)

### Shared

- [`Content.Shared/_WG/Liquids/BiomeTileLayer.Island.cs`](../../../Content.Shared/_WG/Liquids/BiomeTileLayer.Island.cs)
- [`Content.Shared/_WG/Liquids/ContentTileDefinition.Liquids.cs`](../../../Content.Shared/_WG/Liquids/ContentTileDefinition.Liquids.cs)
- [`Content.Shared/_WG/Liquids/WGBasinLevel.cs`](../../../Content.Shared/_WG/Liquids/WGBasinLevel.cs)
- [`Content.Shared/_WG/Liquids/WGCutIceEvent.cs`](../../../Content.Shared/_WG/Liquids/WGCutIceEvent.cs)
- [`Content.Shared/_WG/Liquids/WGLiquidChunks.cs`](../../../Content.Shared/_WG/Liquids/WGLiquidChunks.cs)
- [`Content.Shared/_WG/Liquids/WGLiquidSystem.cs`](../../../Content.Shared/_WG/Liquids/WGLiquidSystem.cs)
- [`Content.Shared/_WG/Liquids/WGPlanetSurfacePrototype.Ocean.cs`](../../../Content.Shared/_WG/Liquids/WGPlanetSurfacePrototype.Ocean.cs)
- [`Content.Shared/_WG/Liquids/WGSwimming.cs`](../../../Content.Shared/_WG/Liquids/WGSwimming.cs)

### Client

- [`Content.Client/_WG/Liquids/WGLiquidImmersionSystem.cs`](../../../Content.Client/_WG/Liquids/WGLiquidImmersionSystem.cs)
- [`Content.Client/_WG/Liquids/WGLiquidNetworkSystem.cs`](../../../Content.Client/_WG/Liquids/WGLiquidNetworkSystem.cs)
- [`Content.Client/_WG/Liquids/WGLiquidVisualsSystem.cs`](../../../Content.Client/_WG/Liquids/WGLiquidVisualsSystem.cs)
- [`Content.Client/_WG/Liquids/WGOceanOverlay.cs`](../../../Content.Client/_WG/Liquids/WGOceanOverlay.cs)
- [`Content.Client/_WG/Liquids/WGWakeOverlay.cs`](../../../Content.Client/_WG/Liquids/WGWakeOverlay.cs)

### Integration tests

- [`Content.IntegrationTests/Tests/_WG/Liquids/BasinTest.cs`](../../../Content.IntegrationTests/Tests/_WG/Liquids/BasinTest.cs)
- [`Content.IntegrationTests/Tests/_WG/Liquids/LiquidReplicationTest.cs`](../../../Content.IntegrationTests/Tests/_WG/Liquids/LiquidReplicationTest.cs)
- [`Content.IntegrationTests/Tests/_WG/Liquids/LiquidTerrainTest.cs`](../../../Content.IntegrationTests/Tests/_WG/Liquids/LiquidTerrainTest.cs)
- [`Content.IntegrationTests/Tests/_WG/Liquids/OceanTest.cs`](../../../Content.IntegrationTests/Tests/_WG/Liquids/OceanTest.cs)

### Unit tests

- [`Content.Tests/_WG/Liquids/BasinLevelTest.cs`](../../../Content.Tests/_WG/Liquids/BasinLevelTest.cs)

### Prototypes

- [`Resources/Prototypes/_WG/Liquids/actions.yml`](../../../Resources/Prototypes/_WG/Liquids/actions.yml)
- [`Resources/Prototypes/_WG/Liquids/archipelago.yml`](../../../Resources/Prototypes/_WG/Liquids/archipelago.yml)
- [`Resources/Prototypes/_WG/Liquids/basin.yml`](../../../Resources/Prototypes/_WG/Liquids/basin.yml)
- [`Resources/Prototypes/_WG/Liquids/guidebook.yml`](../../../Resources/Prototypes/_WG/Liquids/guidebook.yml)
- [`Resources/Prototypes/_WG/Liquids/marine.yml`](../../../Resources/Prototypes/_WG/Liquids/marine.yml)
- [`Resources/Prototypes/_WG/Liquids/neris.yml`](../../../Resources/Prototypes/_WG/Liquids/neris.yml)
- [`Resources/Prototypes/_WG/Liquids/terrain.yml`](../../../Resources/Prototypes/_WG/Liquids/terrain.yml)

### Localization

- [`Resources/Locale/en-US/_WG/Liquids/liquids.ftl`](../../../Resources/Locale/en-US/_WG/Liquids/liquids.ftl)

### Maps

- [`Resources/Maps/_WG/Liquids/pontoon.yml`](../../../Resources/Maps/_WG/Liquids/pontoon.yml)
- [`Resources/Maps/_WG/Liquids/shelter.yml`](../../../Resources/Maps/_WG/Liquids/shelter.yml)
- [`Resources/Maps/_WG/Liquids/wreck.yml`](../../../Resources/Maps/_WG/Liquids/wreck.yml)

### Shared maps

- [`Resources/SharedMaps/_WG/Liquids/bathyscaphe.yml`](../../../Resources/SharedMaps/_WG/Liquids/bathyscaphe.yml)
- [`Resources/SharedMaps/_WG/Liquids/skiff.yml`](../../../Resources/SharedMaps/_WG/Liquids/skiff.yml)

### Guidebook

- [`Resources/ServerInfo/_WG/Liquids/Liquids.xml`](../../../Resources/ServerInfo/_WG/Liquids/Liquids.xml)

### Docs

- [`Docs/_WG/Liquids/BENCHMARKS.md`](../../../Docs/_WG/Liquids/BENCHMARKS.md)
- [`Docs/_WG/Liquids/Media/bathyscaphe.png`](../../../Docs/_WG/Liquids/Media/bathyscaphe.png)
- [`Docs/_WG/Liquids/Media/diving.png`](../../../Docs/_WG/Liquids/Media/diving.png)
- [`Docs/_WG/Liquids/Media/pontoon.png`](../../../Docs/_WG/Liquids/Media/pontoon.png)
- [`Docs/_WG/Liquids/Media/shelter.png`](../../../Docs/_WG/Liquids/Media/shelter.png)
- [`Docs/_WG/Liquids/Media/shore.png`](../../../Docs/_WG/Liquids/Media/shore.png)
- [`Docs/_WG/Liquids/Media/skiff.png`](../../../Docs/_WG/Liquids/Media/skiff.png)
- [`Docs/_WG/Liquids/Media/swimming.png`](../../../Docs/_WG/Liquids/Media/swimming.png)
- [`Docs/_WG/Liquids/Media/wreck.png`](../../../Docs/_WG/Liquids/Media/wreck.png)
- [`Docs/_WG/Liquids/PR.md`](../../../Docs/_WG/Liquids/PR.md)
- [`Docs/_WG/Liquids/TASKS.md`](../../../Docs/_WG/Liquids/TASKS.md)

## Non-modular edits

- [`Content.Client/_Mono/Tiles/TileEntityShaderSystem.cs`](../../../Content.Client/_Mono/Tiles/TileEntityShaderSystem.cs)
  - screen Y alone vanishes when the camera rotates a quarter turn
  - empty basins and dry floors leave the sprite alone
- [`Content.Client/_Mono/Water/WaterOverlay.cs`](../../../Content.Client/_Mono/Water/WaterOverlay.cs)
  - read surface height and tint from terrain
  - negative depths draw light on the seabed
  - reuse the eight shoreline samples for smooth depth transitions
  - identify submerged terrain
  - draw the actual column in the existing water batch
  - light on the bottom has no shoreline foam
  - adjoining depths share a shoreline
  - UV.y carries signed depth alongside each tile tint
- [`Content.Server/Fluids/EntitySystems/DrainSystem.cs`](../../Fluids/EntitySystems/DrainSystem.cs): a floor drain fitted in a basin draws from its shared volume first
- [`Content.Server/Fluids/EntitySystems/PuddleSystem.cs`](../../Fluids/EntitySystems/PuddleSystem.cs): retained liquid has no puddle that callers can modify or delete
- [`Content.Server/Parallax/BiomeSystem.ChunkLoader.cs`](../../Parallax/BiomeSystem.ChunkLoader.cs)
  - collect lake tiles during the existing feature pass
  - replace the water feature before it can spawn
  - update the chunk's water in one tile change
  - let natural lakes and their winter ice unload
- [`Content.Shared/_Mono/Tiles/TileReagentSystem.cs`](../../../Content.Shared/_Mono/Tiles/TileReagentSystem.cs): finite pools transfer their actual contents
- [`Content.Shared/Parallax/Biomes/SharedBiomeSystem.cs`](../../../Content.Shared/Parallax/Biomes/SharedBiomeSystem.cs): the chart and streamed chunks share the landing island
- [`Resources/Prototypes/_FarHorizons/Space/systems.yml`](../../../Resources/Prototypes/_FarHorizons/Space/systems.yml): Neris sits between the southern orbit wells
- [`Resources/Prototypes/Recipes/Lathes/Packs/tiles.yml`](../../../Resources/Prototypes/Recipes/Lathes/Packs/tiles.yml): fabricate recessed pool floors
- [`Resources/Textures/_Mono/Shaders/submerged.swsl`](../../../Resources/Textures/_Mono/Shaders/submerged.swsl)
  - retain coverage on the premultiplied post-shader target
  - confine the highlight to the swimmer's silhouette
- [`Resources/Textures/_Mono/Shaders/water.swsl`](../../../Resources/Textures/_Mono/Shaders/water.swsl)
  - grid-locked, pixel-sized caustics over the matching bed sprite
  - spend the shoreline noise samples only near land
  - scalloped wash breaks up into drifting clusters of bubbles
  - let the bed show through clear water

<!-- WOLFGATE-GENERATED END -->
