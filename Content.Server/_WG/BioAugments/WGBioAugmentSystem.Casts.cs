using System.Numerics;
using Content.Server.Beam;
using Content.Server.Body.Components;
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared._WG.BioAugments;
using Content.Shared.Actions;
using Content.Shared.Buckle.Components;
using Content.Shared.Damage;
using Content.Shared.FixedPoint;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Components;
using Content.Shared.Throwing;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Spawners;

namespace Content.Server._WG.BioAugments;

/// <summary>A stationary acid pool or a scald that travels with its victim.</summary>
[RegisterComponent]
public sealed partial class WGBioSecretionComponent : Component
{
    public EntityUid Source;
    public int Damage;
    public int Pulses;
    public bool Pool;
    public EntityUid? Splatter;
    public TimeSpan NextPulse;
}

public sealed partial class WGBioAugmentSystem
{
    [Dependency] private GunSystem _gun = default!;
    [Dependency] private ThrowingSystem _throwing = default!;
    [Dependency] private BeamSystem _beam = default!;
    [Dependency] private WGBioSwarmSystem _swarm = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;

    private const string Spines = "WGSpineGlands";
    private const string Tendril = "WGAbductingTendril";

    /// <summary>Charge only after the action system validates access and the mutation accepts the target.</summary>
    private bool Spend(Entity<WGBioHostComponent> ent, BaseActionEvent args, float doses, string sound)
    {
        var state = ent.Comp.Reserve;
        var cost = (int) (doses * WGBioReserve.Units);
        if (state.Fuel < cost)
        {
            _popup.PopupEntity(Loc.GetString("wg-bio-insufficient"), ent, ent);
            return false;
        }

        args.Handled = true;
        var before = state.Fuel;
        state.Fuel -= cost;
        WarnDepletion(ent, before, state.Fuel);
        Refresh(ent, ent.Comp);
        _audio.PlayPvs(new SoundPathSpecifier($"/Audio/_WG/BioAugments/{sound}.ogg"), ent);
        return true;
    }

    private void OnSpines(Entity<WGBioHostComponent> ent, ref WGBioSpinesEvent args)
    {
        var stage = ActiveStage(ent, Spines);
        if (args.Handled || stage == 0)
            return;

        if (_swarm.Covered(ent))
        {
            _popup.PopupEntity(Loc.GetString("wg-bio-shrouded"), ent, ent);
            return;
        }

        var origin = _transform.GetMapCoordinates(ent);
        var offset = _transform.ToMapCoordinates(args.Target).Position - origin.Position;
        var range = 3 + 2 * stage;
        if (offset.LengthSquared() < 0.01f || offset.LengthSquared() > range * range ||
            !Spend(ent, args, stage * 0.5f, "spines"))
            return;

        const float speed = 18f;
        for (var i = 0; i < stage; i++)
        {
            var barb = Spawn("WGBioBarb", origin);
            Comp<TimedDespawnComponent>(barb).Lifetime = range / speed;
            var angle = Angle.FromDegrees((i - (stage - 1) / 2f) * 2);
            _gun.ShootProjectile(barb, angle.RotateVec(offset), default, ent, ent, speed);
        }
    }

    private void OnTendril(Entity<WGBioHostComponent> ent, ref WGBioTendrilEvent args)
    {
        var target = args.Target;
        var stage = ActiveStage(ent, Tendril);
        if (args.Handled || stage == 0 || target == ent.Owner || !HasComp<MobStateComponent>(target) ||
            _mobs.IsDead(target) || Transform(target).Anchored || HasComp<ThrownItemComponent>(target) ||
            CompOrNull<BuckleComponent>(target) is { Buckled: true })
            return;

        var offset = _transform.GetWorldPosition(ent) - _transform.GetWorldPosition(target);
        var distance = offset.Length();
        if (distance <= 1f || distance > 2 + 2 * stage || !Spend(ent, args, 2, "tendril"))
            return;

        _beam.TryCreateBeam(ent, target, "WGBioTether");
        _throwing.TryThrow(target, offset * ((distance - 0.8f) / distance), 12f, ent, pushbackRatio: 0f,
            compensateFriction: true, recoil: false, animated: false, playSound: false, doSpin: false);
    }

    private void OnTransfusion(Entity<WGBioHostComponent> ent, ref WGBioTransfusionEvent args)
    {
        var target = args.Target;
        var stage = ActiveStage(ent, "WGSymbioticTransfusion");
        if (args.Handled || stage == 0 || target == ent.Owner || !HasComp<BloodstreamComponent>(target) ||
            !HasComp<MobStateComponent>(target) || _mobs.IsDead(target) ||
            !TryComp<DamageableComponent>(target, out var injury) ||
            !Array.Exists(Physical, type => injury.Damage.DamageDict.TryGetValue(type, out var value) && value > 0) ||
            !Spend(ent, args, 3, "transfusion"))
            return;

        var heal = new DamageSpecifier();
        foreach (var type in Physical)
            heal.DamageDict[type] = FixedPoint2.New(-2 - 2 * stage);
        if (!_routing.TryApplyDamage(target, heal, origin: ent, ignoreResistances: true))
            _damage.TryChangeDamage(target, heal, ignoreResistances: true, origin: ent);
    }

    private void OnShroud(Entity<WGBioHostComponent> ent, ref WGBioShroudEvent args)
    {
        var stage = ActiveStage(ent, "WGAmberShroud");
        if (args.Handled || stage == 0 || !Spend(ent, args, 4, "shroud"))
            return;

        var cloud = Spawn("WGBioShroud", _transform.ToMapCoordinates(args.Target));
        Comp<TimedDespawnComponent>(cloud).Lifetime = 3 + 3 * stage;
    }

    private void OnAcid(Entity<WGBioHostComponent> ent, ref WGBioAcidEvent args)
    {
        var stage = ActiveStage(ent, "WGCorrosiveSecretion");
        if (args.Handled || stage == 0 || !Spend(ent, args, 2, "acid"))
            return;

        var pool = Spawn("WGBioPool", _transform.ToMapCoordinates(args.Target));
        var acid = AddComp<WGBioSecretionComponent>(pool);
        acid.Source = ent;
        acid.Pool = true;
        acid.Damage = 1 + 2 * stage;
        acid.Pulses = 4;
        acid.NextPulse = _time.CurTime;
    }

    private void OnBoil(Entity<WGBioHostComponent> ent, ref WGBioBoilEvent args)
    {
        var stage = ActiveStage(ent, "WGBloodBoil");
        if (args.Handled || stage == 0 || !Spend(ent, args, 4, "boil"))
            return;

        var center = _transform.ToMapCoordinates(args.Target);
        foreach (var target in Exposed(center, 2f))
        {
            if (target == ent.Owner || !HasComp<BloodstreamComponent>(target))
                continue;

            var scald = EnsureComp<WGBioSecretionComponent>(target);
            if (scald.Pulses > 0 && scald.Damage > 2 + stage)
                continue;

            if (!Exists(scald.Splatter))
                scald.Splatter = SpawnAttachedTo("WGBioScald", new EntityCoordinates(target, Vector2.Zero));

            scald.Source = ent;
            scald.Damage = 2 + stage;
            if (scald.Pulses == 0)
                scald.NextPulse = _time.CurTime + TimeSpan.FromSeconds(1);
            scald.Pulses = 6;
            _popup.PopupEntity(Loc.GetString("wg-bio-boiling"), target, target);
        }
    }

    /// <summary>The same splatter stays attached across refreshes until the last pulse.</summary>
    private void OnSecretionShutdown(Entity<WGBioSecretionComponent> ent, ref ComponentShutdown args)
    {
        QueueDel(ent.Comp.Splatter);
    }

    /// <summary>Exclude dead creatures and bodies behind walls from both splash effects.</summary>
    private IEnumerable<EntityUid> Exposed(MapCoordinates center, float range)
    {
        foreach (var target in _lookup.GetEntitiesInRange<MobStateComponent>(center, range))
        {
            if (!_mobs.IsDead(target.Owner) && _interaction.InRangeUnobstructed(center, target.Owner, range))
                yield return target.Owner;
        }
    }

    /// <summary>Acid checks occupancy each pulse. Blood boil stays on one victim and never stacks.</summary>
    private void UpdateSecretions(TimeSpan now)
    {
        var query = EntityQueryEnumerator<WGBioSecretionComponent>();
        while (query.MoveNext(out var uid, out var effect))
        {
            if (effect.Pulses == 0 || effect.NextPulse > now)
                continue;

            effect.NextPulse += TimeSpan.FromSeconds(1);
            var damage = new DamageSpecifier();
            damage.DamageDict[effect.Pool ? "Caustic" : "Heat"] = FixedPoint2.New(effect.Damage);
            EntityUid? source = Exists(effect.Source) ? effect.Source : null;
            if (effect.Pool)
            {
                foreach (var target in Exposed(_transform.GetMapCoordinates(uid), 1.5f))
                    _damage.TryChangeDamage(target, damage, origin: source);
            }
            else if (!_mobs.IsDead(uid))
                _damage.TryChangeDamage(uid, damage, origin: source);

            if (--effect.Pulses == 0)
                RemCompDeferred<WGBioSecretionComponent>(uid);
        }
    }
}
