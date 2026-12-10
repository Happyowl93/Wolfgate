using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators;

/// <summary>Picks the ammo box to refill the held gun's magazine from.</summary>
[NumobRequires]
public sealed partial class MobFindRefillOperator : MobOperator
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

    protected override async Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!_inventory.TryFindRefill(owner, out var box, out _))
            return (false, null);

        return (true, new Dictionary<string, object>
        {
            { Key, box },
            { CoordinatesKey, _entManager.GetComponent<TransformComponent>(box).Coordinates },
        });
    }
}
