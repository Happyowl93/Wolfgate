using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;

namespace Content.Server._WG.Numob.HTN.Preconditions;

/// <summary>Met unless the mob's squad holds it back for lack of an attack slot on its hostile.</summary>
public sealed partial class MobHasSlotPrecondition : HTNPrecondition, INumobRequirements
{
    [Dependency] private IEntityManager _entManager = default!;
    private NumobSystem _ai = default!;
    private MobSensesSystem _senses = default!;
    private MobSquadSystem _squad = default!;

    /// <summary>Met when the mob is held back instead.</summary>
    [DataField]
    public bool Invert;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _ai = sysManager.GetEntitySystem<NumobSystem>();
        _senses = sysManager.GetEntitySystem<MobSensesSystem>();
        _squad = sysManager.GetEntitySystem<MobSquadSystem>();
    }

    public override bool IsMet(NPCBlackboard blackboard)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        var met = !_entManager.TryGetComponent<MobSquadComponent>(owner, out var squad)
            || _senses.Sense(owner) is not { Allies: > 0, Hostile: { } target } senses
            || _senses.IsRushed(owner)
            || (squad.Melee
                ? senses.HostileDistance > squad.CloseRange || _squad.Holds((owner, squad), target)
                : senses.HostileDistance <= squad.CloseRange || !_ai.HasGun(owner) || _squad.CanHold((owner, squad), target));
        return met != Invert;
    }

    public void GetRequirements(List<Type> required)
    {
        // Met for a mob in no squad, so only the inverted check needs one.
        if (!Invert)
            return;

        required.Add(typeof(MobSquadComponent));
        required.Add(typeof(MobSensesComponent));
    }
}
