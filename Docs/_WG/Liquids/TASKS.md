# Liquids and the water world

Use one branch, `feature/liquids-water-world`, and one PR against `VanguardControl/Wolfgate:main`.
Each section is a suggested commit group. Keep regression tests with each change.

**Performance target** — Generating, visiting and revisiting untouched ocean must create zero water,
solution, puddle or trigger entities per tile. The same applies underwater. Count creations even if the
entities disappear before the next sample. An idle ocean must have no recurring server pass over its area.

## 1. Establish the baseline

- [x] Trace [puddle spread](../../../Content.Server/Fluids/EntitySystems/PuddleSystem.cs),
  [water entities](../../../Resources/Prototypes/Entities/Tiles/water.yml),
  [water terrain](../../../Resources/Prototypes/_Mono/Turf/water.yml) and
  [planet loading](../../../Content.Server/_WG/Planets/README.md).
- [ ] Record the base commit, seed, machine, build, server settings and player route. Compare bare ground,
  an existing lake biome and a world with roughly 90% ocean. Use radius 256 and repeat at 384.
- [ ] Count spawns and deletions by prototype and component, including contained solutions. Record peak and
  settled live entities, preload time, allocations, working set, p95/p99 tick time and bytes sent per client.
- [ ] Sample preload, idle after stashing, first visit, departure, revisit and simultaneous distant viewers.
  Separate terrain costs from wildlife, POIs and vessels. Keep large benchmarks outside the pooled CI suite.

## 2. Make open water terrain

- [ ] Define how to query liquid type, depth and surface height. Distinguish an effectively infinite ocean
  from a finite basin. Resolve depth from terrain for unchanged tiles.
- [ ] Generate shores, shallows and deep water without water entities, fixtures or per-tile timers.
  Reuse [tile refills](../../../Content.Shared/_Mono/Tiles/TileReagentSystem.cs) for infinite sources only.
- [ ] Extend the [water overlay](../../../Content.Client/_Mono/Water/WaterOverlay.cs) beyond its single
  `FloorWater` ID. Batch visible water and drive submersion, tint, ripples and footsteps from local depth.
  Check low graphics settings and zoomed-out views.
- [ ] Query terrain when a character moves or depth changes. Cover slowdown, extinguishing, falls, flying,
  catwalks and dry decks above water. Test that walking and collecting water spawn no water entities.

## 3. Migrate lakes and their consumers

- [ ] Update [WgIsWater](../../../Content.Server/_WG/Planets/BiomeSystem.WGWater.cs) to recognize water
  from the biome recipe before generation. Use live terrain for interactions after construction or freezing.
- [ ] Audit surface and cavern biomes, including blood rivers and plunge pools. Preserve composition,
  environmental effects, fishing, construction restrictions and mapped legacy water where needed.
- [ ] Adapt [GroundCover](../../../Content.Server/_WG/GroundCover/README.md) to freeze and thaw by chunk
  without an entity reference per water tile. Test crossings, late joins and reloads in winter.
- [ ] Retain lake size checks on existing worlds. Replace migrated prototype assertions with checks for
  water behaviour, area, entity counts and unchanged land placement.

## 4. Generate the water world

- [ ] Register a planet with island chains, beaches, reefs, deep channels and a seabed. Decide salinity,
  climate, landing rules, spawn points and safe return routes. Check several seeds for reachable land.
- [ ] Place land sites on islands and allow designated offshore platforms and wrecks. Keep roads local
  to islands. Avoid building a hash set containing every ocean coordinate in the road planner.
- [ ] Check orbit preview, radar, landing, terrain stashing, pathfinding, fishing and weather. Spawn wildlife
  only in active areas. Test empty ocean and island boundaries separately.

## 5. Fill, mix and drain finite pools

- [ ] Give recessed tiles a floor height and rim. Group connected tiles into basins and keep one mixture
  per basin. Define capacity, fill height and rounding rules. Budget chemistry entities per active basin.
- [ ] Route pours, spills, bucket fills, pumps, rain and drains through the same transfer rules. Preserve
  reagent quantities and temperature. Apply reactions once and return only excess to surrounding floors.
- [ ] Recompute connected areas after construction, demolition or a breach. Test splitting, merging,
  draining to empty and refilling. Keep empty basins usable and prevent infinite withdrawals.
- [ ] Demonstrate a 3×3 pool filled at one corner. Verify equal depth, tint after mixing, withdrawal from
  the opposite corner, overflow at the rim and conservation across all destinations.

## 6. Handle local spills, currents and flooding

- [ ] Store deviations from ordinary terrain in sparse grid chunks. Queue changed cells with a per-tick
  work budget, let settled regions sleep and send nearby clients only changed data plus initial snapshots.
- [ ] Preserve spill behaviour for mops, drains, evaporation, slipping, footprints and chemical exposure.
  Bound ocean contamination locally and account for dilution, evaporation and other losses.
- [ ] Model currents where they affect swimmers, vessels or active spills. Test chunk seams, walls, doors
  and vertical openings. Reclaim clean chunks and restore persistent changes on revisit.
- [ ] Flood breached compartments on moving grids, respect sealed bulkheads and let pumps drain them.
  Test sealing, repeated breaches, grid splits and deletion without duplicate transfers or stranded data.

## 7. Swim, sail and dive

- [ ] Add wading, swimming, diving, resurfacing, breath and drowning. Cover aquatic species, breathing gear,
  incapacitation, rescue, prediction and transitions between land, water, ice and decks.
- [ ] Support boats, floating platforms and submersibles. Test buoyancy, grounding, boarding, docking and
  recovering a stranded vessel. Keep wakes and surface motion client-side.
- [ ] Connect the surface to underwater CE levels and the seabed. Stream exploration areas and check
  pressure, lighting, visibility, breathable interiors, wreck access and a return trip to the surface.
- [ ] Add localized interaction text, examination feedback, guidebook instructions and admin inspection of
  depth, mixture, active chunks and queued work.

## 8. Verify and submit together

- [ ] Add NUnit coverage under `Content.Tests/_WG/Liquids` and `Content.IntegrationTests/Tests/_WG/Liquids`.
  Run focused fixtures and the full suite with `Tools/_WG/Testing/test.ps1`. Build affected projects.
- [ ] Check headless server logs for `[ERRO]` and `[FATL]`, run
  `dotnet run --project Content.YAMLLinter -c Release`, and check a real client for `Sandbox violation`.
- [ ] Repeat the baseline and publish before/after numbers. Verify zero per-tile creations during preload
  and revisit, no growth after repeated fill/drain cycles, and no idle ocean updates. Report regressions.
- [ ] Move the module overview to the appropriate code folder when C# lands. Regenerate module docs,
  run `--check` and `--pr-check origin/main`, and check attribution for any new assets.
- [ ] Fill the [PR template](../../../.github/PULL_REQUEST_TEMPLATE.md) with playtest steps, benchmark
  results, media, compatibility notes and a `:cl:` changelog. Check the single PR's CI results.
