using Content.Server._WG.Numob.Ship;
using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;

namespace Content.Server._WG.Numob.HTN.Preconditions;

/// <summary>
/// Met while a crewman has a reason to fetch pressure gear, or with <see cref="Return"/> to put it back.
/// </summary>
public sealed partial class MobEvaPrecondition : HTNPrecondition
{
    private MobEvaSystem _eva = default!;

    /// <summary>Asks whether gear he took from storage should go back.</summary>
    [DataField]
    public bool Return;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _eva = sysManager.GetEntitySystem<MobEvaSystem>();
    }

    public override bool IsMet(NPCBlackboard blackboard)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        return Return ? _eva.ShouldReturn(owner) : _eva.WantsGear(owner);
    }
}
