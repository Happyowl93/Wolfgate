using Content.Server._WG.ShipArmor;
using Content.Server.Shuttles.Components;
using Content.Shared._WG.Xenonids;
using Content.Shared._WG.Xenonids.Projectile;
using Content.Shared.Damage;
using Content.Shared.Interaction.Events;

namespace Content.Server._WG.Xenonids;

/// <summary>Protects linear and angular thrusters from xenonids before ship armor can redirect damage.</summary>
public sealed class WGXenoThrusterSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ThrusterComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<ThrusterComponent, GettingInteractedWithAttemptEvent>(OnInteract);
        SubscribeLocalEvent<ThrusterComponent, GettingAttackedAttemptEvent>(OnAttack);
        SubscribeLocalEvent<WGXenoProtectedComponent, BeforeDamageChangedEvent>(OnDamage,
            before: [typeof(WGArmorBackedSystem)]);
    }

    private void OnStartup(Entity<ThrusterComponent> ent, ref ComponentStartup args)
    {
        EnsureComp<WGXenoProtectedComponent>(ent);
    }

    private void OnInteract(Entity<ThrusterComponent> ent, ref GettingInteractedWithAttemptEvent args)
    {
        if (HasComp<XenoComponent>(args.Uid))
            args.Cancelled = true;
    }

    private void OnAttack(Entity<ThrusterComponent> ent, ref GettingAttackedAttemptEvent args)
    {
        if (HasComp<XenoComponent>(args.Attacker))
            args.Cancelled = true;
    }

    private void OnDamage(Entity<WGXenoProtectedComponent> ent, ref BeforeDamageChangedEvent args)
    {
        if (IsXenoSource(args.Origin) || IsXenoSource(args.Tool))
            args.Cancelled = true;
    }

    private bool IsXenoSource(EntityUid? uid)
    {
        return uid != null && (HasComp<XenoComponent>(uid) || HasComp<XenoProjectileComponent>(uid));
    }
}
