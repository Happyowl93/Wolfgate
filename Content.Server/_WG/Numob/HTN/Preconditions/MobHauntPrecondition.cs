using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob.HTN.Preconditions;

/// <summary>Met when a haunting mob has not seen a hostile for its calm time.</summary>
[NumobRequires(typeof(MobHauntComponent))]
public sealed partial class MobHauntPrecondition : HTNPrecondition
{
    [Dependency] private IEntityManager _entManager = default!;
    [Dependency] private IGameTiming _timing = default!;

    public override bool IsMet(NPCBlackboard blackboard)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!_entManager.TryGetComponent<MobHauntComponent>(owner, out var haunt))
            return false;

        return !_entManager.TryGetComponent<MobSensesComponent>(owner, out var senses)
            || senses.LastSeen == TimeSpan.Zero
            || _timing.CurTime >= senses.LastSeen + haunt.CalmTime;
    }
}
