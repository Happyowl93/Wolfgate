using System.Threading;
using System.Threading.Tasks;
using Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Errands;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Pathfinding;
using Content.Shared.Whitelist;
using Robust.Shared.Map;
using Robust.Shared.Random;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Points;

// TODO: incomplete, see the Todo section in Docs/_WG/Numob/README.md.
/// <summary>Reserve a spot near a matching landmark.</summary>
[NumobRequires(typeof(MobHauntComponent))]
public sealed partial class MobPickHauntOperator : MobPointOperator
{
    private const string SpotKey = "MobHauntSpot";

    [Dependency] private IRobustRandom _random = default!;
    private EntityLookupSystem _lookup = default!;
    private EntityWhitelistSystem _whitelist = default!;
    private MobErrandSystem _errands = default!;

    private readonly HashSet<EntityUid> _near = new();
    private readonly List<EntityUid> _spots = new();

    /// <summary>How many points beside the spot to try.</summary>
    [DataField]
    public int Samples;

    /// <summary>Distance from the spot to the point.</summary>
    [DataField]
    public float Step;

    /// <summary>The longest a claim on the spot lasts, should the plan never end.</summary>
    [DataField]
    public TimeSpan ClaimTime = TimeSpan.FromMinutes(3);

    /// <summary>Blackboard key of the angle to face at the point.</summary>
    [DataField]
    public string RotateKey = NumobBlackboard.RotateTarget;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _lookup = sysManager.GetEntitySystem<EntityLookupSystem>();
        _whitelist = sysManager.GetEntitySystem<EntityWhitelistSystem>();
        _errands = sysManager.GetEntitySystem<MobErrandSystem>();
    }

    protected override async Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        var haunt = EntManager.GetComponent<MobHauntComponent>(owner);
        var xform = EntManager.GetComponent<TransformComponent>(owner);
        var own = TransformSystem.GetMapCoordinates(owner, xform);

        // The shared sets are read before the first await.
        _near.Clear();
        _spots.Clear();
        _lookup.GetEntitiesInRange(own.MapId, own.Position, haunt.Range, _near,
            MobFindOperator.FlagsFor(MobFindPlacement.Anchored));
        foreach (var uid in _near)
        {
            if (_whitelist.IsWhitelistPass(haunt.Whitelist, uid) && _errands.Free(owner, uid))
                _spots.Add(uid);
        }

        if (_spots.Count == 0)
            return (false, null);

        var spot = _random.Pick(_spots);
        var centre = TransformSystem.GetMapCoordinates(spot);
        var flags = Pathfinding.GetFlags(blackboard);
        for (var i = 0; i < Samples; i++)
        {
            var side = _random.NextAngle().ToVec();
            var point = new MapCoordinates(centre.Position + side * Step, centre.MapId);
            if (!Ai.IsInsideLeash(owner, xform.GridUid, point))
                continue;

            var target = Ai.ToGridCoordinates(point);
            var path = await Pathfinding.GetPath(owner, xform.Coordinates, target, 0.5f, cancelToken, flags);
            if (cancelToken.IsCancellationRequested)
                return (false, null);

            if (path.Result != PathResult.Path || !Tactics.Safe(owner, path, target))
                continue;

            return (true, new Dictionary<string, object>
            {
                { TargetKey, target },
                { PathfindKey, path },
                { RotateKey, (-side).ToWorldAngle() },
                { SpotKey, spot },
            });
        }

        return (false, null);
    }

    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);

        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!blackboard.TryGetValue<EntityUid>(SpotKey, out var spot, EntManager)
            || !_errands.TryClaim(owner, spot, MobClaimPurpose.Occupancy, time: ClaimTime))
        {
            blackboard.Remove<EntityUid>(SpotKey);
            return;
        }

        if (blackboard.TryGetValue<EntityCoordinates>(TargetKey, out var point, EntManager))
            Ai.Log(owner, MobDecisionKind.Haunt, TransformSystem.ToMapCoordinates(point));
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        return blackboard.TryGetValue<EntityUid>(SpotKey, out var spot, EntManager)
            && _errands.Owns(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner), spot, MobClaimPurpose.Occupancy, 0)
            ? HTNOperatorStatus.Finished : HTNOperatorStatus.Failed;
    }

    public override void PlanShutdown(NPCBlackboard blackboard)
    {
        base.PlanShutdown(blackboard);
        if (blackboard.TryGetValue<EntityUid>(SpotKey, out var spot, EntManager))
            _errands.Release(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner), spot);

        blackboard.Remove<EntityUid>(SpotKey);
    }
}
