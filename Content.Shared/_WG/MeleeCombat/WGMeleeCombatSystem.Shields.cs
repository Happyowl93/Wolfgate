using System.Numerics;
using Content.Shared.Blocking.Components;
using Content.Shared.Damage.Components;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Popups;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Player;

namespace Content.Shared._WG.MeleeCombat;

public sealed partial class WGMeleeCombatSystem
{
    [Dependency] private ItemToggleSystem _toggle = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;

    #region Shields

    /// <summary>A switched-on hand shield. Guarding with one in hand raises it: a wider, cheaper guard that also meets shots.</summary>
    public EntityUid? HeldShield(EntityUid user)
    {
        foreach (var item in _hands.EnumerateHeld(user))
        {
            if (TryComp<BlockingComponent>(item, out var blocking) && !blocking.IsClothing && _toggle.IsActivated(item))
                return item;
        }

        return null;
    }

    /// <summary>The way a hit on <paramref name="user"/> came from: back along a moving shot, else toward whoever dealt it.</summary>
    public Vector2? IncomingDirection(EntityUid user, EntityUid? shot, EntityUid? origin)
    {
        if (shot is { } moving && TryComp<PhysicsComponent>(moving, out var physics))
        {
            var velocity = _physics.GetMapLinearVelocity(moving, physics);
            if (velocity.LengthSquared() > 0.01f)
                return -velocity;
        }

        if (origin is { } source && source != user && !TerminatingOrDeleted(source))
            return _transform.GetWorldPosition(source) - _transform.GetWorldPosition(user);

        return null;
    }

    /// <summary>Whether <paramref name="shield"/> is raised against a hit from <paramref name="from"/>: held up in a guard facing it.</summary>
    public bool ShieldCovers(EntityUid user, EntityUid shield, Vector2? from)
    {
        if (from is not { } direction || direction.LengthSquared() < 1e-6f ||
            !TryComp<WGMeleeCombatantComponent>(user, out var combatant) || !combatant.Guarding || IsExposed(user) ||
            HeldShield(user) != shield)
            return false;

        var point = _transform.GetWorldPosition(user) + Vector2.Normalize(direction);
        return FacesPoint(user, point, Stat(user, HeldWeapon(user), WGMeleeStat.GuardArc));
    }

    /// <summary>
    /// A raised shield takes a hit: the guard pays for its damage as for a heavy blow, cheapened by the shield, and gives
    /// way if it can't, letting the hit through. The shield may be a held one or a body's own, such as the Zaslon augment.
    /// Server-side; a client takes its word.
    /// </summary>
    public bool TryShieldTake(EntityUid user, EntityUid shield, float damage, EntityUid? source)
    {
        if (_net.IsClient)
            return true;

        if (!TryComp<WGMeleeCombatantComponent>(user, out var combatant))
            return false;

        // Nobody predicts a shot landing, so the shield stands in as the predictor and every client sees the effect.
        var defense = HeldWeapon(user);
        var cost = damage * Stat(user, defense, WGMeleeStat.GuardStaminaRatio);
        if (HeldShield(user) == null)
            cost *= Stat(user, shield, WGMeleeStat.ShieldGuardCost);
        if (!TryComp<StaminaComponent>(user, out var stamina) ||
            _stamina.TryTakeStamina(user, cost, stamina, source, shield))
        {
            combatant.LastExertion = _timing.CurTime;
            Effect(WGMeleeEffect.Guarded, user, source, shield, shield);
            return true;
        }

        Effect(WGMeleeEffect.GuardBroken, user, source, shield, shield, Facing(user));
        SetGuarding((user, combatant), false);
        Expose(user, defense, Seconds(user, defense, WGMeleeStat.GuardBreakTime));
        _popup.PopupEntity(Loc.GetString("wg-melee-guard-broken-self"), user, user, PopupType.MediumCaution);
        _popup.PopupEntity(Loc.GetString("wg-melee-guard-broken", ("target", user)), user,
            Filter.PvsExcept(user, entityManager: EntityManager), true, PopupType.MediumCaution);
        return false;
    }

    #endregion
}
