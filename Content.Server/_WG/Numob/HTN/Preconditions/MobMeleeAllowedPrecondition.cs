using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;

namespace Content.Server._WG.Numob.HTN.Preconditions;

/// <summary>With a gun and keep-distance, met only while a hostile is within that distance, else always met.</summary>
[NumobRequires]
public sealed partial class MobMeleeAllowedPrecondition : HTNPrecondition
{
    [Dependency] private IEntityManager _entManager = default!;
    private NumobSystem _ai = default!;
    private MobSensesSystem _senses = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _ai = sysManager.GetEntitySystem<NumobSystem>();
        _senses = sysManager.GetEntitySystem<MobSensesSystem>();
    }

    public override bool IsMet(NPCBlackboard blackboard)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!_entManager.TryGetComponent<MobKeepDistanceComponent>(owner, out var keep) || !_ai.HasGun(owner))
            return true;

        return _senses.Sense(owner) is { Hostile: not null } senses && senses.HostileDistance <= keep.Distance;
    }
}
