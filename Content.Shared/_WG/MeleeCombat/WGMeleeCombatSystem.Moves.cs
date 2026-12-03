using System.Numerics;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Examine;
using Content.Shared.FixedPoint;
using Content.Shared.Item;
using Content.Shared.Popups;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Prototypes;

namespace Content.Shared._WG.MeleeCombat;

public sealed partial class WGMeleeCombatSystem
{
    /// <summary>The mode of a weapon that offers none, so a blow always has one.</summary>
    private static readonly WGMeleeModePrototype NoMode = new();

    #region Windup

    private void OnWindupStart(WGHeavyWindupStartEvent msg, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is { } user && GetEntity(msg.Weapon) is { Valid: true } weapon)
            TryStartWindup(user, weapon);
    }

    /// <summary>Starts winding up a heavy blow, paying its stamina up front. The blow lands when the windup ends.</summary>
    public bool TryStartWindup(EntityUid user, EntityUid weapon)
    {
        if (!TryComp<WGMeleeCombatantComponent>(user, out var combatant) || combatant.WindupWeapon != null ||
            !_melee.TryGetWeapon(user, out var held, out var melee) || held != weapon ||
            !CanFight(user) || IsAttackLocked(user) || melee.NextAttack > _timing.CurTime)
            return false;

        var cost = SwingCost(user, weapon, WGMeleeStat.HeavyStaminaCost);
        if (!CanAfford(user, cost))
        {
            TooTired(user);
            return false;
        }

        _stamina.TakeStaminaDamage(user, cost, visual: false, immediate: false);

        var rate = MathF.Max(_melee.GetAttackRate(weapon, user, melee), 0.01f);
        var seconds = Math.Clamp(Stat(user, weapon, WGMeleeStat.WindupTime) / rate,
            Stat(user, weapon, WGMeleeStat.WindupMin),
            MathF.Max(Stat(user, weapon, WGMeleeStat.WindupMax), Stat(user, weapon, WGMeleeStat.WindupMin)));
        seconds *= CurrentMode(user, weapon).WindupMultiplier;

        var now = _timing.CurTime;
        combatant.Guarding = false;
        combatant.ParryWindowEnd = TimeSpan.Zero;
        combatant.WindupWeapon = weapon;
        combatant.WindupStart = now;
        combatant.WindupEnd = now + TimeSpan.FromSeconds(MathF.Max(seconds, 0f));
        Dirty(user, combatant);
        _movementSpeed.RefreshMovementSpeedModifiers(user);

        _audio.PlayPredicted(WindupSound, user, user);
        _popup.PopupPredicted(null, Loc.GetString("wg-melee-windup", ("user", user), ("weapon", weapon)), user, user,
            PopupType.SmallCaution);
        return true;
    }

    /// <summary>How far through its windup a body is, from 0 to 1.</summary>
    public float WindupShare(WGMeleeCombatantComponent combatant)
    {
        var length = (combatant.WindupEnd - combatant.WindupStart).TotalSeconds;
        if (combatant.WindupWeapon == null)
            return 0f;
        if (length <= 0)
            return 1f;

        return (float) Math.Clamp((_timing.CurTime - combatant.WindupStart).TotalSeconds / length, 0, 1);
    }

    private void EndWindup(Entity<WGMeleeCombatantComponent> ent)
    {
        if (ent.Comp.WindupWeapon == null)
            return;

        ent.Comp.WindupWeapon = null;
        Dirty(ent);
        _movementSpeed.RefreshMovementSpeedModifiers(ent);
    }

    /// <summary>Drops a windup without its blow. The stamina it cost stays spent.</summary>
    public void CancelWindup(Entity<WGMeleeCombatantComponent> ent)
    {
        EndWindup(ent);
    }

    #endregion

    #region Feint

    /// <summary>
    /// Breaks off a windup. Anyone in front who raised guard against it is caught: their parry is spent and they're
    /// vulnerable for a while.
    /// </summary>
    private void TryFeint(Entity<WGMeleeCombatantComponent> ent)
    {
        var (uid, combatant) = ent;
        if (combatant.WindupWeapon is not { } weapon)
            return;

        var now = _timing.CurTime;
        if (now < combatant.NextFeint)
        {
            _popup.PopupClient(Loc.GetString("wg-melee-feint-cooldown"), uid, uid, PopupType.Small);
            return;
        }

        var cost = Stat(uid, weapon, WGMeleeStat.FeintStaminaCost);
        if (!CanAfford(uid, cost))
        {
            TooTired(uid);
            return;
        }

        _stamina.TakeStaminaDamage(uid, cost, visual: false, immediate: false);
        var range = TryComp<MeleeWeaponComponent>(weapon, out var melee) ? melee.Range : 1.5f;
        var arc = Stat(uid, weapon, WGMeleeStat.GuardArc);
        var vulnerable = Seconds(uid, weapon, WGMeleeStat.FeintVulnerableTime);

        foreach (var other in _lookup.GetEntitiesInRange<WGMeleeCombatantComponent>(Transform(uid).Coordinates, range))
        {
            if (other.Owner == uid || !other.Comp.Guarding || other.Comp.GuardRaisedAt < combatant.WindupStart ||
                !Faces(uid, other, arc))
                continue;

            var status = Status(other);
            status.VulnerableUntil = now + vulnerable;
            Dirty(other, status);
            other.Comp.ParryWindowEnd = now;
            other.Comp.ParryReadyAt = now + Seconds(other, HeldWeapon(other), WGMeleeStat.ParryCooldown);
            Dirty(other);
            _popup.PopupPredicted(Loc.GetString("wg-melee-feinted", ("target", other.Owner), ("user", uid)), other,
                uid, PopupType.MediumCaution);
        }

        combatant.NextFeint = now + Seconds(uid, weapon, WGMeleeStat.FeintCooldown);
        CancelWindup(ent);
        _audio.PlayPredicted(FeintSound, uid, uid);
    }

    #endregion

    #region Dodge

    /// <summary>Dashes the way the body is moving, or straight back, and slips blows for a moment.</summary>
    public bool TryDodge(EntityUid uid)
    {
        if (!TryComp<WGMeleeCombatantComponent>(uid, out var combatant) || !CanFight(uid) ||
            _gravity.IsWeightless(uid))
            return false;

        var now = _timing.CurTime;
        if (now < combatant.NextDodge)
            return false;

        var weapon = HeldWeapon(uid);
        if (now >= combatant.DodgeChainResetAt)
            combatant.DodgeChain = 0;

        var cost = Stat(uid, weapon, WGMeleeStat.DodgeStaminaCost) +
                   combatant.DodgeChain * Stat(uid, weapon, WGMeleeStat.DodgeChainCost);
        if (!CanAfford(uid, cost))
        {
            TooTired(uid);
            return false;
        }

        var direction = _mover.GetWishDir(uid);
        direction = direction.LengthSquared() > 1e-4f
            ? Vector2.Normalize(direction)
            : -_transform.GetWorldRotation(uid).ToWorldVec();

        _stamina.TakeStaminaDamage(uid, cost, visual: false, immediate: false);
        CancelWindup((uid, combatant));
        if (combatant.Guarding)
            SetGuarding((uid, combatant), false);

        _throwing.TryThrow(uid,
            direction * Stat(uid, weapon, WGMeleeStat.DodgeDistance),
            Stat(uid, weapon, WGMeleeStat.DodgeSpeed),
            user: null,
            pushbackRatio: 0,
            friction: null,
            compensateFriction: false,
            recoil: false,
            animated: false,
            playSound: false,
            doSpin: false);

        combatant.EvadeUntil = now + Seconds(uid, weapon, WGMeleeStat.DodgeEvadeTime);
        combatant.DodgeChain++;
        combatant.DodgeChainResetAt = now + Seconds(uid, weapon, WGMeleeStat.DodgeChainReset);
        combatant.NextDodge = now + Seconds(uid, weapon, WGMeleeStat.DodgeCooldown);
        Dirty(uid, combatant);

        _audio.PlayPredicted(DodgeSound, uid, uid);
        return true;
    }

    /// <summary>Dodges only while moving, so the key still works as alt for alt-clicks.</summary>
    private void OnDodgeKey(EntityUid uid)
    {
        if (_mover.GetWishDir(uid).LengthSquared() > 1e-4f)
            TryDodge(uid);
    }

    #endregion

    #region Bait

    /// <summary>
    /// Offers an opening at the targeted part to the nearest fighter in front. If they're aiming at that part too,
    /// they bite: they're thrown open, can't attack and tire, and biting twice in a row puts them down. A bait nobody
    /// takes costs the baiter.
    /// </summary>
    public bool TryBait(EntityUid uid)
    {
        if (!TryComp<WGMeleeCombatantComponent>(uid, out var combatant) || !CanFight(uid) ||
            combatant.WindupWeapon != null)
            return false;

        var now = _timing.CurTime;
        if (now < combatant.NextBait)
        {
            _popup.PopupClient(Loc.GetString("wg-melee-bait-cooldown"), uid, uid, PopupType.Small);
            return false;
        }

        // Everyone aims at the torso by default, so a torso bait would be a free hit, not a read.
        var region = AimedRegion(uid);
        if (region == TargetBodyPart.Torso)
        {
            _popup.PopupClient(Loc.GetString("wg-melee-bait-torso"), uid, uid, PopupType.Small);
            return false;
        }

        var weapon = HeldWeapon(uid);
        var range = TryComp<MeleeWeaponComponent>(weapon, out var melee) ? melee.Range : 1.5f;
        var arc = Stat(uid, weapon, WGMeleeStat.GuardArc);
        var position = _transform.GetWorldPosition(uid);

        EntityUid? target = null;
        var nearest = float.MaxValue;
        foreach (var other in _lookup.GetEntitiesInRange<WGMeleeCombatantComponent>(Transform(uid).Coordinates, range))
        {
            if (other.Owner == uid || !_mobState.IsAlive(other) || !Faces(uid, other, arc))
                continue;

            var distance = (_transform.GetWorldPosition(other) - position).LengthSquared();
            if (distance >= nearest)
                continue;

            nearest = distance;
            target = other;
        }

        if (target is not { } bitten)
        {
            _popup.PopupClient(Loc.GetString("wg-melee-bait-nobody"), uid, uid, PopupType.Small);
            return false;
        }

        combatant.NextBait = now + Seconds(uid, weapon, WGMeleeStat.BaitCooldown);
        Dirty(uid, combatant);

        if (region != AimedRegion(bitten) || IsExposed(bitten))
        {
            _stamina.TakeStaminaDamage(uid, Stat(uid, weapon, WGMeleeStat.BaitStaminaCost), visual: false,
                immediate: false);
            _popup.PopupPredicted(Loc.GetString("wg-melee-bait-missed-self"),
                Loc.GetString("wg-melee-bait-missed", ("user", uid)), uid, uid, PopupType.SmallCaution);
            return false;
        }

        var held = HeldWeapon(bitten);
        Expose(bitten, held, Seconds(bitten, held, WGMeleeStat.ExposedTime));
        LockAttacks(bitten, Seconds(uid, weapon, WGMeleeStat.BaitAttackLock));
        _stamina.TakeStaminaDamage(bitten, Stat(uid, weapon, WGMeleeStat.BaitTargetStamina), source: uid,
            visual: false);

        var status = Status(bitten);
        status.BaitStacks++;
        status.BaitStacksResetAt = now + Seconds(uid, weapon, WGMeleeStat.BaitStackTime);
        if (status.BaitStacks >= 2)
        {
            status.BaitStacks = 0;
            _stun.TryKnockdown(bitten, Seconds(uid, weapon, WGMeleeStat.BaitKnockdownTime), true);
        }

        Dirty(bitten, status);
        _audio.PlayPredicted(FeintSound, bitten, uid);
        _popup.PopupPredicted(Loc.GetString("wg-melee-baited", ("target", bitten), ("user", uid)), bitten, uid,
            PopupType.MediumCaution);
        return true;
    }

    #endregion

    #region Modes

    /// <summary>The attack modes a weapon offers: its own list, else the tuning's pick for its main damage type.</summary>
    public IReadOnlyList<ProtoId<WGMeleeModePrototype>> GetModes(EntityUid user, EntityUid weapon)
    {
        if (TryComp<WGMeleeModesComponent>(weapon, out var own) && own.Modes.Count > 0)
            return own.Modes;

        var tuning = TryComp<WGMeleeCombatantComponent>(user, out var combatant) ? combatant.Tuning : DefaultTuning;
        if (!_proto.TryIndex(tuning, out var proto))
            return Array.Empty<ProtoId<WGMeleeModePrototype>>();

        // Base damage, not GetDamage: the modes themselves change what GetDamage returns.
        if (TryComp<MeleeWeaponComponent>(weapon, out var melee))
        {
            ProtoId<DamageTypePrototype>? main = null;
            var most = FixedPoint2.Zero;
            foreach (var (type, amount) in melee.Damage.DamageDict)
            {
                if (amount <= most || !proto.AutoModes.ContainsKey(type))
                    continue;

                most = amount;
                main = type;
            }

            if (main is { } found)
                return proto.AutoModes[found];
        }

        return proto.FallbackModes;
    }

    /// <summary>The mode a weapon swings in now.</summary>
    public WGMeleeModePrototype CurrentMode(EntityUid user, EntityUid weapon)
    {
        var modes = GetModes(user, weapon);
        if (modes.Count == 0)
            return NoMode;

        var index = TryComp<WGMeleeModesComponent>(weapon, out var own) ? own.Index : 0;
        return _proto.TryIndex(modes[Math.Clamp(index, 0, modes.Count - 1)], out var mode) ? mode : NoMode;
    }

    /// <summary>Names a weapon's current attack mode and its others on examine.</summary>
    private void OnWeaponExamined(Entity<MeleeWeaponComponent> ent, ref ExaminedEvent args)
    {
        if (!HasComp<ItemComponent>(ent))
            return;

        var modes = GetModes(args.Examiner, ent);
        if (modes.Count == 0)
            return;

        var current = CurrentMode(args.Examiner, ent);
        var others = new List<string>();
        foreach (var id in modes)
        {
            if (id != current.ID && _proto.TryIndex(id, out var other))
                others.Add(Loc.GetString(other.Name));
        }

        args.PushMarkup(Loc.GetString("wg-melee-mode-examine",
            ("mode", Loc.GetString(current.Name)),
            ("description", Loc.GetString(current.Description)),
            ("others", string.Join(", ", others)),
            ("count", others.Count)));
    }

    private void OnCycleModeRequest(WGCycleMeleeModeEvent msg, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is { } user && HasComp<WGMeleeCombatantComponent>(user))
            CycleMode(user);
    }

    /// <summary>Switches the held weapon, or the fists, to its next attack mode.</summary>
    public void CycleMode(EntityUid uid)
    {
        var weapon = HeldWeapon(uid);
        var modes = GetModes(uid, weapon);
        if (modes.Count <= 1)
        {
            _popup.PopupClient(Loc.GetString("wg-melee-mode-single"), uid, uid, PopupType.Small);
            return;
        }

        var own = EnsureComp<WGMeleeModesComponent>(weapon);
        own.Index = (own.Index + 1) % modes.Count;
        Dirty(weapon, own);

        if (_proto.TryIndex(modes[own.Index], out var mode))
        {
            _popup.PopupClient(Loc.GetString("wg-melee-mode", ("mode", Loc.GetString(mode.Name)),
                ("description", Loc.GetString(mode.Description))), uid, uid, PopupType.Medium);
        }
    }

    #endregion
}
