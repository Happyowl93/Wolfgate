using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Robust.Shared.Random;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators;

/// <summary>Waits a random time between Min and Max seconds.</summary>
public sealed partial class MobWaitRandomOperator : HTNOperator
{
    [Dependency] private IEntityManager _entManager = default!;
    [Dependency] private IRobustRandom _random = default!;

    private const string Key = "MobWaitTime";

    /// <summary>Shortest wait in seconds.</summary>
    [DataField(required: true)]
    public float Min;

    /// <summary>Longest wait in seconds.</summary>
    [DataField(required: true)]
    public float Max;

    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);
        blackboard.SetValue(Key, _random.NextFloat(Min, Max));
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        if (!blackboard.TryGetValue<float>(Key, out var timer, _entManager))
            return HTNOperatorStatus.Finished;

        timer -= frameTime;
        blackboard.SetValue(Key, timer);
        return timer <= 0f ? HTNOperatorStatus.Finished : HTNOperatorStatus.Continuing;
    }

    public override void TaskShutdown(NPCBlackboard blackboard, HTNOperatorStatus status)
    {
        base.TaskShutdown(blackboard, status);
        blackboard.Remove<float>(Key);
    }
}
