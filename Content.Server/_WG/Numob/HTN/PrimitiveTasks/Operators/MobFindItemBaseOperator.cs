using System.Threading;
using System.Threading.Tasks;
using Content.Server._WG.Numob.HTN;
using Content.Server.NPC;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators;

/// <summary>
/// Base of the operators that pick an item for the mob to fetch or use: puts it and its position on the blackboard,
/// and has the mob skip an item it never got hold of when the plan fails, not when a better plan cuts it off.
/// </summary>
public abstract partial class MobFindItemBaseOperator : Errands.MobReservationOperator
{
    protected override string TargetKey => Key;

    protected override bool NeedsClaim(EntityUid owner, EntityUid target) =>
        !Items.IsCarried(owner, target) && Errands.Claimant(target) != owner;

    protected MobItemUseSystem Items { get; private set; } = default!;

    /// <summary>Has the mob skip the item for a while when the plan fails without it carried.</summary>
    [DataField]
    public bool RejectUntaken = true;

    /// <summary>Blackboard key the found item goes in.</summary>
    [DataField]
    public string Key = NumobBlackboard.Item;

    /// <summary>Blackboard key the item's position goes in.</summary>
    [DataField]
    public string CoordinatesKey = "ItemCoordinates";

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        Items = sysManager.GetEntitySystem<MobItemUseSystem>();
    }

    /// <summary>Picks the item, or false when there is none.</summary>
    protected abstract bool TryFind(EntityUid owner, out EntityUid item);

    protected override Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!TryFind(owner, out var item) || NeedsClaim(owner, item) && Errands.ClaimedByOther(owner, item))
            return Task.FromResult<(bool, Dictionary<string, object>?)>((false, null));

        return Task.FromResult<(bool, Dictionary<string, object>?)>((true, new Dictionary<string, object>
        {
            { Key, item },
            { CoordinatesKey, EntManager.GetComponent<TransformComponent>(item).Coordinates },
        }));
    }

    public override void PlanShutdown(NPCBlackboard blackboard)
    {
        base.PlanShutdown(blackboard);

        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (RejectUntaken
            && PlanFailed(blackboard)
            && blackboard.TryGetValue<EntityUid>(Key, out var item, EntManager)
            && !Items.IsCarried(owner, item))
            Items.Reject(owner, item);
    }
}
