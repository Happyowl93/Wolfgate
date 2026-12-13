using Content.Server.Weapons.Melee;
using Content.Shared._WG.MeleeCombat;
using Content.Shared.Damage.Components;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Map;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob;

/// <summary>
/// Makes melee mobs answer their target's heavy windups and openings, and back off when out of breath.
/// </summary>
public sealed partial class MobMeleeReactSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private MeleeFootworkSystem _footwork = default!;
    [Dependency] private MeleeWeaponSystem _melee = default!;
    [Dependency] private MobHeavyAttackSystem _heavy = default!;
    [Dependency] private NumobSystem _ai = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private WGMeleeCombatSystem _combat = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<MobMeleeReactComponent, WGNpcGuardAttemptEvent>(OnGuardAttempt);
    }

    /// <summary>Takes over the answer to a heavy windup from the reflex guard.</summary>
    private void OnGuardAttempt(Entity<MobMeleeReactComponent> ent, ref WGNpcGuardAttemptEvent args)
    {
        if (args.Heavy && _ai.Running && !HoldsGun(ent))
            args.Cancelled = true;
    }

    public override void Update(float frameTime)
    {
        if (!_ai.Running)
            return;

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<MobMeleeReactComponent, MobSensesComponent, WGMeleeCombatantComponent>();
        while (query.MoveNext(out var uid, out var react, out var senses, out var combatant))
        {
            if (now < react.NextCheck)
                continue;

            react.NextCheck = now + TimeSpan.FromSeconds(react.Interval);
            if (senses.Hostile is not { } target
                || !Exists(target)
                || !senses.HostileVisible
                || senses.HostileDistance > react.Range
                || !_combat.CanFight(uid)
                || HoldsGun(uid))
            {
                react.Pending = MobMeleeAnswer.None;
                react.DodgeNext = false;
                react.TargetWinding = false;
                react.WasOpen = false;
                react.Resting = false;
                continue;
            }

            Look((uid, react), combatant, target, now);
        }
    }

    private bool HoldsGun(EntityUid uid)
    {
        return HasComp<GunComponent>(_combat.HeldWeapon(uid));
    }

    /// <summary>One look at the target: rest, answer a windup, press an opening.</summary>
    private void Look(Entity<MobMeleeReactComponent> ent, WGMeleeCombatantComponent combatant, EntityUid target,
        TimeSpan now)
    {
        var (uid, react) = ent;
        var at = _transform.GetMapCoordinates(target);
        var distance = (at.Position - _transform.GetWorldPosition(uid)).Length();
        var reach = _melee.TryGetWeapon(target, out var foeWeapon, out var foeMelee)
            ? _combat.SwingRange(target, foeWeapon, foeMelee.Range)
            : distance;

        if (react.RestAbove > 0f && TryComp<StaminaComponent>(uid, out var stamina))
        {
            if (!react.Resting && stamina.StaminaDamage >= react.RestAbove && combatant.WindupWeapon == null)
            {
                react.Resting = true;
                Note(uid, MobDecisionKind.MeleeRest, MobMeleeStat.Rests, at);
            }
            else if (react.Resting && stamina.StaminaDamage <= react.RestBelow)
            {
                react.Resting = false;
            }

            if (react.Resting)
                _footwork.GiveGround(uid, reach * react.RestRange, now + TimeSpan.FromSeconds(react.Linger));
        }

        if (!TryComp<WGMeleeCombatantComponent>(target, out var foe))
            return;

        if (react.DodgeNext)
        {
            react.DodgeNext = false;
            _combat.TryDodge(uid);
        }

        if (foe.WindupWeapon != null
            && foe.WindupStart != react.SeenWindup
            && distance <= reach + react.StepMargin
            && _combat.Faces(uid, target, react.SeeArc))
        {
            react.SeenWindup = foe.WindupStart;
            react.Pending = Pick(react);
            react.ActAt = foe.WindupStart + TimeSpan.FromSeconds(_random.NextFloat(react.ReactMin, react.ReactMax));
            var parryAt = foe.WindupEnd - TimeSpan.FromSeconds(react.ParryLead);
            if (react.Pending == MobMeleeAnswer.Parry && parryAt > react.ActAt)
                react.ActAt = parryAt;
        }

        if (react.Pending != MobMeleeAnswer.None && now >= react.ActAt)
        {
            var answer = react.Pending;
            react.Pending = MobMeleeAnswer.None;
            // A windup that was broken off before the answer came needs none.
            if (foe.WindupWeapon != null)
                Answer(ent, combatant, target, foe, answer, reach, at);
        }

        if (react.TargetWinding && foe.WindupWeapon == null)
            react.OpenUntil = now + TimeSpan.FromSeconds(react.PunishWindow);

        react.TargetWinding = foe.WindupWeapon != null;
        var open = now < react.OpenUntil
            || _combat.IsExposed(target)
            || _combat.IsVulnerable(target)
            || _combat.IsAttackLocked(target)
            || TryComp<StaminaComponent>(target, out var foeStamina) && foeStamina.Critical;

        if (open && !react.WasOpen && !react.Resting && combatant.WindupWeapon == null
            && _random.Prob(react.PunishChance))
        {
            _heavy.Want(uid, target, now + TimeSpan.FromSeconds(react.PunishWindow));
            Note(uid, MobDecisionKind.MeleePunish, MobMeleeStat.Punishes, at);
        }

        react.WasOpen = open;
    }

    /// <summary>Records an answer on the mob and counts it for its family.</summary>
    private void Note(EntityUid uid, MobDecisionKind kind, MobMeleeStat stat, MapCoordinates at)
    {
        _ai.Record(uid, kind, at);
        _ai.TallyMelee(uid, stat);
    }

    /// <summary>Picks an answer to a heavy windup by weight.</summary>
    private MobMeleeAnswer Pick(MobMeleeReactComponent react)
    {
        var roll = _random.NextFloat(react.Guard + react.Parry + react.StepBack + react.Dodge + react.Clash);
        if ((roll -= react.Parry) < 0f)
            return MobMeleeAnswer.Parry;

        if ((roll -= react.StepBack) < 0f)
            return MobMeleeAnswer.StepBack;

        if ((roll -= react.Dodge) < 0f)
            return MobMeleeAnswer.Dodge;

        if ((roll -= react.Clash) < 0f)
            return MobMeleeAnswer.Clash;

        return MobMeleeAnswer.Guard;
    }

    private void Answer(Entity<MobMeleeReactComponent> ent,
        WGMeleeCombatantComponent combatant,
        EntityUid target,
        WGMeleeCombatantComponent foe,
        MobMeleeAnswer answer,
        float reach,
        MapCoordinates at)
    {
        var (uid, react) = ent;
        var until = foe.WindupEnd + TimeSpan.FromSeconds(react.Linger);
        switch (answer)
        {
            case MobMeleeAnswer.Parry:
                if (RaiseGuard(uid, combatant, at, until, true))
                    Note(uid, MobDecisionKind.MeleeParry, MobMeleeStat.Parries, at);
                break;
            case MobMeleeAnswer.StepBack:
                _footwork.GiveGround(uid, reach + react.StepMargin, until);
                Note(uid, MobDecisionKind.MeleeStepBack, MobMeleeStat.StepBacks, at);
                break;
            case MobMeleeAnswer.Dodge:
                // The dodge goes the way the mob moves, so it starts backing off and dodges at its next look.
                _footwork.GiveGround(uid, reach + react.StepMargin, until);
                react.DodgeNext = true;
                Note(uid, MobDecisionKind.MeleeDodge, MobMeleeStat.Dodges, at);
                break;
            case MobMeleeAnswer.Clash when combatant.WindupWeapon == null:
                _heavy.Want(uid, target, foe.WindupEnd);
                Note(uid, MobDecisionKind.MeleeClash, MobMeleeStat.Clashes, at);
                break;
            default:
                if (RaiseGuard(uid, combatant, at, until, false))
                    Note(uid, MobDecisionKind.MeleeGuard, MobMeleeStat.Guards, at);
                break;
        }
    }

    /// <summary>Turns the mob to the position and raises its guard until the time.</summary>
    private bool RaiseGuard(EntityUid uid,
        WGMeleeCombatantComponent combatant,
        MapCoordinates at,
        TimeSpan until,
        bool parry)
    {
        var toward = at.Position - _transform.GetWorldPosition(uid);
        if (toward.LengthSquared() > 1e-6f)
            _transform.SetWorldRotation(uid, toward.ToWorldAngle());

        if (!_combat.TryRaiseGuard((uid, combatant), parry))
            return false;

        combatant.NpcGuardUntil = until;
        return true;
    }
}
