using Robust.Shared.Timing;
using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Shared.Interaction;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators;

/// <summary>
/// Takes an attack slot as <see cref="MobTakeSlotOperator"/> does, then has a melee squad mob face its hostile until it
/// gets one or the wait runs out.
/// </summary>
[NumobRequires(typeof(MobSquadComponent), typeof(MobSensesComponent))]
public sealed partial class MobWaitSlotOperator : MobTakeSlotOperator
{
    [Dependency] private IGameTiming _timing = default!;
    private RotateToFaceSystem _rotate = default!;
    private SharedTransformSystem _transform = default!;

    /// <summary>Longest wait in seconds.</summary>
    [DataField]
    public float Time = 0.75f;

    /// <summary>Blackboard key of the time waited.</summary>
    [DataField]
    public string Key = "SlotWaitTime";

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _rotate = sysManager.GetEntitySystem<RotateToFaceSystem>();
        _transform = sysManager.GetEntitySystem<SharedTransformSystem>();
    }

    protected override Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        var valid = EntManager.TryGetComponent<MobSquadComponent>(owner, out var squad) && squad.Melee;
        return Task.FromResult<(bool Valid, Dictionary<string, object>? Effects)>((valid, null));
    }

    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);
        blackboard.SetValue(Key, _timing.CurTime + TimeSpan.FromSeconds(Time));
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!EntManager.TryGetComponent<MobSquadComponent>(owner, out var squad)
            || Senses.Sense(owner) is not { Hostile: { } target } senses
            || Squad.Holds((owner, squad), target))
            return HTNOperatorStatus.Finished;

        if (_timing.CurTime >= blackboard.GetValueOrDefault<TimeSpan>(Key, EntManager))
            return HTNOperatorStatus.Finished;

        var own = _transform.GetMapCoordinates(owner);
        _rotate.TryRotateTo(owner, (_transform.ToMapCoordinates(senses.HostilePosition, false).Position - own.Position).ToWorldAngle(), frameTime, Angle.FromDegrees(5), float.MaxValue);
        return HTNOperatorStatus.Continuing;
    }

    public override void TaskShutdown(NPCBlackboard blackboard, HTNOperatorStatus status)
    {
        base.TaskShutdown(blackboard, status);
        blackboard.Remove<TimeSpan>(Key);
    }
}
