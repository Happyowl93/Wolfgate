using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._WG.Numob.HTN;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Robust.Shared.Map;

namespace Content.Server._WG.CavernEncounters.HTN;

/// <summary>Takes whoever is leading the surveyor out as the one he follows, for as long as the plan runs.</summary>
[NumobRequires(typeof(WGCavernSurveyorComponent))]
public sealed partial class WGCavernSurveyorLeaderOperator : HTNOperator
{
    private WGCavernSurveyorSystem _surveyors = default!;

    /// <summary>Blackboard key the leader goes in, as a spot on them.</summary>
    [DataField, NumobKey(true)]
    public string Key = NPCBlackboard.FollowTarget;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _surveyors = sysManager.GetEntitySystem<WGCavernSurveyorSystem>();
    }

    public override Task<(bool Valid, Dictionary<string, object>? Effects)> Plan(NPCBlackboard blackboard, CancellationToken cancelToken)
    {
        if (_surveyors.Leader(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)) is not { } leader)
            return Task.FromResult<(bool, Dictionary<string, object>?)>((false, null));

        return Task.FromResult<(bool, Dictionary<string, object>?)>((true,
            new Dictionary<string, object> { { Key, new EntityCoordinates(leader, Vector2.Zero) } }));
    }

    public override void PlanShutdown(NPCBlackboard blackboard)
    {
        base.PlanShutdown(blackboard);
        blackboard.Remove<EntityCoordinates>(Key);
    }
}
