using Content.Server._WG.Numob.Ship;
using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;

namespace Content.Server._WG.Numob.HTN.Preconditions;

/// <summary>Met for a mob that is a ship's crewman.</summary>
public sealed partial class MobShipCrewPrecondition : HTNPrecondition
{
    [Dependency] private IEntityManager _entManager = default!;

    public override bool IsMet(NPCBlackboard blackboard)
    {
        return _entManager.HasComponent<MobShipCrewComponent>(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
    }
}
