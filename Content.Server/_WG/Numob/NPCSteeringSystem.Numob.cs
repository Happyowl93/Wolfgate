using System.Numerics;
using Content.Server._WG.NpcCrew.Components;
using Content.Server._WG.Numob;
using Content.Server.NPC.Components;
using Content.Shared.Movement.Components;

namespace Content.Server.NPC.Systems;

/// <summary>Mob AI hooks in NPC steering.</summary>
public sealed partial class NPCSteeringSystem
{
    [Dependency] private NumobSystem _numob = default!;
    [Dependency] private MobWindowCareSystem _mobWindowCare = default!;

    /// <summary>Whether a mob with window care leaves the obstacle alone, as smashing it would vent the room.</summary>
    private bool MobSparesObstacle(EntityUid uid, EntityUid obstacle)
    {
        return _numob.Running && _mobWindowCare.SparesObstacle(uid, obstacle);
    }

    /// <summary>Makes a mob on a walking search walk in place of sprinting, unless it is in combat or senses a hostile.</summary>
    private void MobSearchWalk(EntityUid uid, InputMoverComponent mover)
    {
        if (!_numob.Running || !TryComp<MobSearchComponent>(uid, out var search) || HasComp<WGCrewComponent>(uid))
            return;

        mover.CurTickWalkMovement = Vector2.Zero;
        if (!search.Walking
            || mover.CurTickSprintMovement == Vector2.Zero
            || HasComp<NPCRangedCombatComponent>(uid)
            || HasComp<NPCMeleeCombatComponent>(uid)
            || TryComp<MobSensesComponent>(uid, out var senses) && senses.Hostile != null)
            return;

        mover.CurTickWalkMovement = mover.CurTickSprintMovement;
        mover.CurTickSprintMovement = Vector2.Zero;
    }
}
