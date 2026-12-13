using System.Numerics;
using Content.Server._WG.NpcCrew.Components;
using Content.Server._WG.Numob;
using Content.Server._WG.Numob.Ship;
using Content.Server.NPC.Components;
using Content.Shared.Movement.Components;

namespace Content.Server.NPC.Systems;

/// <summary>Numob hooks in NPC steering.</summary>
public sealed partial class NPCSteeringSystem
{
    [Dependency] private NumobSystem _numob = default!;
    [Dependency] private MobWindowCareSystem _mobWindowCare = default!;

    /// <summary>Whether a mob with window care leaves the obstacle alone, as smashing it would vent the room.</summary>
    private bool MobSparesObstacle(EntityUid uid, EntityUid obstacle)
    {
        return _numob.Running && _mobWindowCare.SparesObstacle(uid, obstacle);
    }

    /// <summary>Makes a mob on a walking search or a calm walk move at walking speed, unless it is in danger.</summary>
    private void MobSearchWalk(EntityUid uid, InputMoverComponent mover)
    {
        var crew = HasComp<WGCrewComponent>(uid);
        if (crew && !HasComp<MobShipCrewComponent>(uid))
            return;

        // Cleared before any return, so turning numob off or ending a walk leaves no walk input behind. The crew's
        // own walk hook ran just before and already cleared or set it.
        if (!crew)
            mover.CurTickWalkMovement = Vector2.Zero;
        if (!_numob.Running
            || mover.CurTickSprintMovement == Vector2.Zero
            || HasComp<NPCRangedCombatComponent>(uid)
            || HasComp<NPCMeleeCombatComponent>(uid)
            || !TryComp<MobSensesComponent>(uid, out var senses)
            || senses.Hostile != null)
            return;

        var now = _timing.CurTime;
        var searching = TryComp<MobSearchComponent>(uid, out var search) && search.Walking && now < search.Until;
        var calm = senses.Walk && now >= senses.AlertUntil && now >= senses.ThreatUntil;
        if (!searching && !calm)
            return;

        mover.CurTickWalkMovement = mover.CurTickSprintMovement;
        mover.CurTickSprintMovement = Vector2.Zero;
    }
}
