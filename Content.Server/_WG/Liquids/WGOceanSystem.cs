using Content.Server._DV.Planet;
using Content.Server._WG.Planets;
using Content.Server._WG.Planets.Atmosphere;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Parallax;
using Content.Shared._DV.Planet;
using Content.Shared.Light.Components;
using Content.Shared.Parallax;
using Content.Shared.Parallax.Biomes;
using Robust.Shared.Prototypes;

namespace Content.Server._WG.Liquids;

/// <summary>Links a surface and streamed seabed on the same planet network.</summary>
[RegisterComponent]
public sealed partial class WGOceanLayerComponent : Component
{
    /// <summary>The other end of a dive or ascent.</summary>
    public EntityUid Other;

    /// <summary>Whether this layer lies below the ocean surface.</summary>
    public bool Submerged;

    /// <summary>Radius reserved for visiting hulls.</summary>
    public float LandingRadius;

    /// <summary>Local centre of the landing site on both maps.</summary>
    public System.Numerics.Vector2 LandingCentre;

    /// <summary>Fixed set of named sites, including the two launch positions.</summary>
    public readonly Dictionary<string, EntityUid> Sites = new();
}

/// <summary>Builds the underwater level through the planet network's lower-layer event.</summary>
public sealed partial class WGOceanSystem : EntitySystem
{
    [Dependency] private PlanetSystem _planet = default!;
    [Dependency] private BiomeSystem _biome = default!;
    [Dependency] private AtmosphereSystem _atmos = default!;
    [Dependency] private IPrototypeManager _proto = default!;

    public override void Initialize()
    {
        base.Initialize();
        InitializeDiving();
        SubscribeLocalEvent<WGOceanLayerComponent, MapInitEvent>(OnOceanInit, after: new[] { typeof(BiomeSystem) });
        InitializeCraft();
        SubscribeLocalEvent<Content.Server._WG.Planets.Bounds.WGPlanetPreloadedEvent>(OnPreloaded);
        SubscribeLocalEvent<WGTerrainOpenTilesEvent>(OnOpenTiles);
        SubscribeLocalEvent<WGPlanetLowerLayersEvent>(OnLayers);
        SubscribeLocalEvent<WGPlanetNetworkBuiltEvent>(OnBuilt);
    }

    /// <summary>Lake replacements and seasonal ice share the surrounding terrain's atmosphere.</summary>
    private void OnOpenTiles(ref WGTerrainOpenTilesEvent args)
    {
        args.Tiles.Add("WGLake");
        args.Tiles.Add("WGLakeIce");
        args.Tiles.Add("WGPolarLake");
        args.Tiles.Add("WGPolarLakeIce");
        args.Tiles.Add("WGBloodLakeWater");
        args.Tiles.Add("WGBloodRiverWater");
    }

    private void OnLayers(ref WGPlanetLowerLayersEvent args)
    {
        if (args.Surface.Seabed is not { } seabed)
            return;
        var below = _planet.SpawnPlanet(seabed, runMapInit: false);
        _biome.SetSeed(below, Comp<BiomeComponent>(below), args.Surface.Seed ?? 0);
        EnsureComp<Content.Shared._WG.Liquids.WGSwimSurfaceComponent>(args.Ground);
        EnsureComp<Content.Shared._WG.Liquids.WGSwimBelowComponent>(below);
        var ocean = EnsureComp<WGOceanLayerComponent>(args.Ground);
        ocean.Other = below;
        var floor = EnsureComp<WGOceanLayerComponent>(below);
        ocean.LandingCentre = floor.LandingCentre = args.Centre;
        ocean.LandingRadius = floor.LandingRadius = args.Surface.LandingIsland;
        floor.Other = args.Ground;
        floor.Submerged = true;
        args.Lower.Add(below);
    }

    /// <summary>Biome map init rebuilds the template before orbit copies it for radar.</summary>
    private void OnOceanInit(Entity<WGOceanLayerComponent> ent, ref MapInitEvent args)
    {
        _biome.WgLandingIsland(ent.Owner, ent.Comp.LandingCentre, ent.Comp.LandingRadius, ent.Comp.Submerged);
    }

    private void OnBuilt(ref WGPlanetNetworkBuiltEvent args)
    {
        if (args.Surface.Seabed is not { } seabed || !TryComp<WGOceanLayerComponent>(args.Ground, out var surface))
            return;
        var level = surface.Other;
        _atmos.SetMapAtmosphere(level, false, _proto.Index(seabed).Atmosphere);
        RemComp<LightCycleComponent>(level);
        RemComp<SunShadowComponent>(level);
        RemComp<SunShadowCycleComponent>(level);
        RemComp<ParallaxComponent>(level);
        var roof = EnsureComp<RoofComponent>(level);
        roof.Color = Color.FromHex("#628CA4");
        Dirty(level, roof);
    }
}
