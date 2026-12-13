using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators;

/// <summary>Picks an ally that is down or dead and the item that treats it.</summary>
[NumobRequires(typeof(MobAidComponent))]
public sealed partial class MobFindAidOperator : MobOperator
{
    [Dependency] private IEntityManager _entManager = default!;
    private MobAidSystem _aid = default!;
    private MobItemUseSystem _items = default!;
    private NumobSystem _ai = default!;
    private SharedTransformSystem _transform = default!;

    /// <summary>Blackboard key the item is written to.</summary>
    [DataField]
    public string Key = "Item";

    /// <summary>Blackboard key the place to take the item from is written to.</summary>
    [DataField]
    public string CoordinatesKey = "ItemCoordinates";

    /// <summary>Blackboard key the ally is written to.</summary>
    [DataField]
    public string PatientKey = "Patient";

    /// <summary>Blackboard key the ally's place is written to.</summary>
    [DataField]
    public string PatientCoordinatesKey = "PatientCoordinates";

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _aid = sysManager.GetEntitySystem<MobAidSystem>();
        _items = sysManager.GetEntitySystem<MobItemUseSystem>();
        _ai = sysManager.GetEntitySystem<NumobSystem>();
        _transform = sysManager.GetEntitySystem<SharedTransformSystem>();
    }

    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (blackboard.TryGetValue<EntityUid>(Key, out var item, _entManager))
            _items.NoteSeek(owner, item);

        if (blackboard.TryGetValue<EntityUid>(PatientKey, out var patient, _entManager)
            && _entManager.EntityExists(patient))
        {
            _ai.Log(owner, MobDecisionKind.Aid, _transform.GetMapCoordinates(patient));
            _aid.NoteSeek(owner, patient);
        }
    }

    protected override async Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!_aid.TryFindAid(owner, out var patient, out var item))
            return (false, null);

        return (true, new Dictionary<string, object>
        {
            { Key, item },
            { CoordinatesKey, _items.TakeSpot(item) },
            { PatientKey, patient },
            { PatientCoordinatesKey, _entManager.GetComponent<TransformComponent>(patient).Coordinates },
        });
    }
}
