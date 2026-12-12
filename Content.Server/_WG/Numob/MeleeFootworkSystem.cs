using System.Numerics;
using Content.Server.NPC.Components;
using Content.Server.NPC.Events;
using Content.Server.NPC.Systems;
using Content.Server.Weapons.Melee;
using Content.Shared.Movement.Components;
using Content.Shared.NPC;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Physics.Components;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob;

/// <summary>
/// Steers a melee mob around its target between swings, turning in to face it as the weapon comes ready, and leads a
/// moving target it can't reach.
/// </summary>
public sealed partial class MeleeFootworkSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private MeleeWeaponSystem _melee = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private EntityQuery<NPCMeleeCombatComponent> _meleeQuery;
    private EntityQuery<PhysicsComponent> _physicsQuery;

    public override void Initialize()
    {
        base.Initialize();
        _meleeQuery = GetEntityQuery<NPCMeleeCombatComponent>();
        _physicsQuery = GetEntityQuery<PhysicsComponent>();

        SubscribeLocalEvent<ActiveMeleeFootworkComponent, NPCSteeringEvent>(OnSteering);
        SubscribeLocalEvent<ActiveMeleeFootworkComponent, MeleeAttackEvent>(OnMeleeAttack);
    }

    /// <summary>Faces the target on a swing and stops this tick's step, which would turn the mob the way it moves.</summary>
    private void OnMeleeAttack(Entity<ActiveMeleeFootworkComponent> ent, ref MeleeAttackEvent args)
    {
        if (!TryComp<MobMeleeFootworkComponent>(ent, out var config)
            || !_meleeQuery.TryGetComponent(ent, out var melee)
            || !TryComp<TransformComponent>(melee.Target, out var targetXform))
            return;

        var toTarget = _transform.GetWorldPosition(targetXform) - _transform.GetWorldPosition(ent);
        if (toTarget.LengthSquared() <= 0f)
            return;

        ent.Comp.HoldUntil = _timing.CurTime + config.StrikeHold;
        _transform.SetWorldRotation(ent, toTarget.ToWorldAngle());
        if (TryComp<InputMoverComponent>(ent, out var mover))
            mover.CurTickSprintMovement = Vector2.Zero;
    }

    /// <summary>
    /// Circles the target at hold distance while the weapon recharges, squares up to swing and leads it when out of
    /// reach.
    /// </summary>
    private void OnSteering(Entity<ActiveMeleeFootworkComponent> ent, ref NPCSteeringEvent args)
    {
        if (!TryComp<MobMeleeFootworkComponent>(ent, out var config) ||
            !_meleeQuery.TryGetComponent(ent, out var melee) ||
            !_melee.TryGetWeapon(ent, out _, out var weapon) ||
            !TryComp<TransformComponent>(melee.Target, out var targetXform))
            return;

        var now = _timing.CurTime;
        var toTarget = _transform.GetWorldPosition(targetXform) - args.WorldPosition;
        var distance = toTarget.Length();
        if (distance > weapon.Range)
        {
            Lead(config, melee.Target, toTarget, ref args);
            return;
        }

        if (distance == 0f)
            return;

        // Squares up as the weapon comes ready, and holds after a swing: stands still facing the target.
        if (weapon.NextAttack - config.SquareUp <= now || now < ent.Comp.HoldUntil)
        {
            for (var i = 0; i < SharedNPCSteeringSystem.InterestDirections; i++)
            {
                args.Steering.Interest[i] = 0f;
            }

            args.Steering.CanSeek = false;
            _transform.SetWorldRotation(ent, toTarget.ToWorldAngle());
            return;
        }

        if (_physicsQuery.TryGetComponent(melee.Target, out var targetPhysics) &&
            Vector2.Dot(targetPhysics.LinearVelocity, toTarget) > 0f)
            return;

        if (now >= ent.Comp.NextFlip)
        {
            ent.Comp.Side = _random.Prob(0.5f) ? 1f : -1f;
            var span = (config.FlipMax - config.FlipMin).TotalSeconds;
            ent.Comp.NextFlip = now + config.FlipMin + TimeSpan.FromSeconds(_random.NextDouble() * span);
        }

        var radial = toTarget / distance;
        var tangent = new Vector2(-radial.Y, radial.X) * ent.Comp.Side;
        var correction = (distance - weapon.Range * config.HoldFraction) / weapon.Range;
        var dir = args.OffsetRotation.RotateVec(Vector2.Normalize(tangent + radial * correction * 2f));

        for (var i = 0; i < SharedNPCSteeringSystem.InterestDirections; i++)
        {
            var result = Vector2.Dot(dir, NPCSteeringSystem.Directions[i]);
            if (result <= 0f)
                continue;

            args.Steering.Interest[i] = MathF.Max(args.Steering.Interest[i], result);
        }

        args.Steering.CanSeek = false;
    }

    /// <summary>Steers at where a moving target will be after the lead time.</summary>
    private void Lead(MobMeleeFootworkComponent config, EntityUid target, Vector2 toTarget, ref NPCSteeringEvent args)
    {
        if (config.LeadTime <= 0f
            || !_physicsQuery.TryGetComponent(target, out var physics)
            || physics.LinearVelocity.LengthSquared() < 0.25f)
            return;

        var lead = toTarget + physics.LinearVelocity * config.LeadTime;
        if (lead.LengthSquared() < 0.01f)
            return;

        var dir = args.OffsetRotation.RotateVec(Vector2.Normalize(lead));
        for (var i = 0; i < SharedNPCSteeringSystem.InterestDirections; i++)
        {
            var result = Vector2.Dot(dir, NPCSteeringSystem.Directions[i]);
            if (result > 0f)
                args.Steering.Interest[i] = MathF.Max(args.Steering.Interest[i], result);
        }
    }
}
