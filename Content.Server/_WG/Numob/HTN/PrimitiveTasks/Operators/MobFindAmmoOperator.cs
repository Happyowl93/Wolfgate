using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators;

/// <summary>
/// Picks the ammo to reload the held gun with, or the gun itself when it needs no reload; with <see cref="Refill"/>,
/// the ammo box to refill the held gun's magazine from.
/// </summary>
[NumobRequires]
public sealed partial class MobFindAmmoOperator : MobOperator
{
    [Dependency] private IEntityManager _entManager = default!;
    private MobInventorySystem _inventory = default!;

    /// <summary>Looks for an ammo box to refill the magazine from instead of ammo to reload with.</summary>
    [DataField]
    public bool Refill;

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

    protected override Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        EntityUid item;
        if (!(Refill ? _inventory.TryFindRefill(owner, out item, out _) : TryFindAmmo(owner, out item)))
            return Task.FromResult<(bool, Dictionary<string, object>?)>((false, null));

        return Task.FromResult<(bool, Dictionary<string, object>?)>((true, new Dictionary<string, object>
        {
            { Key, item },
            { CoordinatesKey, _entManager.GetComponent<TransformComponent>(item).Coordinates },
        }));
    }

    private bool TryFindAmmo(EntityUid owner, out EntityUid item)
    {
        if (!_inventory.TryGetHeldGun(owner, out item))
            return false;

        var gun = item;
        return !_inventory.NeedsAmmo(gun) && !_inventory.ReloadsEarly(owner, gun) || _inventory.TryFindAmmo(owner, gun, out item);
    }
}
