using Content.Server.Atmos.EntitySystems;
using Content.Shared._WG.Liquids;
using Content.Shared.Atmos.Components;

namespace Content.Server._WG.Liquids;

/// <summary>Handles contact with liquid terrain without static trigger fixtures.</summary>
public sealed partial class WGLiquidContactSystem : EntitySystem
{
    [Dependency] private WGBasinSystem _pools = default!;
    [Dependency] private Content.Shared.Maps.TurfSystem _turf = default!;
    [Dependency] private FlammableSystem _flammable = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<FlammableComponent, WGLiquidContactEvent>(OnContact);
    }

    private void OnContact(Entity<FlammableComponent> ent, ref WGLiquidContactEvent args)
    {
        if (args.Column.Depth <= 0 || !ent.Comp.OnFire ||
            !_turf.TryGetTileRef(Transform(ent).Coordinates, out var tile))
            return;

        var floor = _turf.GetContentTileDefinition(tile.Value);
        if (args.Column.Flood && TryComp<WGFloodComponent>(tile.Value.GridUid, out var hull) && hull.Reagent == "Water" ||
            args.Column.Infinite && floor.Reagent == "Water" ||
            !args.Column.Flood && _pools.Contents(tile.Value.GridUid, tile.Value.GridIndices) is { } mix &&
            mix.GetTotalPrototypeQuantity("Water") == mix.Volume)
            _flammable.Extinguish(ent, ent.Comp);
    }
}
