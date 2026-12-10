using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Robust.Shared.Map;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators;

/// <summary>Plans with the mob's sensed hostile as the target.</summary>
public sealed partial class MobPickTargetOperator : HTNOperator
{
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
        _senses = sysManager.GetEntitySystem<MobSensesSystem>();
    }

    public override async Task<(bool Valid, Dictionary<string, object>? Effects)> Plan(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (_senses.Sense(owner) is not { Hostile: { } target })
            return (false, null);

        return (true, new Dictionary<string, object>
        {
            { Key, target },
            { KeyCoordinates, new EntityCoordinates(target, Vector2.Zero) },
        });
    }
}
