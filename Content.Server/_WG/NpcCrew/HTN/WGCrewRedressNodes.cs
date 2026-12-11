using System.Threading;
using System.Threading.Tasks;
using Content.Server._WG.NpcCrew.Components;
using Content.Server._WG.NpcCrew.Systems;
using Content.Server._WG.Numob.HTN;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._WG.NpcCrew.HTN;

/// <summary>
/// Finds the next piece of his own clothes or kit a crewman lacks and can get: lying loose on his ship, or in
/// something no person holds. Not while he is down, fighting, in a medic's hands, on a break or on a job. A piece he
/// sets out for and doesn't get is left a while.
/// </summary>
[NumobRequires(typeof(WGCrewComponent))]
public sealed partial class WGCrewFindKitOperator : HTNOperator
{
    [Dependency] private IEntityManager _entManager = default!;
    private WGCrewOutfitSystem _outfits = default!;

    /// <summary>Blackboard key the piece goes in.</summary>
    [DataField, NumobKey(true)]
    public string Key = "WGCrewKit";

    /// <summary>Blackboard key the slot it is worn in goes in.</summary>
    [DataField, NumobKey(true)]
    public string SlotKey = "WGCrewKitSlot";

    /// <summary>Blackboard key the place it lies goes in.</summary>
    [DataField, NumobKey(true)]
    public string CoordinatesKey = "WGCrewKitCoordinates";

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _outfits = sysManager.GetEntitySystem<WGCrewOutfitSystem>();
    }

    public override Task<(bool Valid, Dictionary<string, object>? Effects)> Plan(NPCBlackboard blackboard, CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!_outfits.TryFindPiece(owner, out var piece, out var slot, out var coordinates))
            return Task.FromResult<(bool, Dictionary<string, object>?)>((false, null));

        return Task.FromResult<(bool, Dictionary<string, object>?)>((true, new Dictionary<string, object>
        {
            { Key, piece },
            { SlotKey, slot },
            { CoordinatesKey, coordinates },
        }));
    }

    public override void PlanShutdown(NPCBlackboard blackboard)
    {
        base.PlanShutdown(blackboard);
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (blackboard.TryGetValue<EntityUid>(Key, out var piece, _entManager)
            && blackboard.TryGetValue<string>(SlotKey, out var slot, _entManager)
            && !_entManager.Deleted(piece) && !_outfits.Wears(owner, piece, slot))
            _outfits.GiveUp(piece);

        blackboard.Remove<EntityUid>(Key);
    }
}

/// <summary>Takes the piece from where it lies and puts it back on, a suit's helmet with the suit.</summary>
[NumobRequires(typeof(WGCrewComponent))]
public sealed partial class WGCrewWearOperator : HTNOperator
{
    [Dependency] private IEntityManager _entManager = default!;
    private WGCrewOutfitSystem _outfits = default!;

    /// <summary>Blackboard key of the piece.</summary>
    [DataField]
    public string Key = "WGCrewKit";

    /// <summary>Blackboard key of the slot it is worn in.</summary>
    [DataField]
    public string SlotKey = "WGCrewKitSlot";

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _outfits = sysManager.GetEntitySystem<WGCrewOutfitSystem>();
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!blackboard.TryGetValue<EntityUid>(Key, out var piece, _entManager)
            || !blackboard.TryGetValue<string>(SlotKey, out var slot, _entManager))
            return HTNOperatorStatus.Failed;

        return _outfits.Wear(owner, piece, slot) ? HTNOperatorStatus.Finished : HTNOperatorStatus.Failed;
    }
}
