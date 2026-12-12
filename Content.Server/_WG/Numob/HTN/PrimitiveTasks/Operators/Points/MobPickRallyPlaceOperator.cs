using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Points;

/// <summary>Picks the mob's place in its squad's holding rally, and how close it gets (<see cref="MobSquadSystem.TryGetRallyPlace"/>).</summary>
[NumobRequires(typeof(MobSquadComponent))]
public sealed partial class MobPickRallyPlaceOperator : MobPointOperator
{
    private MobSquadSystem _squad = default!;

    /// <summary>Blackboard key the range goes in.</summary>
    [DataField]
    public string RangeKey = "RallyRange";

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _squad = sysManager.GetEntitySystem<MobSquadSystem>();
    }

    protected override Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!_squad.TryGetRallyPlace(owner, out var place, out var range))
            return Task.FromResult<(bool Valid, Dictionary<string, object>? Effects)>((false, null));

        return Task.FromResult<(bool Valid, Dictionary<string, object>? Effects)>((true, new Dictionary<string, object>
        {
            { TargetKey, place },
            { RangeKey, range },
        }));
    }
}
