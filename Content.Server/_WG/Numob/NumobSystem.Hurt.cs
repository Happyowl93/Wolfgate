using Content.Shared._WG.Wolfmed.Consciousness;
using Content.Shared.Damage;
using Content.Shared.Mobs.Systems;

namespace Content.Server._WG.Numob;

public sealed partial class NumobSystem
{
    [Dependency] private MobThresholdSystem _thresholds = default!;

    /// <summary>Wolfmed depth at which a body goes down. Below it, hurt is the depth as a share of this.</summary>
    private const float WolfmedDownDepth = 0.35f;

    /// <summary>
    /// How close the mob is to going down, 0 to 1. Counts Wolfmed pain and blood loss, not only damage.
    /// </summary>
    public float Hurt(EntityUid uid)
    {
        var hurt = 0f;
        if (TryComp<DamageableComponent>(uid, out var damageable)
            && _thresholds.TryGetIncapPercentage(uid, damageable.TotalDamage, out var share))
            hurt = share.Value.Float();

        if (!TryComp<WolfmedConsciousnessComponent>(uid, out var consciousness))
            return hurt;

        if (consciousness.State != WolfmedConsciousness.Up)
            return 1f;

        return MathF.Max(hurt, Math.Clamp(consciousness.Depth / WolfmedDownDepth, 0f, 1f));
    }
}
