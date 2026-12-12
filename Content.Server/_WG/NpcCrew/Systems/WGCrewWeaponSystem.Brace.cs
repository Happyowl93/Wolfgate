using Content.Server._WG.NpcCrew.Components;
using Content.Server._WG.Numob;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Shared._WG.NpcCrew;
using Content.Shared.NPC.Components;

namespace Content.Server._WG.NpcCrew.Systems;

/// <summary>What a crewman does about one hostile.</summary>
public enum WGCrewEngage : byte
{
    /// <summary>Leave it be.</summary>
    No,

    /// <summary>Fight it: shoot it in sight, or go after it.</summary>
    Engage,

    /// <summary>Stay drawn where he is and cover the approach to it, unseen.</summary>
    Brace,
}

/// <summary>
/// Bracing: a crewman who knows of a hostile aboard but may not go after it holds it (<see cref="Assess"/>), and
/// numob's overwatch (<see cref="MobOverwatchSystem"/>) has him cover the way it would come. Whether his skill braces
/// is <c>MobOverwatchComponent.Enabled</c>; the crew only keep the helm, the guns and the unprovoked out of it.
/// </summary>
public sealed partial class WGCrewWeaponSystem
{
    [Dependency] private MobOverwatchSystem _overwatch = default!;

    /// <summary>
    /// Whether this crewman braces for a hostile instead of letting it be: he is provoked, holds no station, and
    /// numob's overwatch lets him cover it. An unprovoked when-attacked crewman keeps working instead.
    /// </summary>
    private bool MayBrace(EntityUid uid, EntityUid target)
    {
        return Provoked(uid) && !IsStationCrew(uid) && _overwatch.MayCover(uid, target);
    }

    /// <summary>The helm, the guns and a crewman not provoked never cover a hostile.</summary>
    private void OnOverwatchAttempt(Entity<WGCrewComponent> ent, ref MobOverwatchAttemptEvent args)
    {
        if (!Provoked(ent) || IsStationCrew(ent))
            args.Cancelled = true;
    }

    /// <summary>The hostile this crewman braces for: numob's overwatch pick, which the attempt handler above vets.</summary>
    public EntityUid? BraceTarget(EntityUid uid) => _overwatch.PickTarget(uid);

    /// <summary>
    /// Whether the crewman's engagement rule lets him take part in a fight now: never for Never, always for on-sight
    /// crew, and for when-attacked crew only while they remember an attack.
    /// </summary>
    public bool Provoked(EntityUid uid)
    {
        if (!TryComp<WGCrewComponent>(uid, out var crew))
            return true;
        if (crew.Engagement == WGCrewEngagement.Never)
            return false;
        if (crew.Engagement == WGCrewEngagement.OnSight)
            return true;

        if (TryComp<NPCRetaliationComponent>(uid, out var retaliation) && retaliation.AttackMemoryLength != null)
        {
            foreach (var expiry in retaliation.AttackMemories.Values)
            {
                if (_timing.CurTime < expiry)
                    return true;
            }

            return false;
        }

        // No memory window: provoked for as long as someone is on the aggro list.
        return TryComp<FactionExceptionComponent>(uid, out var exceptions) && exceptions.Hostiles.Count > 0;
    }

    /// <summary>Whether a mob is this crewman's enemy: hostile to his faction, or someone he remembers attacking him.</summary>
    public bool IsEnemy(EntityUid uid, EntityUid target)
    {
        return IsHostile(uid, CompOrNull<NpcFactionMemberComponent>(uid), target) || RecentlyAttackedBy(uid, target);
    }

    /// <summary>How long the crewman has known of a hostile without seeing it, by numob's memory of it.</summary>
    public TimeSpan UnseenFor(EntityUid uid, EntityUid target)
    {
        if (_senses.GetKnown(uid, target) is not { } known)
            return TimeSpan.Zero;

        var since = known.LastSeen > known.NoticedAt ? known.LastSeen : known.NoticedAt;
        return _timing.CurTime - since;
    }

    /// <summary>The hostile the crewman is after or covering, if any.</summary>
    public EntityUid? Focus(EntityUid ent, HTNComponent? plan)
    {
        if (plan != null && plan.Blackboard.TryGetValue<EntityUid>("Target", out var target, EntityManager))
            return target;
        return _overwatch.Covering(ent);
    }
}
