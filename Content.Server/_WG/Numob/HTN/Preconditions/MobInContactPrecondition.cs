using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob.HTN.Preconditions;

/// <summary>Met while the mob has a hostile or a recent threat, or when it has no senses.</summary>
public sealed partial class MobInContactPrecondition : HTNPrecondition, INumobRequirements
{
    [Dependency] private IGameTiming _timing = default!;
    private MobSensesSystem _senses = default!;

    /// <summary>Ignores a recent threat and only counts a sensed hostile.</summary>
    [DataField]
    public bool SensedOnly;

    /// <summary>Met when the mob is not in contact instead.</summary>
    [DataField]
    public bool Invert;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _senses = sysManager.GetEntitySystem<MobSensesSystem>();
    }

    public override bool IsMet(NPCBlackboard blackboard)
    {
        var senses = _senses.Sense(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
        var met = senses == null || senses.Hostile != null || !SensedOnly && _timing.CurTime < senses.ThreatUntil;
        return met != Invert;
    }

    public void GetRequirements(List<Type> required)
    {
        // A mob without senses counts as in contact, so only the inverted check needs them.
        if (Invert)
            required.Add(typeof(MobSensesComponent));
    }
}
