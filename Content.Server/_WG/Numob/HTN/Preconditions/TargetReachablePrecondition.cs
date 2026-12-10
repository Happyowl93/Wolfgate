using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;

namespace Content.Server._WG.Numob.HTN.Preconditions;

/// <summary>Met when the mob can reach the target, or optionally when it sees the target within vision range.</summary>
[NumobRequires]
public sealed partial class TargetReachablePrecondition : HTNPrecondition
{
    [Dependency] private IEntityManager _entManager = default!;
    private NumobSystem _ai = default!;
    private MobSensesSystem _senses = default!;
    private SharedTransformSystem _transform = default!;

    /// <summary>Blackboard key of the target.</summary>
    [DataField]
    public string TargetKey = "Target";

    /// <summary>Also met when the target is out of reach but in sight within vision range.</summary>
    [DataField]
    public bool AllowLineOfSight;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _ai = sysManager.GetEntitySystem<NumobSystem>();
        _senses = sysManager.GetEntitySystem<MobSensesSystem>();
        _transform = sysManager.GetEntitySystem<SharedTransformSystem>();
    }

    public override bool IsMet(NPCBlackboard blackboard)
    {
        if (!blackboard.TryGetValue<EntityUid>(TargetKey, out var target, _entManager) || !_entManager.EntityExists(target))
            return false;

        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        var targetPosition = _transform.GetMapCoordinates(target);

        if (_ai.CanReach(owner, targetPosition))
            return true;

        if (!AllowLineOfSight)
            return false;

        var vision = blackboard.GetValueOrDefault<float>(blackboard.GetVisionRadiusKey(_entManager), _entManager);
        var own = _transform.GetMapCoordinates(owner);
        return own.MapId == targetPosition.MapId
            && (targetPosition.Position - own.Position).Length() <= vision
            && _senses.CanSee(own, targetPosition);
    }
}
