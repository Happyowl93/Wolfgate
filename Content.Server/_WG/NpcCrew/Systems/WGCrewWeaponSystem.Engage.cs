using Content.Server._WG.NpcCrew.Components;
using Content.Server._WG.Numob;
using Content.Server.NPC.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Components;
using Content.Shared.NPC.Systems;
using Content.Shared._WG.NpcCrew;
using System.Linq;

namespace Content.Server._WG.NpcCrew.Systems;

/// <summary>
/// The crew's rules of engagement over numob's senses: which hostiles a crewman fights, which he only covers and which
/// he leaves be (<see cref="Assess"/>, numob's <see cref="MobJudgeHostileEvent"/> answered in
/// <see cref="WGCrewNumobSystem"/>). Rules of other modules, such as a boarding party's hold-fire (NpcIntents) or the
/// Boss (ShipCommand), answer that event themselves. Numob notices, sees, tracks and picks the target; the crew's reads
/// of it (<see cref="PickTarget"/>, <see cref="HasLiveThreat"/>) come from there.
/// </summary>
public sealed partial class WGCrewWeaponSystem
{
    [Dependency] private MobStateSystem _mobs = default!;
    [Dependency] private NpcFactionSystem _factions = default!;
    [Dependency] private MobEvaSystem _eva = default!;
    [Dependency] private MobSquadSystem _squads = default!;
    [Dependency] private MobGroupSystem _groups = default!;
    [Dependency] private Robust.Shared.Timing.IGameTiming _timing = default!;
    [Dependency] private SharedTransformSystem _xformSystem = default!;
    [Dependency] private MobSensesSystem _senses = default!;
    [Dependency] private MobGrenadeSystem _grenades = default!;

    /// <summary>How far a crewman sees for the crew's own checks: a stranger in sight, a theft, a body.</summary>
    public const float SightRange = 10f;

    /// <summary>Whether a living hostile his rules let him fight is numob's target for him now.</summary>
    public bool HasLiveThreat(EntityUid uid) => PickTarget(uid) != null;

    /// <summary>The hostile numob has him fight: one the crew's rules let him engage.</summary>
    public EntityUid? PickTarget(EntityUid uid)
    {
        return _senses.Sense(uid) is { Hostile: { } hostile } && _senses.IsFighting(hostile) ? hostile : null;
    }

    /// <summary>Crew defend their assigned ship without pursuing targets across docking connections.</summary>
    public bool CanEngage(EntityUid uid, EntityUid target) => Assess(uid, target) == WGCrewEngage.Engage;

    /// <summary>
    /// Whether the crewman fights a hostile, covers the approach to it unseen, or leaves it be, by the crew's own rules.
    /// Other modules' rules come on top through <see cref="MobJudgeHostileEvent"/>.
    /// </summary>
    public WGCrewEngage Assess(EntityUid uid, EntityUid target)
    {
        // Numob's rule: one who is down, out cold or has given up is no longer fought.
        if (TerminatingOrDeleted(target) || !_senses.IsFighting(target) || Transform(uid).GridUid is not { } grid)
            return WGCrewEngage.No;

        // Someone it has finished with.
        if (_factions.IsIgnored(uid, target))
            return WGCrewEngage.No;

        if (HasComp<WGCrewNonLethalComponent>(uid) && CompOrNull<Content.Shared.Cuffs.Components.CuffableComponent>(target)?.CuffedHandCount > 0)
            return WGCrewEngage.No;

        TryComp<WGCrewComponent>(uid, out var crew);
        if (OnSight(uid, crew, grid, target))
            return WGCrewEngage.Engage;
        if (Transform(target).GridUid != grid)
            return WGCrewEngage.No;

        var attacked = WasAttackedBy(uid, target);
        // Off his post's grid a crewman starts nothing. He answers whoever attacked him, in sight, only when sent
        // there on a job or a raid, or when the attacker is his faction's enemy anyway, as for a raider carried off;
        // one who only defends his ship goes home instead of following anyone off it.
        var away = crew?.Post is { } post && post.EntityId != grid;
        if (away && (!attacked || !OnErrand(uid, crew!, grid) && !IsFactionEnemy(uid, target)))
            return WGCrewEngage.No;
        if (IsStationCrew(uid) && !attacked)
            return WGCrewEngage.No;
        if (CanSee(uid, target))
            return WGCrewEngage.Engage;
        if (away)
            return WGCrewEngage.No;

        // Out of sight. Only a hostile numob's memory holds (his own sighting, his squad's, a radio report) is followed.
        // Who of the crew goes looking is numob's squad's (MobSquadComponent.Hunters); the rest keep track of it and
        // brace where they are. Nobody leaves good air to follow anyone into a spaced compartment, and nobody walks
        // into a grenade's blast.
        if (!attacked && _senses.GetKnown(uid, target) == null)
            return WGCrewEngage.No;
        var hold = crew != null && MayBrace(uid, target) ? WGCrewEngage.Brace : WGCrewEngage.No;
        // A mustered crew holds as one whatever each man's skill, and goes after the hostile only on the push.
        var muster = _squads.GetRally(uid);
        if (muster != MobSquadRallyPosture.None)
            hold = WGCrewEngage.Brace;
        if (crew is { Pursues: false } || HasAir(uid) && !HasAir(target) || _grenades.BlastHeld(target))
            return hold;
        if (muster != MobSquadRallyPosture.None)
            return muster == MobSquadRallyPosture.Push ? WGCrewEngage.Engage : hold;
        // While his crew is mustered, a crewman outside the muster, at the helm or a gun, leaves the hunting to it.
        if (_groups.TryGetKey(uid, out var group) && _squads.IsRallying(group))
            return RecentlyAttackedBy(uid, target) ? WGCrewEngage.Engage : hold;

        return WGCrewEngage.Engage;
    }

    /// <summary>
    /// Whether the target struck this crewman himself lately, by numob's memory: his last attacker within its threat
    /// memory, or a known hostile whose damage to him has not yet faded. A crewmate's attack does not count.
    /// </summary>
    private bool RecentlyAttackedBy(EntityUid uid, EntityUid target)
    {
        if (_senses.Sense(uid) is not { } senses)
            return false;

        return senses.Threat == target && _timing.CurTime < senses.ThreatUntil
               || _senses.GetKnown(uid, target) is { Damage: > 0f };
    }

    /// <summary>
    /// Whether an on-sight crewman opens fire on a faction enemy he sees: anywhere for the hands, only aboard for the
    /// helm, guns and radio, which stay manned against anyone outside.
    /// </summary>
    private bool OnSight(EntityUid uid, WGCrewComponent? crew, EntityUid grid, EntityUid target)
    {
        if (!TryComp<WGCrewOnSightComponent>(crew?.Post?.EntityId ?? grid, out var onSight)
            || Transform(target).GridUid != grid && IsStationCrew(uid)
            || !IsFactionEnemy(uid, target) || !CanSee(uid, target))
            return false;

        var company = WGCompanyFamily.Of(CompOrNull<Content.Shared._Mono.Company.CompanyComponent>(target)?.CompanyName.Id);
        return company.Length == 0 || !onSight.Spares.Any(spared => WGCompanyFamily.Of(spared) == company);
    }

    /// <summary>The faction lookup's hostility rule for one known mob.</summary>
    private bool IsHostile(EntityUid uid, NpcFactionMemberComponent? member, EntityUid target)
    {
        if (target == uid || TerminatingOrDeleted(target) || _factions.IsIgnored(uid, target))
            return false;
        if (_factions.GetHostiles(uid).Contains(target))
            return true;
        return member != null && _factions.IsMemberOfAny(target, member.HostileFactions)
            && !_factions.IsEntityFriendly(uid, target);
    }

    /// <summary>Whether the target belongs to a faction the crewman's own is hostile to, attack or no attack.</summary>
    private bool IsFactionEnemy(EntityUid uid, EntityUid target)
    {
        return TryComp<NpcFactionMemberComponent>(uid, out var member)
               && _factions.IsMemberOfAny(target, member.HostileFactions) && !_factions.IsEntityFriendly(uid, target);
    }

    /// <summary>Whether a crewman off his post's grid was sent aboard it: a work job, or his crew raiding it.</summary>
    private bool OnErrand(EntityUid uid, WGCrewComponent crew, EntityUid grid)
    {
        if (EntityManager.System<WGCrewWorkSystem>().HasJob(uid))
            return true;

        return crew.Post is { } post
               && EntityManager.System<WGCrewObjectiveSystem>().IsRaiding(post.EntityId, crew.Group, grid);
    }

    /// <summary>Whether a mob needs no air, or stands in air numob's EVA would breathe without internals.</summary>
    private bool HasAir(EntityUid mob)
    {
        return _eva.IsImmune(mob) || _eva.InBreathableAir(Transform(mob), CompOrNull<MobEvaComponent>(mob)?.FoulAir ?? 1f);
    }

    /// <summary>Station operators leave their job only to defend themselves against a personal attacker.</summary>
    public bool IsStationCrew(EntityUid uid) => TryComp<WGCrewComponent>(uid, out var crew)
        && (crew.Duty is WGCrewDuties.Pilot or WGCrewDuties.Gunnery
            || crew.Role == WGCrewRoles.Captain || crew.Role == WGCrewRoles.RadioOperator);

    private bool WasAttackedBy(EntityUid uid, EntityUid target) => TryComp<NPCRetaliationComponent>(uid, out var retaliation)
        && retaliation.AttackMemories.Any(memory => memory.Key == target && _timing.CurTime < memory.Value);

    /// <summary>
    /// Whether the crewman sees the target: numob's sight test within his normal vision. A mob numob counts as
    /// stealthed to him (<see cref="MobSensesSystem.IsStealthed"/>, unless revealed) is not seen, unless
    /// <paramref name="ignoreStealth"/>.
    /// </summary>
    public bool CanSee(EntityUid uid, EntityUid target, bool ignoreStealth = false) => !TerminatingOrDeleted(target)
        && (ignoreStealth || !_senses.IsStealthed(target, CompOrNull<MobSensesComponent>(uid)?.StealthThreshold ?? WGCrewStealthSystem.StealthThreshold))
        && _senses.CanSeeEntity(uid, target, SightRange);
}
