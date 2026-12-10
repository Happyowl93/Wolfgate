using Content.Shared.Damage.Prototypes;
using Robust.Shared.Prototypes;

namespace Content.Server._WG.Numob;

/// <summary>Lets a mob see hazard tiles, stay off them and get away from what hurts it.</summary>
[RegisterComponent]
public sealed partial class MobHazardComponent : Component
{
    /// <summary>The hazard entities this mob avoids.</summary>
    [DataField]
    public ProtoId<MobHazardSetPrototype> Set = "Default";

    /// <summary>Damage types with no attacker that count as hurt from the tile. Heat and cold follow the mob.</summary>
    [DataField]
    public List<ProtoId<DamageTypePrototype>> HurtTypes = new() { "Shock", "Caustic", "Radiation" };

    /// <summary>Seconds a mob keeps escaping after it was last hurt by its surroundings.</summary>
    [DataField]
    public TimeSpan HurtMemory = TimeSpan.FromSeconds(2);

    /// <summary>Most tiles searched outward when looking for a safe one.</summary>
    [DataField]
    public int EscapeRange = 8;

    /// <summary>Different tiles hurt within <see cref="AreaWindow"/> that show the hurt follows the mob.</summary>
    [DataField]
    public int AreaTiles = 3;

    /// <summary>Window for <see cref="AreaTiles"/>.</summary>
    [DataField]
    public TimeSpan AreaWindow = TimeSpan.FromSeconds(10);

    /// <summary>How long the mob stops learning and escaping once the hurt follows it.</summary>
    [DataField]
    public TimeSpan AreaIgnore = TimeSpan.FromSeconds(30);

    /// <summary>Until when the mob counts as hurt by its surroundings.</summary>
    [ViewVariables]
    public TimeSpan HurtUntil;

    /// <summary>Until when hurt is ignored, because it came on tile after tile.</summary>
    [ViewVariables]
    public TimeSpan AreaHurtUntil;

    /// <summary>Tiles the mob was recently hurt on, newest last.</summary>
    [ViewVariables]
    public List<(EntityUid Grid, Vector2i Tile, TimeSpan At)> RecentHurt = new();
}
