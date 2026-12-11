using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Points;

/// <summary>
/// Picks where the mob's command sends it: the point to move to, retreat to or hold, or the one it follows or
/// attacks. No plan once it is there.
/// </summary>
[NumobRequires]
public sealed partial class MobPickCommandPointOperator : MobPointOperator
{
    private MobCommandSystem _commands = default!;

    /// <summary>Blackboard key the range that counts as there goes in.</summary>
    [DataField, NumobKey(true)]
    public string RangeKey = "CommandRange";

    public MobPickCommandPointOperator()
    {
        TargetKey = "CommandCoordinates";
    }

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _commands = sysManager.GetEntitySystem<MobCommandSystem>();
    }

    protected override Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!_commands.TryGetGoal(owner, out var goal, out var range) || _commands.AtGoal(owner))
            return Task.FromResult<(bool Valid, Dictionary<string, object>? Effects)>((false, null));

        return Task.FromResult<(bool Valid, Dictionary<string, object>? Effects)>((true, new Dictionary<string, object>
        {
            { TargetKey, goal },
            { RangeKey, range },
        }));
    }
}
