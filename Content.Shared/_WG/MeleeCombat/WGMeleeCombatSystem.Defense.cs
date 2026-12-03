using System.Numerics;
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

    /// <summary>
    /// Raises guard. A guard raised as a <paramref name="read"/> can bind, and opens a parry window when raised fresh off
    /// cooldown; a reflex guard (an NPC's) does neither. Raising guard ends a bait.
    /// </summary>
    public bool TryRaiseGuard(Entity<WGMeleeCombatantComponent> ent, bool read = true)
    {
        var (uid, combatant) = ent;
        if (combatant.Guarding || combatant.WindupWeapon != null || !CanFight(uid) || IsExposed(uid))
            return false;

        var now = _timing.CurTime;
        var weapon = HeldWeapon(uid);
        combatant.GuardRaisedAt = now;
        combatant.Reading = read;
        combatant.BaitUntil = TimeSpan.Zero;
        if (read && now >= combatant.ParryReadyAt && !IsVulnerable(uid))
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
        {
            ent.Comp.ParryWindowEnd = TimeSpan.Zero;
            if (ent.Comp.Guarding)
                ent.Comp.GuardLoweredAt = _timing.CurTime;
        }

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
    /// evasion, a bait, a guard, a parry, a deflection, a bind or a clash; false when it lands, after breaking whatever
    /// it broke on the way.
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
            if (defender.EvadeRefund)
            {
                defender.EvadeRefund = false;
                Dirty(target, defender);
                _stamina.TakeStaminaDamage(target, -Stat(target, defense, WGMeleeStat.DodgeEvadeRefund), visual: false);
            }

            _popup.PopupPredicted(Loc.GetString("wg-melee-evaded", ("target", target)), target, attacker,
                PopupType.Small);
            Defended(target, attacker, weapon, WGMeleeDefense.Evaded);
            return true;
        }

        var arc = Stat(target, defense, WGMeleeStat.GuardArc);
        if (now < defender.BaitUntil && Faces(target, attacker, arc))
        {
            Bite(attacker, weapon, (target, defender), defense);
            return true;
        }

        // A heavy blow meeting a heavy nearly ready crosses it.
        if (heavy && defender.WindupWeapon is { } windup && Faces(target, attacker, Stat(target, windup, WGMeleeStat.GuardArc)) &&
            WindupShare(defender) >= Stat(target, windup, WGMeleeStat.ClashWindupShare))
        {
            Clash(attacker, weapon, target, windup);
            return true;
        }

        if (!defender.Guarding || IsExposed(target) || !Faces(target, attacker, arc))
        {
            Land(attacker, target, weapon, defender, mode, damage);
            return false;
        }

        var vulnerable = IsVulnerable(target);
        var riposte = TryComp<WGMeleeCombatantComponent>(attacker, out var striker) && Riposting(striker);
        var deflect = false;
        if (!vulnerable && !riposte && now < defender.ParryWindowEnd)
        {
            if (!heavy)
            {
                Parry(attacker, weapon, (target, defender), defense);
                return true;
            }

            // A heavy blow is too much to throw back; a fresh guard turns it aside instead.
            deflect = true;
        }
        // A bind is a late read: a guard raised just too late to parry, against a blow it saw coming.
        else if (!vulnerable && !riposte && defender.Reading && now >= defender.BindReadyAt &&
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
        if (deflect)
            cost *= Stat(target, defense, WGMeleeStat.DeflectGuardCost);

        if (!TryComp<StaminaComponent>(target, out var stamina) ||
            _stamina.TryTakeStamina(target, cost, stamina, attacker, weapon))
        {
            if (deflect)
            {
                Deflect(attacker, weapon, (target, defender), defense);
                return true;
            }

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

    /// <summary>
    /// A light blow met fresh: the attacker is thrown open, the defender catches its breath and its next light blow is
    /// a riposte.
    /// </summary>
    private void Parry(EntityUid attacker, EntityUid weapon, Entity<WGMeleeCombatantComponent> defender, EntityUid defense)
    {
        var now = _timing.CurTime;
        Expose(attacker, weapon, Seconds(attacker, weapon, WGMeleeStat.ExposedTime));
        LockAttacks(attacker, Seconds(defender, defense, WGMeleeStat.ParryAttackLock));
        _stamina.TakeStaminaDamage(attacker, Stat(defender, defense, WGMeleeStat.ParryAttackerStamina),
            source: defender, with: defense, visual: false);
        _stamina.TakeStaminaDamage(defender, -Stat(defender, defense, WGMeleeStat.ParryStaminaRefund), visual: false);

        defender.Comp.RiposteUntil = now + Seconds(defender, defense, WGMeleeStat.RiposteTime);
        defender.Comp.ParryReadyAt = now + Seconds(defender, defense, WGMeleeStat.ParryRecovery);
        defender.Comp.ParryWindowEnd = now;
        Dirty(defender);

        _audio.PlayPredicted(ParrySound, defender, attacker);
        _popup.PopupPredicted(Loc.GetString("wg-melee-parried", ("target", defender.Owner), ("attacker", attacker)),
            defender, attacker, PopupType.Medium);
        Defended(defender, attacker, weapon, WGMeleeDefense.Parried);
    }

    /// <summary>A heavy blow turned aside by a fresh guard: the attacker staggers, and the guard holds cheaply.</summary>
    private void Deflect(EntityUid attacker, EntityUid weapon, Entity<WGMeleeCombatantComponent> defender, EntityUid defense)
    {
        LockAttacks(attacker, Seconds(defender, defense, WGMeleeStat.DeflectAttackLock));
        _stamina.TakeStaminaDamage(attacker, Stat(defender, defense, WGMeleeStat.DeflectAttackerStamina),
            source: defender, with: defense, visual: false);

        defender.Comp.ParryWindowEnd = _timing.CurTime;
        Dirty(defender);

        _audio.PlayPredicted(ParrySound, defender, attacker);
        _popup.PopupPredicted(Loc.GetString("wg-melee-deflected", ("target", defender.Owner), ("attacker", attacker)),
            defender, attacker, PopupType.Medium);
        Defended(defender, attacker, weapon, WGMeleeDefense.Deflected);
    }

    /// <summary>A blow met by a guard raised just after the parry window: the attacker is held up, the defender recovers.</summary>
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
    /// A blow thrown into a bait: it's slipped, and the attacker is thrown open, can't attack and tires. Biting twice in
    /// a row puts it down.
    /// </summary>
    private void Bite(EntityUid attacker, EntityUid weapon, Entity<WGMeleeCombatantComponent> baiter, EntityUid bait)
    {
        var now = _timing.CurTime;
        baiter.Comp.BaitUntil = TimeSpan.Zero;
        Dirty(baiter);

        Expose(attacker, weapon, Seconds(attacker, weapon, WGMeleeStat.ExposedTime));
        LockAttacks(attacker, Seconds(baiter, bait, WGMeleeStat.BaitAttackLock));
        _stamina.TakeStaminaDamage(attacker, Stat(baiter, bait, WGMeleeStat.BaitTargetStamina), source: baiter,
            with: bait, visual: false);

        var status = Status(attacker);
        status.BaitStacks++;
        status.BaitStacksResetAt = now + Seconds(baiter, bait, WGMeleeStat.BaitStackTime);
        if (status.BaitStacks >= 2)
        {
            status.BaitStacks = 0;
            _stun.TryKnockdown(attacker, Seconds(baiter, bait, WGMeleeStat.BaitKnockdownTime), true);
        }

        Dirty(attacker, status);
        _audio.PlayPredicted(ParrySound, baiter, attacker);
        _popup.PopupPredicted(Loc.GetString("wg-melee-baited", ("target", attacker), ("user", baiter.Owner)),
            baiter, attacker, PopupType.MediumCaution);
        Defended(baiter, attacker, weapon, WGMeleeDefense.Baited);
    }

    /// <summary>
    /// A heavy blow meets a heavy nearly ready. The stronger by a clear margin knocks the other's weapon away;
    /// otherwise both reel.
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
