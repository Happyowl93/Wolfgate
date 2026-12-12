using Content.Server._WG.NpcCrew.Components;
using Content.Server._WG.NpcCrew.Systems;
using Content.Server._WG.Numob;
using Content.Server._WG.Numob.HTN;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._WG.NpcCrew.HTN;

/// <summary>At battle stations: a crewman who fights on sight draws his weapon, anyone else puts his away.</summary>
[NumobRequires(typeof(WGCrewComponent))]
public sealed partial class WGCrewStationsOperator : HTNOperator
{
    private MobInventorySystem _inventory = default!;
    private WGCrewReadinessSystem _readiness = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _inventory = sysManager.GetEntitySystem<MobInventorySystem>();
        _readiness = sysManager.GetEntitySystem<WGCrewReadinessSystem>();
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (_readiness.StandsToArms(owner))
            _inventory.TryDraw(owner);
        else
            _inventory.TryHolster(owner);
        return HTNOperatorStatus.Finished;
    }
}
