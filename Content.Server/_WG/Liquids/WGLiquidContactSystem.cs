using Content.Server.Atmos.EntitySystems;
using Content.Shared._WG.Liquids;
using Content.Shared.Atmos.Components;

namespace Content.Server._WG.Liquids;

/// <summary>Handles contact with liquid terrain without static trigger fixtures.</summary>
public sealed partial class WGLiquidContactSystem : EntitySystem
{
    [Dependency] private FlammableSystem _flammable = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<FlammableComponent, WGLiquidContactEvent>(OnContact);
    }

    private void OnContact(Entity<FlammableComponent> ent, ref WGLiquidContactEvent args)
    {
        if (args.Column.Depth > 0 && ent.Comp.OnFire)
            _flammable.Extinguish(ent, ent.Comp);
    }
}
