using Content.Shared.NPC.Systems;

namespace Content.Server._WG.Numob;

public sealed partial class NumobSystem
{
    [Dependency] private NpcFactionSystem _faction = default!;

    /// <summary>
    /// Whether the mob treats the other as an ally: one it holds fire for, alerts and counts on. Faction friendliness
    /// unless a module answering <see cref="MobAllyCheckEvent"/> on the mob says otherwise.
    /// </summary>
    public bool IsAlly(EntityUid mob, EntityUid other)
    {
        var ev = new MobAllyCheckEvent(other, _faction.IsEntityFriendly(mob, other));
        RaiseLocalEvent(mob, ref ev);
        return ev.Ally;
    }
}

/// <summary>Raised on a mob to decide whether another entity is its ally; starts from faction friendliness.</summary>
[ByRefEvent]
public record struct MobAllyCheckEvent(EntityUid Other, bool Ally);
