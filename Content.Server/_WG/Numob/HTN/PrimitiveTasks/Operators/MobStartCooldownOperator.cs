using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators;

/// <summary>
/// Starts a cooldown that <c>MobCooldownPrecondition</c> with the same key waits out, for a random time from
/// <see cref="Min"/> to <see cref="Max"/>. It starts when the plan runs, not when the plan is weighed.
/// </summary>
[NumobRequires]
public sealed partial class MobStartCooldownOperator : MobOperator
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;

    /// <summary>Blackboard key of the time the cooldown ends.</summary>
    [DataField(required: true)]
    public string Key = string.Empty;

    /// <summary>Shortest cooldown.</summary>
    [DataField]
    public TimeSpan Min;

    /// <summary>Longest cooldown. A value below <see cref="Min"/> counts as Min.</summary>
    [DataField]
    public TimeSpan Max;

    protected override Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var min = (float) Min.TotalSeconds;
        var seconds = _random.NextFloat(min, MathF.Max(min, (float) Max.TotalSeconds));
        return Task.FromResult<(bool Valid, Dictionary<string, object>? Effects)>((true, new Dictionary<string, object>
        {
            { Key, _timing.CurTime + TimeSpan.FromSeconds(seconds) },
        }));
    }
}
