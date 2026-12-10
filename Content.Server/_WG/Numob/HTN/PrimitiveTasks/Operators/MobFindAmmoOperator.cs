using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators;

/// <summary>Picks the ammo to reload the held gun with, or the gun itself when it needs no reload.</summary>
[NumobRequires]
public sealed partial class MobFindAmmoOperator : MobOperator
{
    [Dependency] private IEntityManager _entManager = default!;
    private MobInventorySystem _inventory = default!;

    /// <summary>Blackboard key the found ammo goes in.</summary>
    [DataField]
    public string Key = "Item";

    /// <summary>Blackboard key the ammo's position goes in.</summary>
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
        if (!_inventory.TryGetHeldGun(owner, out var gun))
            return (false, null);

        var item = gun;
        if ((_inventory.NeedsAmmo(gun) || _inventory.ReloadsEarly(owner, gun)) && !_inventory.TryFindAmmo(owner, gun, out item))
            return (false, null);

        return (true, new Dictionary<string, object>
        {
            { Key, item },
            { CoordinatesKey, _entManager.GetComponent<TransformComponent>(item).Coordinates },
        });
    }
}
