using Content.Server._WG.NpcCrew.Components;
using Content.Server._WG.NpcCrew.Systems;
using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;
using Robust.Shared.Map.Components;

namespace Content.Server._WG.Numob.HTN.Preconditions;

/// <summary>
/// Met while a crewman's post would not hurt him: its tile is no hazard to him, and its air is breathable or he is
/// on working internals. Without it he walks back to a spaced post as soon as he has stepped off it.
/// </summary>
public sealed partial class MobCrewPostSafePrecondition : HTNPrecondition
{
    [Dependency] private IEntityManager _entManager = default!;

    private MobHazardSystem _hazard = default!;
    private SharedMapSystem _map = default!;
    private WGCrewEvaSystem _eva = default!;
    private WGCrewPlannerSystem _planner = default!;

    /// <summary>Other gases, in kPa, the post's air may hold and still count as breathable.</summary>
    [DataField]
    public float Contaminants = 1f;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _hazard = sysManager.GetEntitySystem<MobHazardSystem>();
        _map = sysManager.GetEntitySystem<SharedMapSystem>();
        _eva = sysManager.GetEntitySystem<WGCrewEvaSystem>();
        _planner = sysManager.GetEntitySystem<WGCrewPlannerSystem>();
    }

    public override bool IsMet(NPCBlackboard blackboard)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!_entManager.TryGetComponent<WGCrewComponent>(owner, out var crew)
            || crew.Post is not { } post
            || !_entManager.TryGetComponent<MapGridComponent>(post.EntityId, out var grid))
            return true;

        var tile = _map.CoordinatesToTile(post.EntityId, grid, post);
        if (_hazard.IsHazard(owner, post.EntityId, tile))
            return false;

        return _planner.HasBreathableAir(post.EntityId, tile, Contaminants) || _eva.Prepare(owner);
    }
}
