using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob.HTN.Preconditions;

/// <summary>Met once the time <c>MobStartCooldownOperator</c> stored under the key has passed, or when none is stored.</summary>
[NumobRequires]
public sealed partial class MobCooldownPrecondition : HTNPrecondition
{
    [Dependency] private IEntityManager _entManager = default!;
    [Dependency] private IGameTiming _timing = default!;

    /// <summary>Blackboard key of the time the cooldown ends.</summary>
    [DataField(required: true)]
    public string Key = string.Empty;

    public override bool IsMet(NPCBlackboard blackboard)
    {
        return !blackboard.TryGetValue<TimeSpan>(Key, out var until, _entManager) || _timing.CurTime >= until;
    }
}
