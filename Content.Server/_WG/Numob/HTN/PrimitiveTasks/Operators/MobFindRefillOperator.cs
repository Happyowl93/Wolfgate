using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Server.NPC.Pathfinding;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators;

/// <summary>Picks the ammo box to refill the mob's gun from.</summary>
public sealed partial class MobFindRefillOperator : HTNOperator
{
    [Dependency] private IEntityManager _entManager = default!;
    private MobInventorySystem _inventory = default!;

    /// <summary>Blackboard key the found ammo box goes in.</summary>
    [DataField]
    public string Key = "Item";

    /// <summary>Blackboard key the box's position goes in.</summary>
    [DataField]
    public string CoordinatesKey = "ItemCoordinates";

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _inventory = sysManager.GetEntitySystem<MobInventorySystem>();
    }

    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);
        if (blackboard.TryGetValue<EntityUid>(Key, out var box, _entManager))
            _entManager.System<MobItemUseSystem>().NoteSeek(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner), box);
    }

    public override async Task<(bool Valid, Dictionary<string, object>? Effects)> Plan(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        var items = _entManager.System<MobItemUseSystem>();
        var flags = _entManager.System<PathfindingSystem>().GetFlags(blackboard);
        if (!_inventory.TryFindRefill(owner, out var box, out _) || !await items.CanReach(owner, box, flags, cancelToken))
            return (false, null);

        return (true, new Dictionary<string, object>
        {
            { Key, box },
            { CoordinatesKey, items.TakeSpot(box) },
        });
    }
}
