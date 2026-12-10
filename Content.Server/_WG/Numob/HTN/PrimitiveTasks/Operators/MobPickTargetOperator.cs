using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Robust.Shared.Map;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators;

/// <summary>
/// Plans with the mob's sensed hostile as the target. A visible hostile is followed; a hidden one is sought where
/// the mob thinks it is, never tracked through walls.
/// </summary>
[NumobRequires(typeof(MobSensesComponent))]
public sealed partial class MobPickTargetOperator : MobOperator
{
    private NumobSystem _ai = default!;
    private MobSensesSystem _senses = default!;

    /// <summary>Blackboard key the hostile goes in.</summary>
    [DataField]
    public string Key = "Target";

    /// <summary>Blackboard key the hostile's position goes in.</summary>
    [DataField]
    public string KeyCoordinates = "TargetCoordinates";

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _ai = sysManager.GetEntitySystem<NumobSystem>();
        _senses = sysManager.GetEntitySystem<MobSensesSystem>();
    }

    protected override async Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (_senses.Sense(owner) is not { Hostile: { } target } senses)
            return (false, null);

        EntityCoordinates coordinates;
        if (senses.HostileVisible)
            coordinates = new EntityCoordinates(target, Vector2.Zero);
        else if (senses.HostilePosition.MapId != MapId.Nullspace)
            coordinates = _ai.ToGridCoordinates(senses.HostilePosition);
        else if (senses.LastSeenPosition.MapId != MapId.Nullspace)
            coordinates = _ai.ToGridCoordinates(senses.LastSeenPosition);
        else
            return (false, null);

        return (true, new Dictionary<string, object>
        {
            { Key, target },
            { KeyCoordinates, coordinates },
        });
    }
}
