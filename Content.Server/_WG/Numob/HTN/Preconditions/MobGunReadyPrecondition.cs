using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;

namespace Content.Server._WG.Numob.HTN.Preconditions;

/// <summary>Met when the mob holds a gun that has rounds.</summary>
[NumobRequires]
public sealed partial class MobGunReadyPrecondition : HTNPrecondition
{
    private NumobSystem _ai = default!;

    /// <summary>Met instead when the mob holds a gun that is empty.</summary>
    [DataField]
    public bool Invert;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _ai = sysManager.GetEntitySystem<NumobSystem>();
    }

    public override bool IsMet(NPCBlackboard blackboard)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        return _ai.HasGun(owner) && _ai.HasEmptyGun(owner) == Invert;
    }
}
