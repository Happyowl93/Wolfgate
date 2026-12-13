using Content.Server._WG.NpcCrew;
using Content.Server._WG.NpcCrew.Components;
using Content.Server._WG.NpcCrew.Systems;
using Content.Shared._WG.CCVar;
using Robust.Shared.Configuration;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob.Ship;

/// <summary>Gives ship crews numob and keeps it to the crew's own rules for who is fought.</summary>
public sealed partial class MobShipCrewSystem : EntitySystem
{
    [Dependency] private IComponentFactory _factory = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private MobSensesSystem _senses = default!;
    [Dependency] private NumobSystem _ai = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private WGCrewSystem _crew = default!;
    [Dependency] private WGCrewWeaponSystem _weapons = default!;

    /// <summary>The family every converted crewman gets.</summary>
    public static readonly ProtoId<MobFamilyPrototype> Family = "ShipCrew";

    /// <summary>Overrides the cvar for crews spawned while it is set, so a test can pick the brain per crew.</summary>
    public bool? Forced;

    private bool _enabled;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MobShipCrewComponent, MobHostileCheckEvent>(OnHostileCheck);
        SubscribeLocalEvent<WGCrewAlertEvent>(OnAlert);
        SubscribeLocalEvent<WGCrewAlertClearedEvent>(OnAlertCleared);

        Subs.CVar(_cfg, NumobCVars.NumobCrews, value => _enabled = value, true);
    }

    /// <summary>Gives a freshly spawned crewman numob. Crew sent to take people alive keep their own brain.</summary>
    public void Convert(EntityUid mob)
    {
        if (!(Forced ?? _enabled) || HasComp<NumobComponent>(mob) || HasComp<WGCrewGrabberComponent>(mob))
            return;

        var numob = _factory.GetComponent<NumobComponent>();
        numob.Family = Family;
        AddComp(mob, numob);
    }

    private void OnHostileCheck(Entity<MobShipCrewComponent> ent, ref MobHostileCheckEvent args)
    {
        args.Allowed = _weapons.Assess(ent, args.Hostile) != WGCrewEngage.No;
    }

    private void OnAlert(ref WGCrewAlertEvent args)
    {
        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<MobShipCrewComponent, WGCrewComponent, MobSensesComponent>();
        while (query.MoveNext(out var uid, out _, out var crew, out var senses))
        {
            if (crew.Group != args.Group || _crew.HomeGrid(uid, crew) != args.Grid)
                continue;

            foreach (var hostile in args.Hostiles)
            {
                if (TerminatingOrDeleted(hostile) || _weapons.Assess(uid, hostile) == WGCrewEngage.No)
                    continue;

                _senses.Tell((uid, senses), _transform.GetMapCoordinates(hostile), hostile, hostile, now);
            }
        }
    }

    private void OnAlertCleared(ref WGCrewAlertClearedEvent args)
    {
        var query = EntityQueryEnumerator<MobShipCrewComponent, WGCrewComponent>();
        while (query.MoveNext(out var uid, out _, out var crew))
        {
            if (crew.Group == args.Group && _crew.HomeGrid(uid, crew) == args.Grid)
                _senses.ClearAlert(uid);
        }
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (!_ai.Running)
            return;

        // The crew's duties holster the weapon, so a crewman with a hostile draws and loads it the crew's way.
        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<MobShipCrewComponent, MobSensesComponent>();
        while (query.MoveNext(out var uid, out var ship, out var senses))
        {
            if (now < ship.NextReady)
                continue;

            ship.NextReady = now + TimeSpan.FromSeconds(ship.ReadyInterval);
            if (senses.Hostile == null && now >= senses.ThreatUntil)
                continue;

            if (_weapons.TryDraw(uid))
                _weapons.TryReloadOrSwitch(uid);
        }
    }
}
