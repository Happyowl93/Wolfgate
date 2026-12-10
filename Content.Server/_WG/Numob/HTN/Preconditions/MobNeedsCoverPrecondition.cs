using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;
using Content.Shared.Damage;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob.HTN.Preconditions;

/// <summary>Met when the mob should take cover: morale, a blocked shot, a shooter it can't hit, threat or no ammo.</summary>
public sealed partial class MobNeedsCoverPrecondition : HTNPrecondition
{
    [Dependency] private IEntityManager _entManager = default!;
    [Dependency] private IGameTiming _timing = default!;
    private NumobSystem _ai = default!;
    private MobAimSystem _aim = default!;
    private MobThresholdSystem _thresholds = default!;
    private MobCoverSystem _cover = default!;
    private MobInventorySystem _inventory = default!;
    private MobMoraleSystem _morale = default!;
    private MobSensesSystem _senses = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _ai = sysManager.GetEntitySystem<NumobSystem>();
        _aim = sysManager.GetEntitySystem<MobAimSystem>();
        _thresholds = sysManager.GetEntitySystem<MobThresholdSystem>();
        _cover = sysManager.GetEntitySystem<MobCoverSystem>();
        _inventory = sysManager.GetEntitySystem<MobInventorySystem>();
        _morale = sysManager.GetEntitySystem<MobMoraleSystem>();
        _senses = sysManager.GetEntitySystem<MobSensesSystem>();
    }

    public override bool IsMet(NPCBlackboard blackboard)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!_entManager.TryGetComponent<MobCoverComponent>(owner, out var cover))
            return false;

        if (!_ai.HasGun(owner) && (_timing.CurTime < cover.NoCoverUntil || !ChargeHopeless(owner, cover)))
            return false;

        if (_morale.GetState(owner) >= MobMoraleState.Cover)
            return true;

        if (_senses.Sense(owner) is not { Hostile: not null } senses || _senses.IsRushed(owner) || _ai.StandsAndFires(owner))
            return false;

        if (senses.Threat is { } threat
            && _timing.CurTime < senses.ThreatUntil
            && _ai.HasGun(threat)
            && !_ai.HasClearShot(owner, threat))
            return true;

        if (senses.Guns > 0
            && _aim.IsBlocked(owner)
            && (_morale.GetSuppression(owner) > cover.BlockedCoverSuppression
                || _timing.CurTime < senses.ThreatUntil
                || _entManager.TryGetComponent<DamageableComponent>(owner, out var damageable)
                && _thresholds.TryGetIncapPercentage(owner, damageable.TotalDamage, out var hurt)
                && hurt.Value.Float() > cover.BlockedCoverHurt))
            return true;

        return _cover.WantsCover((owner, cover), senses)
            || cover.WhenGunEmpty && (_ai.HasEmptyGun(owner) && !_inventory.CanReload(owner) || _inventory.NeedsCoverToReload(owner));
    }

    /// <summary>Whether a mob with no gun is too far from an armed target to charge it.</summary>
    private bool ChargeHopeless(EntityUid owner, MobCoverComponent cover)
    {
        return _senses.Sense(owner) is { Hostile: not null, Guns: > 0 } senses
            && senses.HostileDistance > cover.ChargeDistance;
    }
}
