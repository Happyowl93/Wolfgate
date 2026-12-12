using Content.Server._WG.NpcCrew.Components;
using Content.Server._WG.Numob;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Shared._WG.NpcCrew;
using Content.Shared.Interaction;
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
/// Bracing: a crewman who knows of a hostile aboard but may not go after it keeps his weapon up and covers the way it
/// would come. What he has seen of it is numob's (<see cref="MobKnownHostile"/>).
/// </summary>
public sealed partial class WGCrewWeaponSystem
{
    [Dependency] private RotateToFaceSystem _rotateToFace = default!;

    /// <summary>The longest a crewman covers the approach to one hostile he never gets sight of.</summary>
    private static readonly TimeSpan BraceLimit = TimeSpan.FromSeconds(90);

    /// <summary>How long a brace holds without being renewed by the brace task.</summary>
    private static readonly TimeSpan BraceLease = TimeSpan.FromSeconds(2);

    /// <summary>How long after a brace lapses a new one on the same hostile still counts from the first.</summary>
    private static readonly TimeSpan ContactMemory = TimeSpan.FromSeconds(60);

    /// <summary>How often a brace checks it still holds.</summary>
    private static readonly TimeSpan BraceCheckGap = TimeSpan.FromSeconds(0.5);

    /// <summary>Whether this crewman braces for a hostile instead of letting it be: his skill braces, he holds no station, and he has not covered it in vain for too long.</summary>
    private bool MayBrace(EntityUid uid, WGCrewComponent crew, EntityUid target)
    {
        if (!WGCrewSkills.Of(crew).Braces || IsStationCrew(uid) || !TryComp<WGCrewWeaponComponent>(uid, out var weapon))
            return false;

        if (weapon.Braced != target)
            return true;

        var since = weapon.BraceSince;
        if (_senses.GetKnown(uid, target) is { } known && known.LastSeen > since)
            since = known.LastSeen;
        return _timing.CurTime < since + BraceLimit;
    }

    /// <summary>The hostile this crewman braces for.</summary>
    public EntityUid? BraceTarget(EntityUid uid) => PickBraceTarget(uid);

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

    /// <summary>Starts or renews the crewman's brace on a hostile, keeping when it started if it is the same one.</summary>
    public void Brace(Entity<WGCrewWeaponComponent> ent, EntityUid target)
    {
        var now = _timing.CurTime;
        if (ent.Comp.Braced != target || now >= ent.Comp.BracedUntil + ContactMemory)
            ent.Comp.BraceSince = now;
        ent.Comp.Braced = target;
        ent.Comp.BracedUntil = now + BraceLease;
    }

    /// <summary>
    /// Renews a brace, facing the hostile's way. False once the crewman should stop: numob no longer holds it, as it
    /// can be fought now or is forgotten.
    /// </summary>
    public bool HoldBrace(Entity<WGCrewWeaponComponent> ent, EntityUid target)
    {
        var now = _timing.CurTime;
        if (now >= ent.Comp.NextBraceCheck)
        {
            ent.Comp.NextBraceCheck = now + BraceCheckGap;
            // Numob holds it each sense pass while the crew's brace rule or the squad's hunters keep him back.
            if (_senses.GetKnown(ent, target) is not { Held: true } || !Provoked(ent))
                return false;
        }

        Brace(ent, target);
        if (!TerminatingOrDeleted(target))
            _rotateToFace.TryFaceCoordinates(ent, _xformSystem.GetWorldPosition(target));
        return true;
    }

    /// <summary>Whether the crewman is covering the approach to a hostile right now.</summary>
    public bool IsBracing(Entity<WGCrewWeaponComponent> ent)
    {
        return ent.Comp.Braced != null && _timing.CurTime < ent.Comp.BracedUntil;
    }

    /// <summary>How long the crewman has known of a hostile without seeing it, by numob's memory of it.</summary>
    public TimeSpan UnseenFor(EntityUid uid, EntityUid target)
    {
        if (_senses.GetKnown(uid, target) is not { } known)
            return TimeSpan.Zero;

        var since = known.LastSeen > known.NoticedAt ? known.LastSeen : known.NoticedAt;
        return _timing.CurTime - since;
    }

    /// <summary>The hostile the crewman is after or braced for, if any.</summary>
    public EntityUid? Focus(Entity<WGCrewWeaponComponent> ent, HTNComponent? plan)
    {
        if (plan != null && plan.Blackboard.TryGetValue<EntityUid>("Target", out var target, EntityManager))
            return target;
        return IsBracing(ent) ? ent.Comp.Braced : null;
    }
}
