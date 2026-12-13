using Robust.Shared.Timing;
using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Shared.Interaction;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators;

/// <summary>Has a melee squad mob face its hostile until it gets an attack slot or the wait runs out.</summary>
public sealed partial class MobWaitSlotOperator : HTNOperator
{
    [Dependency] private IEntityManager _entManager = default!;
    [Dependency] private IGameTiming _timing = default!;
    private MobSensesSystem _senses = default!;
    private MobSquadSystem _squad = default!;
    private RotateToFaceSystem _rotate = default!;
    private SharedTransformSystem _transform = default!;

    private static readonly Angle TurnTolerance = Angle.FromDegrees(5);

    /// <summary>Longest wait in seconds.</summary>
    [DataField]
    public float Time = 0.75f;

    /// <summary>Blackboard key of the time waited.</summary>
    [DataField]
    public string Key = "SlotWaitTime";

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _senses = sysManager.GetEntitySystem<MobSensesSystem>();
        _squad = sysManager.GetEntitySystem<MobSquadSystem>();
        _rotate = sysManager.GetEntitySystem<RotateToFaceSystem>();
        _transform = sysManager.GetEntitySystem<SharedTransformSystem>();
    }

    public override Task<(bool Valid, Dictionary<string, object>? Effects)> Plan(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        var valid = _entManager.TryGetComponent<MobSquadComponent>(owner, out var squad) && squad.Melee;
        return Task.FromResult<(bool Valid, Dictionary<string, object>? Effects)>((valid, null));
    }

    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);
        blackboard.SetValue(Key, _timing.CurTime + TimeSpan.FromSeconds(Time));

        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (_entManager.TryGetComponent<MobSquadComponent>(owner, out var squad)
            && _senses.Sense(owner) is { Hostile: { } target })
            _squad.Take((owner, squad), target);
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!_entManager.TryGetComponent<MobSquadComponent>(owner, out var squad)
            || _senses.Sense(owner) is not { Hostile: { } target } senses
            || _squad.Holds((owner, squad), target))
            return HTNOperatorStatus.Finished;

        if (_timing.CurTime >= blackboard.GetValueOrDefault<TimeSpan>(Key, _entManager))
            return HTNOperatorStatus.Finished;

        var own = _transform.GetMapCoordinates(owner);
        _rotate.TryRotateTo(owner, (senses.HostilePosition.Position - own.Position).ToWorldAngle(), frameTime,
            TurnTolerance, float.MaxValue);
        return HTNOperatorStatus.Continuing;
    }

    public override void TaskShutdown(NPCBlackboard blackboard, HTNOperatorStatus status)
    {
        base.TaskShutdown(blackboard, status);
        blackboard.Remove<TimeSpan>(Key);
    }
}
