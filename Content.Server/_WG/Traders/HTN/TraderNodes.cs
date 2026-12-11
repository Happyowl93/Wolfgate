using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Shared._WG.Traders;

namespace Content.Server._WG.Traders.HTN;

/// <summary>A step of a trader eating someone left dead or dying in his place.</summary>
public abstract partial class TraderDevourStepOperator : HTNOperator
{
    protected TraderDevourSystem Devour = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        Devour = sysManager.GetEntitySystem<TraderDevourSystem>();
    }
}

/// <summary>Swallows the body he stands over, and stays at it until it is down.</summary>
public sealed partial class TraderDevourEatOperator : TraderDevourStepOperator
{
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        return Devour.Eat(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner))
            ? HTNOperatorStatus.Finished : HTNOperatorStatus.Continuing;
    }
}
