using Content.Shared._DV.Planet;
using Robust.Shared.Prototypes;

namespace Content.Shared._WG.Planets;

public sealed partial class WGPlanetSurfacePrototype
{
    /// <summary>A streamed underwater layer for a world without a cavern.</summary>
    [DataField]
    public ProtoId<PlanetPrototype>? Seabed;

    /// <summary>Radius of dry terrain reserved for landing, in tiles.</summary>
    [DataField]
    public float LandingIsland;
}
