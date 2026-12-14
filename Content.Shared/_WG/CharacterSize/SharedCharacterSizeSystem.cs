using Content.Shared._CE.ZLevels.Damage;
using Content.Shared._WG.BodyRig;
using Content.Shared._WG.Modsuits.Systems;
using Content.Shared._WG.RMCCore.Vents;
using Content.Shared._WG.SuitTank;
using Content.Shared.Buckle.Components;
using Content.Shared.Humanoid;
using Content.Shared.Item;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Standing;
using Robust.Shared.Audio;
using Robust.Shared.Configuration;
using Robust.Shared.Physics.Components;

namespace Content.Shared._WG.CharacterSize;

/// <summary>Applies cached measurements to movement, handling and clearance on both sides.</summary>
public sealed partial class SharedCharacterSizeSystem : EntitySystem
{
    [Dependency] private MovementSpeedModifierSystem _movement = default!;
    [Dependency] private BodyRigShapeSystem _shape = default!;
    [Dependency] private ModSuitSystem _suits = default!;
    [Dependency] private StandingStateSystem _standing = default!;
    [Dependency] private IConfigurationManager _cfg = default!;

    /// <summary>Whether to apply size-dependent movement modifiers.</summary>
    public bool MovementEnabled => _cfg.GetCVar(CharacterSizeCVars.Movement);

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ItemComponent, WGBendToPickupEvent>(OnPickup);
        SubscribeLocalEvent<BodyRigShapeComponent, RefreshMovementSpeedModifiersEvent>(OnSpeed);
        SubscribeLocalEvent<WGShoulderRideComponent, RefreshMovementSpeedModifiersEvent>(OnRideSpeed);
        SubscribeLocalEvent<BodyRigShapeComponent, RefreshFrictionModifiersEvent>(OnFriction);
        SubscribeLocalEvent<BodyRigShapeComponent, RefreshWeightlessModifiersEvent>(OnWeightless);
        Subs.CVar(_cfg, CharacterSizeCVars.Movement, RefreshMotion);
        Subs.CVar(_cfg, CharacterSizeCVars.Handling, RefreshPullers);
        SubscribeLocalEvent<BodyRigShapeComponent, VentEnterAttemptEvent>(OnVent);
        SubscribeLocalEvent<BodyRigShapeComponent, CEZFallingDamageCalculateEvent>(OnFall);
    }

    private void RefreshMotion(bool enabled)
    {
        var query = AllEntityQuery<BodyRigShapeComponent, MovementSpeedModifierComponent>();
        while (query.MoveNext(out var uid, out _, out var speed))
            _movement.RefreshMovementSpeedModifiers(uid, speed, alsoFriction: true);
    }

    private void RefreshPullers(bool enabled)
    {
        var query = AllEntityQuery<PullerComponent, MovementSpeedModifierComponent>();
        while (query.MoveNext(out var uid, out var puller, out var speed))
        {
            if (puller.Pulling != null)
                _movement.RefreshMovementSpeedModifiers(uid, speed);
        }
    }

    private static void OnRideSpeed(EntityUid uid, WGShoulderRideComponent component, RefreshMovementSpeedModifiersEvent args)
    {
        args.ModifySpeed(0.85f);
    }

    private void OnSpeed(EntityUid uid, BodyRigShapeComponent component, RefreshMovementSpeedModifiersEvent args)
    {
        if (_standing.IsDown(uid))
            args.ModifySpeed(Motion(uid, component.Metrics).Agility);
    }

    private void OnFriction(Entity<BodyRigShapeComponent> ent, ref RefreshFrictionModifiersEvent args)
    {
        var agility = Motion(ent, ent.Comp.Metrics).Agility;
        args.ModifyFriction(agility);
        args.ModifyAcceleration(agility);
    }

    private void OnWeightless(Entity<BodyRigShapeComponent> ent, ref RefreshWeightlessModifiersEvent args)
    {
        var agility = Motion(ent, ent.Comp.Metrics).Agility;
        args.WeightlessAcceleration *= agility;
        args.WeightlessFriction *= agility;
        args.WeightlessFrictionNoInput *= agility;
    }

    private void OnFall(EntityUid uid, BodyRigShapeComponent shape, CEZFallingDamageCalculateEvent args)
    {
        // CE also raises this event on anyone underneath the falling entity.
        if (args.Fallen == uid && MovementEnabled)
            args.DamageMultiplier *= shape.Metrics.FallImpact;
    }

    /// <summary>Scale a successful slip once, after footwear and surface checks.</summary>
    public float SlipMomentum(EntityUid uid) => MovementEnabled ? _shape.Metrics(uid).SlipMomentum : 1f;

    /// <summary>Only repositioning cargo uses leverage. Moving a person uses the existing mass contest.</summary>
    public float ObjectPush(EntityUid user, EntityUid target)
    {
        return _cfg.GetCVar(CharacterSizeCVars.Handling) && !HasComp<MobStateComponent>(target)
            ? _shape.Metrics(user).ObjectPush
            : 1f;
    }

    private void OnVent(EntityUid uid, BodyRigShapeComponent component, VentEnterAttemptEvent args)
    {
        if (_cfg.GetCVar(CharacterSizeCVars.Clearance) && !component.Metrics.FitsVent)
            args.Cancel();
    }

    /// <summary>Powered suits compensate for movement penalties without changing physical mass or clearance.</summary>
    public CharacterSizeMetrics Motion(EntityUid uid) => Motion(uid, _shape.Metrics(uid));

    private CharacterSizeMetrics Motion(EntityUid uid, CharacterSizeMetrics metrics)
    {
        return !MovementEnabled || metrics.Effort > 1f && _suits.SupportsLoad(uid)
            ? CharacterSizeMetrics.Standard
            : metrics;
    }

    /// <summary>SuitTank marks pressure suits on both sides. Most have no built-in equip delay.</summary>
    public TimeSpan SuitDelay(EntityUid wearer, EntityUid item, TimeSpan normal)
    {
        if (!HasComp<WGSuitTankStorageComponent>(item))
            return normal;

        var effort = Motion(wearer).Effort;
        return normal > TimeSpan.Zero
            ? normal * effort
            : TimeSpan.FromSeconds(Math.Max(0f, effort - 1f) * 2f);
    }

    /// <summary>Keep footwear, terrain and stealth modifiers when adjusting a step.</summary>
    public AudioParams Footstep(EntityUid uid, AudioParams audio)
    {
        var amplitude = MovementEnabled ? _shape.Metrics(uid).Footfall : 1f;
        if (amplitude == 1f)
            return audio;

        return audio.WithVolume(audio.Volume + 20f * MathF.Log10(amplitude))
            .WithPitchScale(audio.Pitch * (1f - (amplitude - 1f) * 0.25f))
            .WithMaxDistance(audio.MaxDistance * MathF.Sqrt(amplitude));
    }

    /// <summary>Relative load, limited so even the heaviest patient can still be dragged.</summary>
    public float LoadRatio(EntityUid carrier, EntityUid load)
    {
        if (!_cfg.GetCVar(CharacterSizeCVars.Handling)
            || !TryComp<PhysicsComponent>(carrier, out var actor) || actor.Mass <= 0f
            || !TryComp<PhysicsComponent>(load, out var cargo) || cargo.Mass <= 0f)
            return 1f;

        var ratio = cargo.Mass / actor.Mass;
        if (ratio > 1f && _suits.SupportsLoad(carrier))
            ratio = Math.Max(1f, ratio * 0.5f);
        return Math.Clamp(ratio, 0.5f, 3f);
    }

    /// <summary>Adjust the existing slowdown, never granting a speed boost for dragging something.</summary>
    public (float Walk, float Sprint) Drag(EntityUid carrier, EntityUid load, float walk, float sprint)
    {
        if (!_cfg.GetCVar(CharacterSizeCVars.Handling)
            || !HasComp<BodyRigShapeComponent>(carrier) && !HasComp<BodyRigShapeComponent>(load))
            return (walk, sprint);

        // Patients have a physical mass. Cargo already encodes its burden in the held speed modifier.
        var ratio = HasComp<HumanoidAppearanceComponent>(load)
            ? LoadRatio(carrier, load)
            : 1f / _shape.Size(carrier);
        return (Adjusted(walk), Adjusted(sprint));

        float Adjusted(float modifier)
        {
            if (modifier <= 0f || modifier >= 1f)
                return modifier;

            var penalty = (1f - modifier) * ratio;
            return Math.Clamp(1f - penalty, Math.Min(0.25f, modifier), 1f);
        }
    }
}
