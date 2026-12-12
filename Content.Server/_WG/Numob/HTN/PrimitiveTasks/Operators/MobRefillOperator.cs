using Content.Server._WG.Numob.HTN;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators;

/// <summary>Refill the current magazine from a nearby ammo box.</summary>
[NumobRequires(typeof(MobInventoryComponent))]
public sealed partial class MobRefillOperator : MobOperator
{
    [Dependency] private IEntityManager _entManager = default!;
    private NumobSystem _ai = default!;
    private MobInventorySystem _inventory = default!;

    /// <summary>Blackboard key of the ammo box.</summary>
    [DataField]
    public string Key = NumobBlackboard.Item;

    /// <summary>Blackboard key of the time until the next round goes in.</summary>
    [DataField]
    public string TimerKey = "RefillTimer";

    /// <summary>Seconds per round.</summary>
    [DataField]
    public float Delay = 0.2f;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _ai = sysManager.GetEntitySystem<NumobSystem>();
        _inventory = sysManager.GetEntitySystem<MobInventorySystem>();
    }

    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);
        blackboard.SetValue(TimerKey, Delay);
        _ai.Log(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner), MobDecisionKind.Reload);
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!_entManager.TryGetComponent<MobInventoryComponent>(owner, out var comp)
            || !blackboard.TryGetValue<EntityUid>(Key, out var box, _entManager)
            || !_inventory.TryGetHeldGun(owner, out var gun))
            return HTNOperatorStatus.Failed;

        var timer = blackboard.GetValueOrDefault<float>(TimerKey, _entManager) - frameTime;
        if (timer > 0f)
        {
            blackboard.SetValue(TimerKey, timer);
            return HTNOperatorStatus.Continuing;
        }

        blackboard.SetValue(TimerKey, Delay);
        if (_inventory.TryFindRefill(owner, out var found, out var magazine)
            && found == box
            && _inventory.RefillRound((owner, comp), box, magazine))
            return HTNOperatorStatus.Continuing;

        if (_inventory.IsEmpty(gun))
            return HTNOperatorStatus.Failed;

        _inventory.Ready(owner, gun);
        return HTNOperatorStatus.Finished;
    }

    public override void TaskShutdown(NPCBlackboard blackboard, HTNOperatorStatus status)
    {
        base.TaskShutdown(blackboard, status);
        blackboard.Remove<float>(TimerKey);
    }
}
