using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;

namespace Content.Server._WG.Numob.HTN.Preconditions;

/// <summary>Met when the mob has a hostile and no throw cooldown on that hostile is running.</summary>
[NumobRequires(typeof(MobSensesComponent))]
public sealed partial class MobThrowReadyPrecondition : HTNPrecondition
{
    private MobItemUseSystem _items = default!;
    private MobSensesSystem _senses = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _items = sysManager.GetEntitySystem<MobItemUseSystem>();
        _senses = sysManager.GetEntitySystem<MobSensesSystem>();
    }

    public override bool IsMet(NPCBlackboard blackboard)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        return _senses.Sense(owner) is { Hostile: { } hostile } && _items.CanThrowAt(hostile);
    }
}
