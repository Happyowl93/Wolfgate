using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Shared.Whitelist;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators;

/// <summary>Finds a carried or visible item that passes the whitelist and puts it on the blackboard.</summary>
[NumobRequires(typeof(MobItemUseComponent))]
public sealed partial class MobFindItemOperator : MobOperator
{
    [Dependency] private IEntityManager _entManager = default!;
    private MobBarkSystem _bark = default!;
    private MobItemUseSystem _items = default!;

    [DataField(required: true)]
    public EntityWhitelist Whitelist = new();

    /// <summary>Also searches the floor in sight, not only what the mob carries.</summary>
    [DataField]
    public bool AllowGround = true;

    /// <summary>Above zero, skips any gun and any melee weapon with less total damage than this.</summary>
    [DataField]
    public float MinMeleeDamage;

    /// <summary>Bark the mob gives when the task starts.</summary>
    [DataField]
    public MobBarkKind? Bark;

    /// <summary>Blackboard key the found item goes in.</summary>
    [DataField]
    public string Key = "Item";

    /// <summary>Blackboard key the item's position goes in.</summary>
    [DataField]
    public string CoordinatesKey = "ItemCoordinates";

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

    protected override async Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!_entManager.TryGetComponent<MobItemUseComponent>(owner, out var comp))
            return (false, null);

        _items.MinMeleeDamage = MinMeleeDamage;
        bool found;
        EntityUid item;
        try
        {
            found = _items.TryFindItem((owner, comp), Whitelist, AllowGround, out item);
        }
        finally
        {
            _items.MinMeleeDamage = 0f;
        }

        if (!found)
            return (false, null);

        return (true, new Dictionary<string, object>
        {
            { Key, item },
            { CoordinatesKey, _entManager.GetComponent<TransformComponent>(item).Coordinates },
        });
    }

    public override void PlanShutdown(NPCBlackboard blackboard)
    {
        base.PlanShutdown(blackboard);

        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (blackboard.TryGetValue<EntityUid>(Key, out var item, _entManager) && !_items.IsCarried(owner, item))
            _items.Reject(owner, item);
    }
}
