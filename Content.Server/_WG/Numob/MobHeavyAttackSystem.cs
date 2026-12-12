using Content.Server.NPC.Components;
using Content.Server.Weapons.Melee;
using Content.Shared._WG.MeleeCombat;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Systems;
using Robust.Shared.Map;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob;

/// <summary>Makes mobs in melee wind up heavy attacks and release them when the windup ends.</summary>
public sealed partial class MobHeavyAttackSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private NumobSystem _ai = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private MeleeWeaponSystem _melee = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private WGMeleeCombatSystem _combat = default!;

    private readonly List<EntityUid> _targets = new();

    public override void Update(float frameTime)
    {
        if (!_ai.Running)
            return;

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<MobHeavyAttackComponent, NPCMeleeCombatComponent, WGMeleeCombatantComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var heavy, out var npc, out var combatant, out var xform))
        {
            if (combatant.WindupWeapon == null && now < heavy.NextTry
                || !Exists(npc.Target)
                || !_melee.TryGetWeapon(uid, out var weapon, out var melee))
                continue;

            var position = _transform.GetWorldPosition(xform);
            var toTarget = _transform.GetWorldPosition(npc.Target) - position;
            var range = _combat.SwingRange(uid, weapon, melee.Range);

            if (combatant.WindupWeapon is { } winding)
            {
                if (winding != weapon || now < combatant.WindupEnd)
                    continue;

                var hits = _melee.ArcRayCast(position,
                    toTarget.ToWorldAngle(),
                    _combat.SwingAngle(uid, weapon, melee.Angle),
                    range,
                    xform.MapID,
                    uid);
                if (AllyIn(uid, hits))
                {
                    _combat.EndWindup((uid, combatant));
                    continue;
                }

                _targets.Clear();
                _targets.AddRange(hits);
                _melee.AttemptHeavyAttack(uid, weapon, melee, _targets, new EntityCoordinates(npc.Target, default));
                continue;
            }

            if (now < heavy.NextTry || melee.NextAttack > now || toTarget.Length() > range)
                continue;

            heavy.NextTry = now + heavy.Cooldown;
            var chance = TryComp<WGMeleeCombatantComponent>(npc.Target, out var target) && target.Guarding
                ? heavy.GuardChance
                : heavy.Chance;
            if (!_random.Prob(chance))
                continue;

            var arc = _melee.ArcRayCast(position,
                toTarget.ToWorldAngle(),
                _combat.SwingAngle(uid, weapon, melee.Angle),
                range,
                xform.MapID,
                uid);
            if (!AllyIn(uid, arc))
                _combat.TryStartWindup(uid, weapon);
        }
    }

    /// <summary>Whether an ally of the mob that isn't dead, downed included, is in a swing's arc.</summary>
    private bool AllyIn(EntityUid uid, HashSet<EntityUid> arc)
    {
        foreach (var hit in arc)
        {
            if (!_mobState.IsDead(hit) && _ai.IsAlly(uid, hit))
                return true;
        }

        return false;
    }
}
