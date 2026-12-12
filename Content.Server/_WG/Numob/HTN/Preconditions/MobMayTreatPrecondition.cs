using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;

namespace Content.Server._WG.Numob.HTN.Preconditions;

/// <summary>
/// Met when the mob treats its own wounds in a fight and its treat gap has passed, or with <see cref="Calm"/>, out of
/// a fight and its calm gap has passed (<see cref="MobItemUseComponent"/>).
/// </summary>
[NumobRequires(typeof(MobItemUseComponent))]
public sealed partial class MobMayTreatPrecondition : HTNPrecondition
{
    private MobItemUseSystem _items = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _items = sysManager.GetEntitySystem<MobItemUseSystem>();
    }

    /// <summary>Checks the calm treatment out of a fight instead.</summary>
    [DataField]
    public bool Calm;

    public override bool IsMet(NPCBlackboard blackboard)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        return Calm ? _items.MayTreatCalm(owner) : _items.MayTreat(owner);
    }
}
