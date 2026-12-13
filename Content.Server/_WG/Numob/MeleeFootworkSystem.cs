using System.Numerics;
using Content.Server.NPC.Components;
using Content.Server.NPC.Events;
using Content.Server.NPC.Systems;
using Content.Server.Weapons.Melee;
using Content.Shared._WG.MeleeCombat;
using Content.Shared.Interaction;
using Content.Shared.NPC;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Physics.Components;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob;

/// <summary>Steers a melee mob around its target between swings and leads a moving target it can't reach.</summary>
public sealed partial class MeleeFootworkSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private MeleeWeaponSystem _melee = default!;
    [Dependency] private NumobSystem _ai = default!;
    [Dependency] private RotateToFaceSystem _rotate = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private WGMeleeCombatSystem _combat = default!;

    private const float MovingSpeed = 0.5f;
    private const float MinLead = 0.1f;
    private const float RadiusPull = 2f;

    private EntityQuery<NPCMeleeCombatComponent> _meleeQuery;
    private EntityQuery<PhysicsComponent> _physicsQuery;
    private EntityQuery<WGMeleeCombatantComponent> _combatantQuery;
    private EntityQuery<MobSensesComponent> _sensesQuery;

    public override void Initialize()
    {
        base.Initialize();
        _meleeQuery = GetEntityQuery<NPCMeleeCombatComponent>();
        _physicsQuery = GetEntityQuery<PhysicsComponent>();
        _combatantQuery = GetEntityQuery<WGMeleeCombatantComponent>();
        _sensesQuery = GetEntityQuery<MobSensesComponent>();

        SubscribeLocalEvent<NPCMeleeCombatComponent, NPCSteeringEvent>(OnMeleeArrival);
        SubscribeLocalEvent<ActiveMeleeFootworkComponent, NPCSteeringEvent>(OnSteering);
    }

    /// <summary>Stops a direct melee approach at its target without disturbing deliberate footwork.</summary>
    private void OnMeleeArrival(Entity<NPCMeleeCombatComponent> ent, ref NPCSteeringEvent args)
    {
        var steering = args.Steering;
        var target = ent.Comp.Target;
        if (steering.Coordinates.EntityId != target || steering.Coordinates.Position != Vector2.Zero
            || !TryComp<NumobComponent>(ent, out var ai) || !ai.Live
            || HasComp<ActiveMeleeFootworkComponent>(ent) || HasComp<NPCJukeComponent>(ent)
            || !TryComp<TransformComponent>(target, out var xform) || xform.MapID != args.Transform.MapID)
            return;

        var offset = _transform.GetWorldPosition(xform) - args.WorldPosition;
        var distanceSquared = offset.LengthSquared();
        if (distanceSquared > steering.Range * steering.Range)
            return;

        // Seek stops adding interest in range, but its previous directions still blend into sidesteps.
        Array.Clear(steering.Interest);
        if (distanceSquared > 0.01f)
            _rotate.TryFaceAngle(ent, offset.ToWorldAngle(), args.Transform);
    }

    /// <summary>Makes the mob back away from its target to the range until the time.</summary>
    public void GiveGround(Entity<MobMeleeFootworkComponent?> ent, float range, TimeSpan until)
    {
        if (!Resolve(ent, ref ent.Comp, false))
            return;

        ent.Comp.GiveGroundRange = range;
        if (until > ent.Comp.GiveGroundUntil)
            ent.Comp.GiveGroundUntil = until;
    }

    /// <summary>
    /// Moves the mob by its style: backing off, closing for its own heavy attack, circling or lunging.
    /// </summary>
    private void OnSteering(Entity<ActiveMeleeFootworkComponent> ent, ref NPCSteeringEvent args)
    {
        if (!TryComp<MobMeleeFootworkComponent>(ent, out var config) ||
            !_melee.TryGetWeapon(ent, out var weaponUid, out var weapon))
            return;

        // The melee task comes and goes between swings, so the hostile stands in for its target.
        var target = _meleeQuery.TryGetComponent(ent, out var melee)
            ? melee.Target
            : _sensesQuery.TryGetComponent(ent, out var senses) ? senses.Hostile ?? default : default;
        if (!TryComp<TransformComponent>(target, out var targetXform))
            return;

        var now = _timing.CurTime;
        var toTarget = _transform.GetWorldPosition(targetXform) - args.WorldPosition;
        var distance = toTarget.Length();
        if (distance == 0f)
            return;

        var radial = toTarget / distance;
        _combatantQuery.TryGetComponent(target, out var foe);

        if (config.Style == MobFootworkStyle.Lunge)
            UpdateLunge(ent, config, weapon, target, foe, now);

        if (now < config.GiveGroundUntil)
        {
            if (distance < config.GiveGroundRange)
                Steer(-radial, ref args);

            args.Steering.CanSeek = false;
            return;
        }

        if (config.Style == MobFootworkStyle.Lunge)
        {
            // Past the wait it darts in on the task's own steering.
            if (now >= config.NextLunge)
                return;

            Flip(ent, config, now);
            Circle(ent, radial, distance, weapon.Range, config.Standoff, ref args);
            return;
        }

        if (_combatantQuery.TryGetComponent(ent, out var own) && own.WindupWeapon != null)
        {
            if (distance > _combat.SwingRange(ent, weaponUid, weapon.Range) * config.WindupFraction)
                Steer(radial, ref args);

            args.Steering.CanSeek = false;
            return;
        }

        if (distance > weapon.Range)
        {
            Lead(config, target, toTarget, ref args);
            return;
        }

        if (weapon.NextAttack <= now)
            return;

        if (_physicsQuery.TryGetComponent(target, out var targetPhysics) &&
            Vector2.Dot(targetPhysics.LinearVelocity, toTarget) > 0f)
            return;

        var pressure = foe != null && (foe.Guarding || _combat.IsExposed(target));
        if (!pressure)
            Flip(ent, config, now);

        Circle(ent, radial, distance, weapon.Range, pressure ? config.PressureFraction : config.HoldFraction, ref args);
    }

    /// <summary>Starts a pull back when the mob has just attacked, or when it flinches from a heavy attack.</summary>
    private void UpdateLunge(EntityUid uid,
        MobMeleeFootworkComponent config,
        MeleeWeaponComponent weapon,
        EntityUid target,
        WGMeleeCombatantComponent? foe,
        TimeSpan now)
    {
        var standoff = weapon.Range * config.Standoff;
        if (weapon.NextAttack != config.SeenAttack)
        {
            config.SeenAttack = weapon.NextAttack;
            if (weapon.NextAttack > now)
            {
                config.GiveGroundRange = standoff;
                config.GiveGroundUntil = now + TimeSpan.FromSeconds(config.RetreatTime);
                config.NextLunge = config.GiveGroundUntil
                    + TimeSpan.FromSeconds(_random.NextFloat(config.LungeMin, config.LungeMax));
                _ai.TallyMelee(uid, MobMeleeStat.Darts);
            }
        }

        if (foe?.WindupWeapon is not { } winding
            || foe.WindupStart == config.SeenWindup
            || !_combat.Committed(target, foe, winding))
            return;

        config.SeenWindup = foe.WindupStart;
        if (!_random.Prob(config.FlinchChance))
            return;

        _ai.TallyMelee(uid, MobMeleeStat.Flinches);
        config.GiveGroundRange = standoff;
        if (foe.WindupEnd > config.GiveGroundUntil)
            config.GiveGroundUntil = foe.WindupEnd;
    }

    /// <summary>Picks the side the mob circles when its time on the current side is up.</summary>
    private void Flip(Entity<ActiveMeleeFootworkComponent> ent, MobMeleeFootworkComponent config, TimeSpan now)
    {
        if (now < ent.Comp.NextFlip)
            return;

        ent.Comp.Side = _random.Prob(0.5f) ? 1f : -1f;
        var span = (config.FlipMax - config.FlipMin).TotalSeconds;
        ent.Comp.NextFlip = now + config.FlipMin + TimeSpan.FromSeconds(_random.NextDouble() * span);
    }

    /// <summary>Steers round the target at a share of the weapon's range.</summary>
    private void Circle(Entity<ActiveMeleeFootworkComponent> ent,
        Vector2 radial,
        float distance,
        float range,
        float hold,
        ref NPCSteeringEvent args)
    {
        var tangent = new Vector2(-radial.Y, radial.X) * ent.Comp.Side;
        var correction = (distance - range * hold) / range;
        Steer(Vector2.Normalize(tangent + radial * correction * RadiusPull), ref args);
        args.Steering.CanSeek = false;
    }

    /// <summary>Adds a world direction to the steering's interest.</summary>
    private static void Steer(Vector2 direction, ref NPCSteeringEvent args)
    {
        var dir = args.OffsetRotation.RotateVec(direction);
        for (var i = 0; i < SharedNPCSteeringSystem.InterestDirections; i++)
        {
            var result = Vector2.Dot(dir, NPCSteeringSystem.Directions[i]);
            if (result > 0f)
                args.Steering.Interest[i] = MathF.Max(args.Steering.Interest[i], result);
        }
    }

    /// <summary>Steers at where a moving target will be after the lead time.</summary>
    private void Lead(MobMeleeFootworkComponent config, EntityUid target, Vector2 toTarget, ref NPCSteeringEvent args)
    {
        if (config.LeadTime <= 0f
            || !_physicsQuery.TryGetComponent(target, out var physics)
            || physics.LinearVelocity.LengthSquared() < MovingSpeed * MovingSpeed)
            return;

        var lead = toTarget + physics.LinearVelocity * config.LeadTime;
        if (lead.LengthSquared() >= MinLead * MinLead)
            Steer(Vector2.Normalize(lead), ref args);
    }
}
