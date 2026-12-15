using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Server.NPC.Pathfinding;
using Robust.Shared.Map;
using Robust.Shared.Random;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Points;

// TODO: incomplete, see the Todo section in Docs/_WG/Numob/README.md.
/// <summary>Choose a route within the leash, considering direction and herd movement.</summary>
[NumobRequires]
public sealed partial class MobPickWanderOperator : MobPointOperator
{
    [Dependency] private IRobustRandom _random = default!;

    /// <summary>How many random paths to try.</summary>
    [DataField]
    public int Samples;

    /// <summary>Path search limit.</summary>
    [DataField]
    public int Limit;

    /// <summary>Path search limit when the mob roams.</summary>
    [DataField]
    public int RoamLimit;

    /// <summary>Chance that the mob roams, using <see cref="RoamLimit"/>.</summary>
    [DataField]
    public float RoamChance;

    /// <summary>How much the mob favours its last heading.</summary>
    [DataField]
    public float HeadingWeight;

    /// <summary>Blackboard key of the heading a wander keeps, in the frame of the grid the mob stands on.</summary>
    [DataField]
    public string HeadingKey = "WanderHeading";

    protected override async Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        Ai.Tally(NumobStat.PointPicks);
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        var xform = EntManager.GetComponent<TransformComponent>(owner);
        var own = TransformSystem.GetMapCoordinates(owner, xform);

        if (!Ai.IsInsideLeash(owner, xform.GridUid, own))
            return await GoHome(owner, blackboard, cancelToken);

        // Weightless with no magboots, a stroll is a crawl on the pack that never arrives.
        if (EntManager.TryGetComponent<MobEvaGearComponent>(owner, out var gear)
            && EntManager.System<MobEvaGearSystem>().Floats((owner, gear), xform))
            return (false, null);

        var limit = _random.Prob(RoamChance) ? RoamLimit : Limit;
        var heading = blackboard.TryGetValue<Vector2>(HeadingKey, out var last, EntManager)
            ? Ai.ToWorldDirection(xform.Coordinates, last)
            : Vector2.Zero;
        var candidates = new List<(float Score, PathResultEvent Path, EntityCoordinates Target, Vector2 Direction)>();
        var herded = Senses.TryGetHerdCentre(owner, out var centre, out var cohesion);

        for (var i = 0; i < Samples; i++)
        {
            Ai.Tally(NumobStat.Paths);
            var path = await Pathfinding.GetRandomPath(owner, 0f, cancelToken, limit, Pathfinding.GetFlags(blackboard) & ~PathFlags.Interact);
            if (path.Result != PathResult.Path || path.Path.Count == 0)
                continue;

            var end = path.Path.Last().Coordinates;
            if (!Tactics.Safe(owner, path, end))
                continue;

            var endMap = TransformSystem.ToMapCoordinates(end);
            if (!Ai.IsInsideLeash(owner, TransformSystem.GetGrid(end), endMap))
                continue;

            var delta = endMap.Position - own.Position;
            var distance = delta.Length();
            if (distance <= 0.01f)
                continue;

            var direction = delta / distance;
            var score = distance * (1f + HeadingWeight * Vector2.Dot(direction, heading));
            if (herded)
                score -= cohesion * (endMap.Position - centre).Length();

            candidates.Add((score, path, end, direction));
        }

        if (candidates.Count == 0)
            return (false, null);

        candidates.Sort(static (a, b) => b.Score.CompareTo(a.Score));
        var pick = candidates[_random.Next(Math.Max(1, candidates.Count / 4))];
        return (true, new Dictionary<string, object>
        {
            { TargetKey, pick.Target },
            { PathfindKey, pick.Path },
            { HeadingKey, Ai.AnchorDirection(xform.Coordinates, pick.Direction) },
        });
    }
}
