using Content.Server._WG.Dormancy;
using Content.Server._WG.NpcCrew.Components;
using Content.Server._WG.Numob;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Shared._WG.CCVar;
using Content.Shared._WG.NpcCrew;
using Robust.Shared.Configuration;
using Robust.Shared.Map;

namespace Content.Server._WG.NpcCrew.Systems;

/// <summary>
/// Decides which crew must keep thinking with no player nearby, answering the NPC sleep pass
/// (<see cref="NPCStayAwakeEvent"/>). Flying, gunnery, radio, alerts and boarding detection run in their own systems,
/// so a crewman at its station with nothing to react to can sleep.
/// </summary>
public sealed partial class WGCrewSleepSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _config = default!;
    [Dependency] private WGCrewSystem _crew = default!;
    [Dependency] private WGCrewAlertSystem _alerts = default!;
    [Dependency] private WGCrewSecuritySystem _security = default!;
    [Dependency] private WGCrewWorkSystem _work = default!;
    [Dependency] private MobEvaSystem _eva = default!;
    [Dependency] private MobSensesSystem _senses = default!;
    [Dependency] private MobAggroSystem _aggro = default!;
    [Dependency] private MobCommandSystem _commands = default!;
    [Dependency] private WGDormancySystem _dormancy = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private bool _sleepIdle;

    public override void Initialize()
    {
        base.Initialize();
        Subs.CVar(_config, NpcCrewCVars.SleepIdle, value => _sleepIdle = value, true);
        SubscribeLocalEvent<WGCrewComponent, NPCStayAwakeEvent>(OnStayAwake);
    }

    private void OnStayAwake(Entity<WGCrewComponent> ent, ref NPCStayAwakeEvent args)
    {
        args.StaysAwake |= StaysAwake(ent);
    }

    /// <summary>Whether this NPC is crew that has to stay awake whatever the distance to the nearest player.</summary>
    public bool StaysAwake(EntityUid uid)
    {
        if (!TryComp<WGCrewComponent>(uid, out var crew) || !crew.KeepActive)
            return false;
        if (!_sleepIdle)
            return true;

        // A camp or wreck crew on planet ground no player is near has no one to work for.
        if (!_dormancy.IsActive(uid))
            return false;

        // Numob has it after a hostile, or it is under orders; standing down needs no thought.
        if (_senses.Sense(uid) is { Hostile: not null }
            || _commands.Kind(uid) is not (MobCommandKind.None or MobCommandKind.StandDown))
            return true;

        // Still on the way to the shuttle console or the gunnery console.
        if (crew.Duty == WGCrewDuties.Pilot && TryComp<WGPilotDutyComponent>(uid, out var pilot) && !pilot.AtHelm
            || crew.Duty == WGCrewDuties.Gunnery && TryComp<WGGunnerDutyComponent>(uid, out var gunner) && !gunner.AtConsole)
            return true;

        var xform = Transform(uid);
        if (_crew.HomeGrid(uid, crew) is not { } home || xform.GridUid != home)
            return true;

        // Off the spot the HTN wants it at, it walks there before it rests. Pilots and gunners work from their console.
        if (crew.Duty != WGCrewDuties.Pilot && crew.Duty != WGCrewDuties.Gunnery && TryComp<HTNComponent>(uid, out var htn)
            && htn.Blackboard.TryGetValue<EntityCoordinates>(WGCrewSystem.PostKey, out var post, EntityManager)
            && !TerminatingOrDeleted(post.EntityId) && !_transform.InRange(xform.Coordinates, post, crew.PostRange + 1f))
            return true;

        if (_alerts.IsAlerted(home, crew.Group) || _security.HasThreat(uid) || _work.HomeGrid(uid) != null)
            return true;

        // A medic can be assigned a patient while asleep at their post.
        if (CompOrNull<WGCrewMedicComponent>(uid)?.Patient != null || _eva.OnErrand(uid)
            || EntityManager.System<WGCrewChefSystem>().HasJob(uid)
            || HasComp<WGCrewOutfitComponent>(uid) && EntityManager.System<WGCrewOutfitSystem>().TryFindPiece(uid, out _, out _, out _))
            return true;

        if (_aggro.HasAnyGrudge(uid))
            return true;

        // Bad air has to be walked out of, except by a crewman kitted out or immune to stand in it.
        if (HasComp<WGCrewVoidKitComponent>(uid) || _eva.IsImmune(uid))
            return false;
        return !_eva.InBreathableAir(uid, CompOrNull<MobEvaComponent>(uid)?.FoulAir ?? 1f, xform);
    }
}
