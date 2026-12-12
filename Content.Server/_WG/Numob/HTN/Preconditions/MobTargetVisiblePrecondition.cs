using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;

namespace Content.Server._WG.Numob.HTN.Preconditions;

/// <summary>Checks visibility and optionally requires a clear shot.</summary>
public sealed partial class MobTargetVisiblePrecondition : HTNPrecondition, INumobRequirements
{
    private MobCombatSystem _combat = default!;
    private MobSensesSystem _senses = default!;

    /// <summary>Met when the target is not visible instead.</summary>
    [DataField]
    public bool Invert;

    /// <summary>Also needs a clear shot, the line the gun system checks, so glass between counts as hidden.</summary>
    [DataField]
    public bool ClearShot;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _combat = sysManager.GetEntitySystem<MobCombatSystem>();
        _senses = sysManager.GetEntitySystem<MobSensesSystem>();
    }

    public override bool IsMet(NPCBlackboard blackboard)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        return IsVisible(owner) != Invert;
    }

    private bool IsVisible(EntityUid owner)
    {
        if (_senses.Sense(owner) is not { HostileVisible: true, Hostile: { } hostile })
            return false;

        return !ClearShot || _combat.HasClearShot(owner, hostile);
    }

    public void GetRequirements(List<Type> required)
    {
        if (!Invert)
            required.Add(typeof(MobSensesComponent));
    }
}
