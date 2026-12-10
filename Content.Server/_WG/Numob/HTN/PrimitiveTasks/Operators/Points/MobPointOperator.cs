using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Server.NPC.Pathfinding;
using Robust.Shared.Map;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Points;

/// <summary>A numob operator that picks a point for the mob to move to, and the path there.</summary>
public abstract partial class MobPointOperator : MobOperator
{
    [Dependency] protected IEntityManager EntManager = default!;
    protected NumobSystem Ai = default!;
    protected MobSensesSystem Senses = default!;
    protected MobTacticsSystem Tactics = default!;
    protected PathfindingSystem Pathfinding = default!;
    protected SharedTransformSystem TransformSystem = default!;

    /// <summary>Blackboard key the picked point goes in.</summary>
    [DataField]
    public string TargetKey = "TacticalCoordinates";

    /// <summary>Blackboard key the path to the point goes in.</summary>
    [DataField]
    public string PathfindKey = NPCBlackboard.PathfindKey;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        Ai = sysManager.GetEntitySystem<NumobSystem>();
        Senses = sysManager.GetEntitySystem<MobSensesSystem>();
        Tactics = sysManager.GetEntitySystem<MobTacticsSystem>();
        Pathfinding = sysManager.GetEntitySystem<PathfindingSystem>();
        TransformSystem = sysManager.GetEntitySystem<SharedTransformSystem>();
    }

    /// <summary>The point and the path to it, or no plan when there is no path.</summary>
    protected (bool Valid, Dictionary<string, object>? Effects) Result(PathResultEvent? path, EntityCoordinates target)
    {
        if (path == null)
            return (false, null);

        return (true, new Dictionary<string, object>
        {
            { TargetKey, target },
            { PathfindKey, path },
        });
    }

    /// <summary>The point alone, with no path: where the mob stands, or a point the move paths to itself.</summary>
    protected (bool Valid, Dictionary<string, object>? Effects) Target(EntityCoordinates target)
    {
        return (true, new Dictionary<string, object>
        {
            { TargetKey, target },
        });
    }

    /// <summary>A safe path to the mob's leash home.</summary>
    protected async Task<(bool Valid, Dictionary<string, object>? Effects)> GoHome(EntityUid owner,
        NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var path = await Tactics.PathHome(owner, blackboard, cancelToken);
        return path == null ? (false, null) : Result(path, EntManager.GetComponent<MobLeashComponent>(owner).Home);
    }
}

/// <summary>A numob operator that picks an angle for the mob to face.</summary>
public abstract partial class MobFacingOperator : MobOperator
{
    [Dependency] protected IEntityManager EntManager = default!;
    protected MobSensesSystem Senses = default!;
    protected SharedTransformSystem TransformSystem = default!;

    /// <summary>Blackboard key of the angle to face.</summary>
    [DataField]
    public string RotateKey = "RotateTarget";

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        Senses = sysManager.GetEntitySystem<MobSensesSystem>();
        TransformSystem = sysManager.GetEntitySystem<SharedTransformSystem>();
    }

    /// <summary>Faces the mob from where it stands towards the point.</summary>
    protected (bool Valid, Dictionary<string, object>? Effects) Face(MapCoordinates own, MapCoordinates point)
    {
        return Face((point.Position - own.Position).ToWorldAngle());
    }

    protected (bool Valid, Dictionary<string, object>? Effects) Face(Angle angle)
    {
        return (true, new Dictionary<string, object>
        {
            { RotateKey, angle },
        });
    }
}
