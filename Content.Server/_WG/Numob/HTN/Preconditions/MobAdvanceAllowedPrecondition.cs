using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;

namespace Content.Server._WG.Numob.HTN.Preconditions;

/// <summary>Met unless the mob has a gun, can't see a hostile and may not advance.</summary>
[NumobRequires]
public sealed partial class MobAdvanceAllowedPrecondition : HTNPrecondition
{
    private NumobSystem _ai = default!;
    private MobSquadSystem _squad = default!;
    private MobSensesSystem _senses = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _ai = sysManager.GetEntitySystem<NumobSystem>();
        _squad = sysManager.GetEntitySystem<MobSquadSystem>();
        _senses = sysManager.GetEntitySystem<MobSensesSystem>();
    }

    public override bool IsMet(NPCBlackboard blackboard)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (_senses.Sense(owner) is not { HostileVisible: false } || !_ai.HasGun(owner))
            return true;

        return _squad.CanAdvance(owner);
    }
}
