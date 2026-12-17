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
        SubscribeLocalEvent<WGXenoProtectedComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<WGXenoProtectedComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<WGXenoProtectedComponent, AnchorStateChangedEvent>(OnAnchorChanged);
        SubscribeLocalEvent<WGXenoProtectedComponent, EntParentChangedMessage>(OnParentChanged,
            after: [typeof(WGThrusterIndexSystem)]);
        SubscribeLocalEvent<TransformComponent, BeforeDamageChangedEvent>(OnDamage,
            before: [typeof(WGArmorBackedSystem), typeof(XenoClawsSystem)]);
    }

    private void OnStartup(Entity<WGXenoProtectedComponent> ent, ref ComponentStartup args)
    {
        RefreshPropulsion(Transform(ent).ParentUid);
    }

    private void OnShutdown(Entity<WGXenoProtectedComponent> ent, ref ComponentShutdown args)
    {
        RefreshPropulsion(Transform(ent).ParentUid, ent.Owner);
    }

    private void OnAnchorChanged(Entity<WGXenoProtectedComponent> ent, ref AnchorStateChangedEvent args)
    {
        RefreshPropulsion(Transform(ent).ParentUid);
    }

    private void OnParentChanged(Entity<WGXenoProtectedComponent> ent, ref EntParentChangedMessage args)
    {
        if (args.OldParent is { } old)
            RefreshPropulsion(old);
        RefreshPropulsion(args.Transform.ParentUid);
    }

    /// <summary>Replicates the presence of installed propulsion without requiring clients to see each engine.</summary>
    private void RefreshPropulsion(EntityUid grid, EntityUid? removing = null)
    {
        if (!HasComp<ShuttleComponent>(grid) || TerminatingOrDeleted(grid))
            return;

        if (_thrusters.ThrustersOn(grid) is { } engines)
        {
            foreach (var engine in engines)
            {
                if (engine == removing || !Transform(engine).Anchored || !HasComp<WGXenoProtectedComponent>(engine))
                    continue;

                EnsureComp<WGXenoShipPropulsionComponent>(grid);
                return;
            }
        }

        RemComp<WGXenoShipPropulsionComponent>(grid);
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
