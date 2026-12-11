using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Shared.Whitelist;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators;

/// <summary>
/// Finds an item that passes the whitelist in the hands, bags or floor in sight, as <see cref="Sources"/> allows, and
/// puts it and its position on the blackboard. A search past the hands that finds nothing holds this node back for
/// the mob's <see cref="MobItemUseComponent.Cooldown"/>.
/// </summary>
public sealed partial class MobFindItemOperator : MobOperator, INumobRequirements
{
    [Dependency] private IEntityManager _entManager = default!;
    private MobBarkSystem _bark = default!;
    private MobItemUseSystem _items = default!;

    [DataField(required: true)]
    public EntityWhitelist Whitelist = new();

    /// <summary>Where to look. The floor needs <see cref="MobItemUseComponent"/>.</summary>
    [DataField]
    public MobItemSources Sources = MobItemSources.All;

    /// <summary>Above zero, skips any gun and any melee weapon with less total damage than this.</summary>
    [DataField]
    public float MinMeleeDamage;

    /// <summary>Skips items that would not do for their use, such as an empty hypospray. Off for rubbish.</summary>
    [DataField]
    public bool CheckUse = true;

    /// <summary>Has the mob skip the item for a while when the plan ends without it carried.</summary>
    [DataField]
    public bool RejectUntaken = true;

    /// <summary>Bark the mob gives when the task starts.</summary>
    [DataField]
    public MobBarkKind? Bark;

    /// <summary>Blackboard key the found item goes in.</summary>
    [DataField]
    public string Key = "Item";

    /// <summary>Blackboard key the item's position goes in.</summary>
    [DataField]
    public string CoordinatesKey = "ItemCoordinates";

    public void GetRequirements(List<Type> required)
    {
        if ((Sources & MobItemSources.Ground) != 0)
            required.Add(typeof(MobItemUseComponent));
    }

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _bark = sysManager.GetEntitySystem<MobBarkSystem>();
        _items = sysManager.GetEntitySystem<MobItemUseSystem>();
    }

    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);
        if (Bark is { } bark)
            _bark.TryBark(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner), bark);
    }

    protected override Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        var query = new MobItemQuery(Whitelist, Sources, MinMeleeDamage, CheckUse);
        if (!_items.TryFindItem(owner, query, out var item))
        {
            if ((Sources & ~MobItemSources.Held) != 0 && _entManager.TryGetComponent<MobItemUseComponent>(owner, out var use))
                HoldRetry(owner, use.Cooldown);

            return Task.FromResult<(bool, Dictionary<string, object>?)>((false, null));
        }

        return Task.FromResult<(bool, Dictionary<string, object>?)>((true, new Dictionary<string, object>
        {
            { Key, item },
            { CoordinatesKey, _entManager.GetComponent<TransformComponent>(item).Coordinates },
        }));
    }

    public override void PlanShutdown(NPCBlackboard blackboard)
    {
        base.PlanShutdown(blackboard);

        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (RejectUntaken && blackboard.TryGetValue<EntityUid>(Key, out var item, _entManager) && !_items.IsCarried(owner, item))
            _items.Reject(owner, item);
    }
}
