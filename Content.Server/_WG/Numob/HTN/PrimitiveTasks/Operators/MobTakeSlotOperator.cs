using Content.Server.NPC;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators;

/// <summary>Takes an attack slot on the hostile the mob sees.</summary>
[NumobRequires]
public sealed partial class MobTakeSlotOperator : MobOperator
{
    [Dependency] private IEntityManager _entManager = default!;
    private MobSensesSystem _senses = default!;
    private MobSquadSystem _squad = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _senses = sysManager.GetEntitySystem<MobSensesSystem>();
        _squad = sysManager.GetEntitySystem<MobSquadSystem>();
    }

    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);

        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (_entManager.TryGetComponent<MobSquadComponent>(owner, out var squad)
            && _senses.Sense(owner) is { Hostile: { } target })
            _squad.Take((owner, squad), target);
    }
}
