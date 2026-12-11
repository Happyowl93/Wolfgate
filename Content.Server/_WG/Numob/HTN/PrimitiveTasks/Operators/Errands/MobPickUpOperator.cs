using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Errands;

/// <summary>Picks the thing up into a free hand. One that can't be taken is left alone by every mob for a while.</summary>
[NumobRequires]
public sealed partial class MobPickUpOperator : MobOperator
{
    [Dependency] private IEntityManager _entManager = default!;
    private MobErrandSystem _errands = default!;
    private SharedHandsSystem _hands = default!;
    private SharedInteractionSystem _interaction = default!;

    /// <summary>Blackboard key of the thing to pick up.</summary>
    [DataField]
    public string Key = "Target";

    /// <summary>How close, in tiles, the mob has to stand.</summary>
    [DataField]
    public float Reach = 1.5f;

    /// <summary>How long a thing that couldn't be taken is left alone.</summary>
    [DataField]
    public TimeSpan Reject = TimeSpan.FromMinutes(2);

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _errands = sysManager.GetEntitySystem<MobErrandSystem>();
        _hands = sysManager.GetEntitySystem<SharedHandsSystem>();
        _interaction = sysManager.GetEntitySystem<SharedInteractionSystem>();
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!blackboard.TryGetValue<EntityUid>(Key, out var item, _entManager) || _entManager.Deleted(item))
            return HTNOperatorStatus.Failed;

        if (_hands.IsHolding(owner, item, out _))
            return HTNOperatorStatus.Finished;

        // Planned earlier: another mob may have claimed it since.
        if (!_errands.Free(owner, item))
            return HTNOperatorStatus.Failed;

        if (_interaction.InRangeUnobstructed(owner, item, Reach) && _hands.TryPickupAnyHand(owner, item))
            return HTNOperatorStatus.Finished;

        _errands.Reject(item, Reject);
        return HTNOperatorStatus.Failed;
    }
}
