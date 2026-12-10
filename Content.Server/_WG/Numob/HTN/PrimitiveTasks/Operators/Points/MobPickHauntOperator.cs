using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Server.NPC.Pathfinding;
using Content.Shared.Whitelist;
using Robust.Shared.Map;
using Robust.Shared.Random;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Points;

// TODO: incomplete, see the Todo section in Docs/_WG/Numob/README.md.
/// <summary>Paths to a point beside a random whitelisted spot in range with no other mob within Spacing.</summary>
[NumobRequires(typeof(MobHauntComponent))]
public sealed partial class MobPickHauntOperator : MobPointOperator
{
    [Dependency] private IRobustRandom _random = default!;
    private EntityLookupSystem _lookup = default!;
    private EntityWhitelistSystem _whitelist = default!;

    /// <summary>How many points beside the spot to try.</summary>
    [DataField]
    public int Samples;

    /// <summary>Distance from the spot to the point.</summary>
    [DataField]
    public float Step;

    /// <summary>Distance the point keeps from other mobs.</summary>
    [DataField]
    public float Spacing;

    /// <summary>Blackboard key of the angle to face at the point.</summary>
    [DataField]
    public string RotateKey = "RotateTarget";

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _lookup = sysManager.GetEntitySystem<EntityLookupSystem>();
        _whitelist = sysManager.GetEntitySystem<EntityWhitelistSystem>();
    }

    protected override async Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        var haunt = EntManager.GetComponent<MobHauntComponent>(owner);
        var xform = EntManager.GetComponent<TransformComponent>(owner);
        var own = TransformSystem.GetMapCoordinates(owner, xform);
        var spots = new List<EntityUid>();
        foreach (var uid in _lookup.GetEntitiesInRange(own, haunt.Range, LookupFlags.Static | LookupFlags.Sundries))
        {
            if (_whitelist.IsWhitelistPass(haunt.Whitelist, uid))
                spots.Add(uid);
        }

        if (spots.Count == 0)
            return (false, null);

        var centre = TransformSystem.GetMapCoordinates(_random.Pick(spots));
        var flags = Pathfinding.GetFlags(blackboard);
        var taken = new HashSet<Entity<NumobComponent>>();
        for (var i = 0; i < Samples; i++)
        {
            var side = _random.NextAngle().ToVec();
            var point = new MapCoordinates(centre.Position + side * Step, centre.MapId);
            if (!Ai.IsInsideLeash(owner, xform.GridUid, point))
                continue;

            if (i < Samples - 1)
            {
                taken.Clear();
                _lookup.GetEntitiesInRange(point, Spacing, taken);
                taken.Remove((owner, EntManager.GetComponent<NumobComponent>(owner)));
                if (taken.Count > 0)
                    continue;
            }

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
            });
        }

        return (false, null);
    }

    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);

        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (blackboard.TryGetValue<EntityCoordinates>(TargetKey, out var spot, EntManager))
            Ai.Log(owner, MobDecisionKind.Haunt, TransformSystem.ToMapCoordinates(spot));
    }
}
