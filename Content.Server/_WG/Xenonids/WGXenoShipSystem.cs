using Content.Server._WG.Planets.Flight;
using Content.Server._WG.ShipArmor;
using Content.Server.Shuttles.Components;
using Content.Shared._WG.Xenonids;
using Content.Shared._WG.Xenonids.ClawSharpness;
using Content.Shared._WG.Xenonids.Projectile;
using Content.Shared.Damage;

namespace Content.Server._WG.Xenonids;

/// <summary>Recognizes unregistered ships and stops xeno damage before armor or claws can redirect it.</summary>
public sealed class WGXenoShipSystem : EntitySystem
{
    [Dependency] private WGThrusterIndexSystem _thrusters = default!;
    [Dependency] private XenoSystem _xeno = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ThrusterComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<ShuttleComponent, WGXenoShipQueryEvent>(OnShipQuery);
        SubscribeLocalEvent<TransformComponent, BeforeDamageChangedEvent>(OnDamage,
            before: [typeof(WGArmorBackedSystem), typeof(XenoClawsSystem)]);
    }

    private void OnStartup(Entity<ThrusterComponent> ent, ref ComponentStartup args)
    {
        EnsureComp<WGXenoProtectedComponent>(ent);
    }

    private void OnShipQuery(Entity<ShuttleComponent> ent, ref WGXenoShipQueryEvent args)
    {
        if (_thrusters.ThrustersOn(ent.Owner) is not { } engines)
            return;

        foreach (var engine in engines)
        {
            if (!Transform(engine).Anchored)
                continue;

            args.IsShip = true;
            return;
        }
    }

    private void OnDamage(Entity<TransformComponent> ent, ref BeforeDamageChangedEvent args)
    {
        if (args.Cancelled || (!ent.Comp.Anchored && !HasComp<WGXenoProtectedComponent>(ent)))
            return;

        if ((IsXenoSource(args.Origin) || IsXenoSource(args.Tool)) && _xeno.IsProtectedShipPart(ent.Owner))
            args.Cancelled = true;
    }

    private bool IsXenoSource(EntityUid? uid)
    {
        return uid != null && (HasComp<XenoComponent>(uid) || HasComp<XenoProjectileComponent>(uid));
    }
}
