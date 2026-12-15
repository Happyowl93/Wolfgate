using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators;

/// <summary>
/// Picks the next piece of pressure gear aboard for a crewman to fetch, or with <see cref="Return"/> the next piece
/// he wears that goes back to its storage, and puts it on the blackboard.
/// </summary>
[NumobRequires(typeof(MobEvaGearComponent))]
public sealed partial class MobFindEvaOperator : MobOperator
{
    [Dependency] private IEntityManager _entManager = default!;
    private MobEvaGearSystem _eva = default!;
    private MobItemUseSystem _items = default!;

    /// <summary>Picks worn gear to put back, not gear to fetch.</summary>
    [DataField]
    public bool Return;

    /// <summary>Blackboard key the piece goes in.</summary>
    [DataField]
    public string Key = "Item";

    /// <summary>Blackboard key the place to walk to goes in.</summary>
    [DataField]
    public string CoordinatesKey = "ItemCoordinates";

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _eva = sysManager.GetEntitySystem<MobEvaGearSystem>();
        _items = sysManager.GetEntitySystem<MobItemUseSystem>();
    }

    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!Return && blackboard.TryGetValue<EntityUid>(Key, out var item, _entManager))
            _items.NoteSeek(owner, item);
    }

    protected override async Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        EntityUid item;
        if (Return)
        {
            if (!_eva.TryFindReturn(owner, out item, out var storage))
                return (false, null);

            return (true, new Dictionary<string, object>
            {
                { Key, item },
                { CoordinatesKey, storage },
            });
        }

        if (!_eva.TryFind(owner, out item))
            return (false, null);

        return (true, new Dictionary<string, object>
        {
            { Key, item },
            { CoordinatesKey, _items.TakeSpot(item) },
        });
    }

    public override void PlanShutdown(NPCBlackboard blackboard)
    {
        base.PlanShutdown(blackboard);
        blackboard.Remove<EntityUid>(Key);
    }
}
