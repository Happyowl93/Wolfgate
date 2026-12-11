using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Errands;

/// <summary>
/// Waits where it is for a random time from <see cref="Min"/> to <see cref="Max"/>, or from the seconds the blackboard
/// holds under <see cref="MinKey"/> and <see cref="MaxKey"/>.
/// </summary>
[NumobRequires]
public sealed partial class MobWaitOperator : MobOperator
{
    private const string UntilKey = "MobWaitUntil";

    [Dependency] private IEntityManager _entManager = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;

    /// <summary>Shortest wait.</summary>
    [DataField]
    public TimeSpan Min = TimeSpan.FromSeconds(1);

    /// <summary>Longest wait. A value below <see cref="Min"/> counts as Min.</summary>
    [DataField]
    public TimeSpan Max;

    /// <summary>Blackboard key whose seconds replace <see cref="Min"/> when it is set.</summary>
    [DataField, NumobKey(false)]
    public string? MinKey;

    /// <summary>Blackboard key whose seconds replace <see cref="Max"/> when it is set.</summary>
    [DataField, NumobKey(false)]
    public string? MaxKey;

    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);
        var min = Seconds(blackboard, MinKey, Min);
        var seconds = _random.NextFloat(min, MathF.Max(min, Seconds(blackboard, MaxKey, Max)));
        blackboard.SetValue(UntilKey, _timing.CurTime + TimeSpan.FromSeconds(seconds));
    }

    private float Seconds(NPCBlackboard blackboard, string? key, TimeSpan fallback)
    {
        return key != null && blackboard.TryGetValue<float>(key, out var seconds, _entManager)
            ? seconds
            : (float) fallback.TotalSeconds;
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        return blackboard.TryGetValue<TimeSpan>(UntilKey, out var until, _entManager) && _timing.CurTime < until
            ? HTNOperatorStatus.Continuing
            : HTNOperatorStatus.Finished;
    }

    public override void TaskShutdown(NPCBlackboard blackboard, HTNOperatorStatus status)
    {
        base.TaskShutdown(blackboard, status);
        blackboard.Remove<TimeSpan>(UntilKey);
    }
}
