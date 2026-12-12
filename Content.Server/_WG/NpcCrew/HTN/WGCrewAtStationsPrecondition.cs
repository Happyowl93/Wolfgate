using Content.Server._WG.NpcCrew.Components;
using Content.Server._WG.NpcCrew.Systems;
using Content.Server._WG.Numob.HTN;
using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;

namespace Content.Server._WG.NpcCrew.HTN;

/// <summary>The ship is at battle stations and this role has no console duty.</summary>
[NumobRequires(typeof(WGCrewComponent))]
public sealed partial class WGCrewAtStationsPrecondition : HTNPrecondition
{
    [Dependency] private IEntityManager _entManager = default!;

    public override bool IsMet(NPCBlackboard blackboard)
    {
        return _entManager.System<WGCrewReadinessSystem>().AtStations(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
    }
}
