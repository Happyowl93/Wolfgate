using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators;

/// <summary>Makes a mob with nowhere to flee to turn and fight for its stand time.</summary>
[NumobRequires(typeof(MobPullBackComponent))]
public sealed partial class MobStandOperator : MobOperator
{
    [Dependency] private IEntityManager _entManager = default!;

    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);
        _entManager.System<MobPullBackSystem>()
            .Stand(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner), MobPullBackReason.NoRoute);
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        return HTNOperatorStatus.Finished;
    }
}
