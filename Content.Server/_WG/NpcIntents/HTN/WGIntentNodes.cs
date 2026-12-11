using Content.Server._WG.Numob.HTN;
using Content.Server.NPC;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._WG.NpcIntents.HTN;

/// <summary>Ends its walk off, wherever that got it; it walks off once for each engagement.</summary>
[NumobRequires(typeof(WGNpcIntentComponent))]
public sealed partial class WGIntentWalkedOffOperator : HTNOperator
{
    private WGNpcIntentSystem _intents = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _intents = sysManager.GetEntitySystem<WGNpcIntentSystem>();
    }

    // The plan's end, not this step's: a walk that found no way through has ended too.
    public override void PlanShutdown(NPCBlackboard blackboard)
    {
        base.PlanShutdown(blackboard);
        _intents.WalkedOff(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
    }
}
