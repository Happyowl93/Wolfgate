using Content.Server.NPC.HTN;
using Content.Shared._WG.MeleeCombat;
using Content.Shared.Damage.Components;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._WG.MeleeCombat;

/// <summary>
/// NPC fighters read telegraphs: one that can see a heavy blow wound up at it turns and raises guard, after a moment's
/// reaction, until the blow has passed, if it has the stamina to spare. It guards but never parries.
/// </summary>
public sealed class WGMeleeNpcGuardSystem : EntitySystem
{
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private WGMeleeCombatSystem _combat = default!;

    /// <summary>Seconds between checks; a windup lasts several of them.</summary>
    private const float Interval = 0.1f;

    /// <summary>Stamina damage past which an NPC saves its stamina instead of guarding.</summary>
    private const float MaxStaminaDamage = 60f;

    /// <summary>Degrees in front of an NPC in which it sees a windup; blows from behind catch it unguarded.</summary>
    private const float VisionArc = 180f;

    /// <summary>How far into a windup an NPC reacts to it.</summary>
    private static readonly TimeSpan Reaction = TimeSpan.FromSeconds(0.25);

    /// <summary>How long after a blow lands an NPC keeps its guard up.</summary>
    private static readonly TimeSpan Linger = TimeSpan.FromSeconds(0.4);

    private float _accumulator;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        _accumulator += frameTime;
        if (_accumulator < Interval)
            return;

        _accumulator -= Interval;
        var now = _timing.CurTime;

        var guards = EntityQueryEnumerator<WGMeleeCombatantComponent, HTNComponent>();
        while (guards.MoveNext(out var uid, out var combatant, out _))
        {
            if (combatant.Guarding && combatant.NpcGuardUntil != TimeSpan.Zero && now >= combatant.NpcGuardUntil)
            {
                combatant.NpcGuardUntil = TimeSpan.Zero;
                _combat.LowerGuard(uid);
            }
        }

        var attackers = EntityQueryEnumerator<WGMeleeCombatantComponent>();
        while (attackers.MoveNext(out var attacker, out var winding))
        {
            if (winding.WindupWeapon is not { } weapon || now - winding.WindupStart < Reaction)
                continue;

            var range = TryComp<MeleeWeaponComponent>(weapon, out var melee) ? melee.Range + 0.5f : 2f;
            foreach (var npc in _lookup.GetEntitiesInRange<WGMeleeCombatantComponent>(Transform(attacker).Coordinates, range))
            {
                if (npc.Owner == attacker || npc.Comp.Guarding || !HasComp<HTNComponent>(npc) ||
                    HasComp<ActorComponent>(npc) || !_combat.CanFight(npc) ||
                    TryComp<StaminaComponent>(npc, out var stamina) && stamina.StaminaDamage > MaxStaminaDamage ||
                    !_combat.Faces(npc, attacker, VisionArc))
                    continue;

                var toward = _transform.GetWorldPosition(attacker) - _transform.GetWorldPosition(npc);
                if (toward.LengthSquared() > 1e-6f)
                    _transform.SetWorldRotation(npc, toward.ToWorldAngle());

                if (_combat.TryRaiseGuard(npc, parry: false))
                    npc.Comp.NpcGuardUntil = winding.WindupEnd + Linger;
            }
        }
    }
}
