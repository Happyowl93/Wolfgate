using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;
using Content.Shared.Damage;
using Content.Shared.Mobs.Systems;

namespace Content.Server._WG.Numob.HTN.Preconditions;

/// <summary>Met when the mob's damage is past a share of its incapacitation threshold.</summary>
public sealed partial class MobHurtPrecondition : HTNPrecondition
{
    [Dependency] private IEntityManager _entManager = default!;
    private MobThresholdSystem _thresholds = default!;

    /// <summary>Share of the incapacitation threshold, from 0 to 1.</summary>
    [DataField(required: true)]
    public float Above;

    /// <summary>Met when the mob is at or below the share instead.</summary>
    [DataField]
    public bool Invert;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _thresholds = sysManager.GetEntitySystem<MobThresholdSystem>();
    }

    public override bool IsMet(NPCBlackboard blackboard)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        var met = _entManager.TryGetComponent<DamageableComponent>(owner, out var damageable)
            && _thresholds.TryGetIncapPercentage(owner, damageable.TotalDamage, out var percentage)
            && percentage.Value.Float() > Above;
        return met != Invert;
    }
}
