using System.Numerics;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.Damage.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Content.Shared.Weapons.Melee;
using Content.Shared.Wieldable.Components;

namespace Content.Shared._WG.MeleeCombat;

public sealed partial class WGMeleeCombatSystem
{
    #region Guard

    /// <summary>The guard key: down raises guard, or feints during a windup; up lowers it.</summary>
    public void GuardKey(EntityUid uid, bool down)
    {
        if (!TryComp<WGMeleeCombatantComponent>(uid, out var combatant))
            return;

        if (!down)
        {
            if (combatant.Guarding)
                SetGuarding((uid, combatant), false);
            return;
        }

        if (combatant.WindupWeapon != null)
        {
            TryFeint((uid, combatant));
            return;
        }

        TryRaiseGuard((uid, combatant));
    }

    /// <summary>Raises guard. Raised fresh off cooldown, it opens a parry window unless <paramref name="parry"/> is false.</summary>
    public bool TryRaiseGuard(Entity<WGMeleeCombatantComponent> ent, bool parry = true)
    {
        var (uid, combatant) = ent;
        if (combatant.Guarding || combatant.WindupWeapon != null || !CanFight(uid) || IsExposed(uid))
            return false;

        var now = _timing.CurTime;
        var weapon = HeldWeapon(uid);
        combatant.GuardRaisedAt = now;
        if (parry && now >= combatant.ParryReadyAt && !IsVulnerable(uid))
        {
            var window = Stat(uid, weapon, WGMeleeStat.ParryWindow);
            if (now < combatant.BindBonusUntil)
                window += Stat(uid, weapon, WGMeleeStat.BindParryBonus);
            combatant.ParryWindowEnd = now + TimeSpan.FromSeconds(MathF.Max(window, 0f));
            combatant.ParryReadyAt = now + Seconds(uid, weapon, WGMeleeStat.ParryCooldown);
        }

        SetGuarding(ent, true);
        return true;
    }

    public void SetGuarding(Entity<WGMeleeCombatantComponent> ent, bool guarding)
    {
        if (!guarding)
            ent.Comp.ParryWindowEnd = TimeSpan.Zero;

        ent.Comp.Guarding = guarding;
        Dirty(ent);
        _movementSpeed.RefreshMovementSpeedModifiers(ent);
    }

    public void LowerGuard(EntityUid uid)
    {
        if (TryComp<WGMeleeCombatantComponent>(uid, out var combatant) && combatant.Guarding)
            SetGuarding((uid, combatant), false);
    }

    private void OnCombatantSpeed(Entity<WGMeleeCombatantComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        if (ent.Comp.Guarding)
        {
            var speed = Stat(ent, HeldWeapon(ent), WGMeleeStat.GuardSpeed);
            args.ModifySpeed(speed, speed);
        }

        if (ent.Comp.WindupWeapon is { } weapon)
        {
            var speed = Stat(ent, weapon, WGMeleeStat.WindupSpeed);
            args.ModifySpeed(speed, speed);
        }
    }

    #endregion

    #region Defense

    /// <summary>
    /// Called by the melee system for each body a blow is about to land on. Returns true when the blow is stopped by an
    /// evasion, a guard, a parry, a bind or a clash; false when it lands, after breaking whatever it broke on the way.
    /// </summary>
    public bool TryDefend(EntityUid attacker, EntityUid target, EntityUid weapon, MeleeWeaponComponent melee, bool heavy)
    {
        var damage = _melee.GetDamage(weapon, attacker, melee).GetTotal().Float();
        var mode = CurrentMode(attacker, weapon);

        if (!TryComp<WGMeleeCombatantComponent>(target, out var defender))
        {
            Land(attacker, target, weapon, null, mode, damage);
            return false;
        }

        var now = _timing.CurTime;
        var defense = HeldWeapon(target);

        if (now < defender.EvadeUntil)
        {
            _popup.PopupPredicted(Loc.GetString("wg-melee-evaded", ("target", target)), target, attacker,
                PopupType.Small);
            Defended(target, attacker, weapon, WGMeleeDefense.Evaded);
            return true;
        }

        // A heavy blow meeting a heavy nearly ready crosses it.
        if (heavy && defender.WindupWeapon is { } windup && Faces(target, attacker, Stat(target, windup, WGMeleeStat.GuardArc)) &&
            WindupShare(defender) >= Stat(target, windup, WGMeleeStat.ClashWindupShare))
        {
            Clash(attacker, weapon, target, windup);
            return true;
        }

        if (!defender.Guarding || IsExposed(target) ||
            !Faces(target, attacker, Stat(target, defense, WGMeleeStat.GuardArc)))
        {
            Land(attacker, target, weapon, defender, mode, damage);
            return false;
        }

        var vulnerable = IsVulnerable(target);
        var riposte = TryComp<WGMeleeCombatantComponent>(attacker, out var striker) && now < striker.RiposteUntil;
        if (!vulnerable && !riposte && now < defender.ParryWindowEnd)
        {
            if (heavy)
                Clash(attacker, weapon, target, defense);
            else
                Parry(attacker, weapon, (target, defender), defense);
            return true;
        }

        // A bind is a read: a guard raised just now, at the region the blow aims for.
        var region = AimedRegion(attacker);
        if (now >= defender.BindReadyAt && region != TargetBodyPart.Torso && region == AimedRegion(target) &&
            now - defender.GuardRaisedAt <= Seconds(target, defense, WGMeleeStat.BindWindow))
        {
            Bind(attacker, weapon, (target, defender), defense);
            return true;
        }

        var cost = damage * Stat(target, defense, WGMeleeStat.GuardStaminaRatio) * mode.GuardDrainMultiplier;
        if (defense == target)
            cost *= Stat(target, defense, WGMeleeStat.UnarmedGuardMultiplier);
        if (vulnerable)
            cost *= 2f;

        if (!TryComp<StaminaComponent>(target, out var stamina) ||
            _stamina.TryTakeStamina(target, cost, stamina, attacker, weapon))
        {
            _audio.PlayPredicted(GuardSound, target, attacker);
            Defended(target, attacker, weapon, WGMeleeDefense.Guarded);
            return true;
        }

        // The guard gives way: the blow lands and leaves the body open.
        SetGuarding((target, defender), false);
        Expose(target, defense, Seconds(target, defense, WGMeleeStat.GuardBreakTime));
        _popup.PopupPredicted(Loc.GetString("wg-melee-guard-broken-self"),
            Loc.GetString("wg-melee-guard-broken", ("target", target)), target, attacker, PopupType.MediumCaution);
        Land(attacker, target, weapon, defender, mode, damage);
        return false;
    }

    /// <summary>A blow that lands breaks an early windup and staggers by its mode.</summary>
    private void Land(EntityUid attacker, EntityUid target, EntityUid weapon, WGMeleeCombatantComponent? defender,
        WGMeleeModePrototype mode, float damage)
    {
        // Past the commit point the heavy keeps coming: the blow still hurts, but only an early read stops it.
        if (defender is { WindupWeapon: { } windup } &&
            WindupShare(defender) < Stat(target, windup, WGMeleeStat.WindupCommitShare))
        {
            CancelWindup((target, defender));
            _stamina.TakeStaminaDamage(target, Stat(target, windup, WGMeleeStat.InterruptStamina), source: attacker,
                with: weapon, visual: false);
            _popup.PopupPredicted(Loc.GetString("wg-melee-interrupted-self"),
                Loc.GetString("wg-melee-interrupted", ("target", target)), target, attacker, PopupType.SmallCaution);
        }

        if (mode.StaggerStamina > 0f && damage > 0f)
        {
            _stamina.TakeStaminaDamage(target, mode.StaggerStamina * damage, source: attacker, with: weapon,
                visual: false);
        }
    }

    /// <summary>A light blow met fresh: the attacker is thrown open and the defender's next blow is a riposte.</summary>
    private void Parry(EntityUid attacker, EntityUid weapon, Entity<WGMeleeCombatantComponent> defender, EntityUid defense)
    {
        var now = _timing.CurTime;
        Expose(attacker, weapon, Seconds(attacker, weapon, WGMeleeStat.ExposedTime));
        LockAttacks(attacker, Seconds(defender, defense, WGMeleeStat.ParryAttackLock));
        _stamina.TakeStaminaDamage(attacker, Stat(defender, defense, WGMeleeStat.ParryAttackerStamina),
            source: defender, with: defense, visual: false);

        defender.Comp.RiposteUntil = now + Seconds(defender, defense, WGMeleeStat.RiposteTime);
        defender.Comp.ParryReadyAt = now;
        defender.Comp.ParryWindowEnd = now;
        Dirty(defender);

        _audio.PlayPredicted(ParrySound, defender, attacker);
        _popup.PopupPredicted(Loc.GetString("wg-melee-parried", ("target", defender.Owner), ("attacker", attacker)),
            defender, attacker, PopupType.Medium);
        Defended(defender, attacker, weapon, WGMeleeDefense.Parried);
    }

    /// <summary>A blow read at the part it aimed for: the weapons lock, the attacker is held up, the defender recovers.</summary>
    private void Bind(EntityUid attacker, EntityUid weapon, Entity<WGMeleeCombatantComponent> defender, EntityUid defense)
    {
        var now = _timing.CurTime;
        var locked = Seconds(defender, defense, WGMeleeStat.BindAttackLock);
        LockAttacks(attacker, locked);
        Slow(attacker, Status(attacker), Stat(attacker, weapon, WGMeleeStat.ExposedSpeed), locked);
        Dirty(attacker, Status(attacker));

        _stamina.TakeStaminaDamage(defender, -Stat(defender, defense, WGMeleeStat.BindStaminaRefund), visual: false);
        defender.Comp.BindBonusUntil = now + Seconds(defender, defense, WGMeleeStat.BindBonusTime);
        defender.Comp.BindReadyAt = now + Seconds(defender, defense, WGMeleeStat.BindCooldown);
        Dirty(defender);

        _audio.PlayPredicted(GuardSound, defender, attacker);
        _popup.PopupPredicted(Loc.GetString("wg-melee-bind", ("target", defender.Owner), ("attacker", attacker)),
            defender, attacker, PopupType.Medium);
        Defended(defender, attacker, weapon, WGMeleeDefense.Bound);
    }

    /// <summary>
    /// Two heavy blows, or a heavy blow into a fresh guard, meet. The stronger by a clear margin knocks the other's
    /// weapon away; otherwise both reel.
    /// </summary>
    private void Clash(EntityUid attacker, EntityUid weapon, EntityUid defender, EntityUid defense)
    {
        if (TryComp<WGMeleeCombatantComponent>(defender, out var defending))
            CancelWindup((defender, defending));

        var attack = ClashPower(attacker, weapon);
        var guard = ClashPower(defender, defense);
        var margin = Stat(attacker, weapon, WGMeleeStat.ClashMargin);

        _audio.PlayPredicted(ClashSound, defender, attacker);
        Defended(defender, attacker, weapon, WGMeleeDefense.Clashed);

        if (attack >= guard * margin)
        {
            Disarm(defender, defense, attacker);
            return;
        }

        if (guard >= attack * margin)
        {
            Disarm(attacker, weapon, defender);
            return;
        }

        foreach (var (body, held) in new[] { (attacker, weapon), (defender, defense) })
        {
            _stamina.TakeStaminaDamage(body, Stat(body, held, WGMeleeStat.ClashDrawStamina), visual: false);
            LockAttacks(body, Seconds(body, held, WGMeleeStat.ClashAttackLock));
        }

        _popup.PopupPredicted(Loc.GetString("wg-melee-clash", ("target", defender), ("attacker", attacker)),
            defender, attacker, PopupType.Medium);
    }

    private float ClashPower(EntityUid body, EntityUid weapon)
    {
        if (!TryComp<MeleeWeaponComponent>(weapon, out var melee))
            return 0f;

        var power = HeavyDamage(body, weapon, melee) * CurrentMode(body, weapon).ClashMultiplier;
        if (TryComp<WieldableComponent>(weapon, out var wieldable) && wieldable.Wielded)
            power *= Stat(body, weapon, WGMeleeStat.ClashWieldedBonus);
        if (TryComp<StaminaComponent>(body, out var stamina) && stamina.CritThreshold > 0f)
            power *= 1f - 0.5f * Math.Clamp(stamina.StaminaDamage / stamina.CritThreshold, 0f, 1f);
        return power;
    }

    /// <summary>
    /// A weapon's damage as a heavy blow, whether or not its body is releasing one, so both sides of a clash weigh
    /// alike and the swinging side gets no free edge.
    /// </summary>
    private float HeavyDamage(EntityUid body, EntityUid weapon, MeleeWeaponComponent melee)
    {
        if (!TryComp<WGMeleeCombatantComponent>(body, out var combatant))
            return _melee.GetDamage(weapon, body, melee).GetTotal().Float();

        var releasing = combatant.Releasing;
        combatant.Releasing = true;
        var damage = _melee.GetDamage(weapon, body, melee).GetTotal().Float();
        combatant.Releasing = releasing;
        return damage;
    }

    /// <summary>The loser of a clash: its weapon flies aside and it's left open.</summary>
    private void Disarm(EntityUid loser, EntityUid weapon, EntityUid winner)
    {
        Expose(loser, weapon, Seconds(loser, weapon, WGMeleeStat.ExposedTime));
        _popup.PopupPredicted(Loc.GetString("wg-melee-clash-won", ("winner", winner), ("loser", loser)),
            loser, winner, PopupType.MediumCaution);

        // Moving an item out of someone else's hand doesn't predict cleanly; the server does it.
        if (weapon == loser || !_net.IsServer || !_hands.TryDrop(loser, weapon, checkActionBlocker: false))
            return;

        var away = _transform.GetWorldPosition(loser) - _transform.GetWorldPosition(winner);
        var side = away.LengthSquared() > 1e-6f ? new Vector2(-away.Y, away.X) / away.Length() : Vector2.UnitX;
        _throwing.TryThrow(weapon, side * 1.5f, 6f, recoil: false, playSound: false);
    }

    private void Defended(EntityUid defender, EntityUid attacker, EntityUid weapon, WGMeleeDefense defense)
    {
        var ev = new WGMeleeDefendedEvent(attacker, weapon, defense);
        RaiseLocalEvent(defender, ref ev);
    }

    #endregion
}
