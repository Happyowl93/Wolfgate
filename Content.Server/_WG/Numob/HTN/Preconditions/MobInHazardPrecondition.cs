using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;

namespace Content.Server._WG.Numob.HTN.Preconditions;

/// <summary>Met when the mob stands on a hazard or was hurt by its surroundings a moment ago.</summary>
[NumobRequires(typeof(MobHazardComponent))]
public sealed partial class MobInHazardPrecondition : HTNPrecondition
{
    private MobHazardSystem _hazard = default!;

    /// <summary>Met only when the mob burns on a safe tile, so rolling puts it out.</summary>
    [DataField]
    public bool BurningOnSafe;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _hazard = sysManager.GetEntitySystem<MobHazardSystem>();
    }

    public override bool IsMet(NPCBlackboard blackboard)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        return BurningOnSafe ? _hazard.ShouldResistFire(owner) : _hazard.InHazard(owner);
    }
}
