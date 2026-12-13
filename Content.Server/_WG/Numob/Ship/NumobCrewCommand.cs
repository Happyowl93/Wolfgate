using System.Linq;
using System.Numerics;
using Content.Server._WG.Administration.Systems;
using Content.Server._WG.NpcCrew;
using Content.Server._WG.NpcCrew.Components;
using Content.Server._WG.NpcCrew.Systems;
using Content.Server.Administration;
using Content.Server.Spawners.Components;
using Content.Shared._NF.Shipyard.Prototypes;
using Content.Shared._WG.NpcCrew;
using Content.Shared.Administration;
using Robust.Shared.Console;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Server._WG.Numob.Ship;

/// <summary>
/// Sets up a ship crew playtest: a crewed ship to board with a kitted ship for the admin, or two crewed ships that
/// attack each other.
/// </summary>
[AdminCommand(AdminFlags.Debug)]
public sealed class NumobCrewCommand : LocalizedEntityCommands
{
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private AdminVesselSpawnSystem _vessels = default!;
    [Dependency] private MobShipCrewSystem _crews = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private WGCrewObjectiveSystem _objectives = default!;
    [Dependency] private WGCrewSetupSystem _setup = default!;

    private const string DefaultVessel = "WGDredger";
    private const string BoardProfile = "WGCrewProfileMercenary";
    private const string FightProfileA = "WGCrewProfileTsf";
    private const string FightProfileB = "WGCrewProfilePirate";
    private const string Stock = "stock";
    private const string GroupPrefix = "numobcrew";
    private const string Crate = "CrateGenericSteel";
    private const string CrateContainer = "entity_storage";
    private const int Deckhands = 4;

    private static readonly Vector2 BoardOffset = new(0f, 150f);
    private static readonly Vector2 PlayerOffset = new(60f, 0f);
    private static readonly Vector2 FightOffsetA = new(-200f, 300f);
    private static readonly Vector2 FightOffsetB = new(200f, 300f);

    private static readonly string[] Subcommands = { "board", "fight", "clear" };

    /// <summary>The faction and company a profile's crews fly under in the encounters.</summary>
    private static readonly Dictionary<string, (string Faction, string Company)> Flags = new()
    {
        ["WGCrewProfileTsf"] = ("TSFMC", "TSF"),
        ["WGCrewProfilePdv"] = ("WGPdvNavy", "PDV"),
        ["WGCrewProfilePirate"] = ("PirateNF", "WGAshfallReavers"),
    };

    private static readonly (string Id, int Count)[] Kit =
    {
        ("ClothingOuterHardsuitEVA", 1),
        ("ClothingHeadHelmetEVA", 1),
        ("ClothingMaskBreath", 1),
        ("OxygenTankFilled", 1),
        ("JetpackBlueFilled", 1),
        ("WeaponRifleLecter", 1),
        ("Magazine68x52mmCaseless", 4),
        ("BreachingCharge", 2),
        ("CrowbarRed", 1),
        ("ShipRepairDevice", 1),
        ("MedkitCombatFilled", 1),
        ("WGHackDart", 2),
    };

    public override string Command => "numobcrew";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length == 0 || !Subcommands.Contains(args[0]))
        {
            shell.WriteLine(Help);
            return;
        }

        if (args[0] == "clear")
        {
            Clear(shell);
            return;
        }

        if (shell.Player?.AttachedEntity is not { Valid: true } admin
            || EntityManager.GetComponent<TransformComponent>(admin).MapID is var map && map == MapId.Nullspace)
        {
            shell.WriteError(Loc.GetString("shell-cannot-run-command-from-server"));
            return;
        }

        var vessels = new List<VesselPrototype>();
        var profiles = new List<string>();
        var rule = WGCrewSecurityResponse.Hostile;
        var numob = true;
        foreach (var arg in args.Skip(1))
        {
            if (arg == Stock)
                numob = false;
            else if (Enum.TryParse<WGCrewSecurityResponse>(arg, true, out var parsed))
                rule = parsed;
            else if (_proto.TryIndex<VesselPrototype>(arg, out var vessel) && !vessel.Abstract)
                vessels.Add(vessel);
            else if (_proto.HasIndex<WGCrewProfilePrototype>(arg))
                profiles.Add(arg);
            else
            {
                shell.WriteError(Loc.GetString("cmd-numobcrew-bad-arg", ("arg", arg)));
                return;
            }
        }

        var fallback = _proto.Index<VesselPrototype>(DefaultVessel);
        var origin = _transform.GetWorldPosition(admin);
        if (args[0] == "board")
            Board(shell, admin, map, origin, vessels, profiles, rule, numob, fallback);
        else
            Fight(shell, admin, map, origin, vessels, profiles, numob, fallback);
    }

    /// <summary>A crewed ship holding still ahead, and a ship with a kit crate that the admin is moved onto.</summary>
    private void Board(IConsoleShell shell, EntityUid admin, MapId map, Vector2 origin, List<VesselPrototype> vessels,
        List<string> profiles, WGCrewSecurityResponse rule, bool numob, VesselPrototype fallback)
    {
        var mission = Mission("board", profiles.ElementAtOrDefault(0) ?? BoardProfile);
        mission.BoardingResponse = rule;
        mission.DockingResponse = rule;
        if (SpawnCrewed(shell, admin, map, origin + BoardOffset, vessels.ElementAtOrDefault(0) ?? fallback, mission,
            numob)
            is not { } target)
            return;

        _objectives.SetQueue(target, mission.Group,
            new List<WGCrewObjective> { new() { Kind = WGCrewObjectiveKind.Hold } });

        var own = vessels.ElementAtOrDefault(1) ?? fallback;
        if (!_vessels.TrySpawnVessel(own, map, origin + PlayerOffset, admin, out var ship))
        {
            shell.WriteError(Loc.GetString("cmd-numobcrew-no-ship", ("vessel", own.ID)));
            return;
        }

        EntityManager.EnsureComponent<NumobCrewTestComponent>(ship.Value);
        var spot = new EntityCoordinates(ship.Value,
            EntityManager.GetComponent<MapGridComponent>(ship.Value).LocalAABB.Center);
        var points = EntityManager.EntityQueryEnumerator<SpawnPointComponent, TransformComponent>();
        while (points.MoveNext(out _, out var point, out var xform))
        {
            if (point.SpawnType != SpawnPointType.LateJoin || xform.GridUid != ship.Value)
                continue;

            spot = xform.Coordinates;
            break;
        }

        _transform.SetCoordinates(admin, spot);
        var missing = SpawnKit(spot);
        if (missing.Count > 0)
            shell.WriteLine(Loc.GetString("cmd-numobcrew-kit-missing", ("items", string.Join(", ", missing))));

        shell.WriteLine(Loc.GetString("cmd-numobcrew-board-done",
            ("ship", EntityManager.GetNetEntity(ship.Value)),
            ("target", EntityManager.GetNetEntity(target))));
    }

    /// <summary>Two crewed ships under different flags, each ordered to attack the other.</summary>
    private void Fight(IConsoleShell shell, EntityUid admin, MapId map, Vector2 origin, List<VesselPrototype> vessels,
        List<string> profiles, bool numob, VesselPrototype fallback)
    {
        var missionA = Mission("a", profiles.ElementAtOrDefault(0) ?? FightProfileA);
        var missionB = Mission("b", profiles.ElementAtOrDefault(1) ?? FightProfileB);
        if (SpawnCrewed(shell, admin, map, origin + FightOffsetA, vessels.ElementAtOrDefault(0) ?? fallback, missionA,
            numob)
                is not { } a
            || SpawnCrewed(shell, admin, map, origin + FightOffsetB, vessels.ElementAtOrDefault(1) ?? fallback, missionB,
                numob)
                is not { } b)
            return;

        _objectives.SetQueue(a, missionA.Group, new List<WGCrewObjective>
        {
            new() { Kind = WGCrewObjectiveKind.Attack, Target = EntityManager.GetNetEntity(b) },
        });
        _objectives.SetQueue(b, missionB.Group, new List<WGCrewObjective>
        {
            new() { Kind = WGCrewObjectiveKind.Attack, Target = EntityManager.GetNetEntity(a) },
        });

        shell.WriteLine(Loc.GetString("cmd-numobcrew-fight-done",
            ("a", EntityManager.GetNetEntity(a)),
            ("b", EntityManager.GetNetEntity(b))));
    }

    private static WGCrewMission Mission(string name, string profile)
    {
        var group = $"{GroupPrefix}-{name}";
        var mission = new WGCrewMission { Group = group, Callsign = group, Battlegroup = group, Profile = profile };
        if (Flags.TryGetValue(profile, out var flag))
        {
            mission.Faction = flag.Faction;
            mission.Company = flag.Company;
        }

        return mission;
    }

    /// <summary>Spawns a vessel and its crew, on numob or on the stock crew brain.</summary>
    private EntityUid? SpawnCrewed(IConsoleShell shell, EntityUid admin, MapId map, Vector2 position,
        VesselPrototype vessel,
        WGCrewMission mission, bool numob)
    {
        if (!_vessels.TrySpawnVessel(vessel, map, position, admin, out var grid))
        {
            shell.WriteError(Loc.GetString("cmd-numobcrew-no-ship", ("vessel", vessel.ID)));
            return null;
        }

        EntityManager.EnsureComponent<NumobCrewTestComponent>(grid.Value);
        List<EntityUid> crew;
        _crews.Forced = numob;
        try
        {
            if (!_setup.TrySpawn(grid.Value, _setup.Plan(grid.Value, Deckhands, true), mission, out crew))
                shell.WriteError(Loc.GetString("cmd-numobcrew-crew-short", ("group", mission.Group)));
        }
        finally
        {
            _crews.Forced = null;
        }

        shell.WriteLine(Loc.GetString("cmd-numobcrew-ship",
            ("group", mission.Group),
            ("grid", EntityManager.GetNetEntity(grid.Value)),
            ("count", crew.Count),
            ("brain", numob ? "numob" : Stock)));
        return grid;
    }

    /// <summary>Spawns the boarding kit in a crate. Returns the kit items that have no prototype.</summary>
    private List<string> SpawnKit(EntityCoordinates coordinates)
    {
        var missing = new List<string>();
        var crate = EntityManager.SpawnEntity(Crate, coordinates);
        foreach (var (id, count) in Kit)
        {
            if (!_proto.HasIndex<EntityPrototype>(id))
            {
                missing.Add(id);
                continue;
            }

            for (var i = 0; i < count; i++)
            {
                EntityManager.SpawnInContainerOrDrop(id, crate, CrateContainer);
            }
        }

        return missing;
    }

    /// <summary>Removes the command's crews and ships. A ship with a player aboard stays.</summary>
    private void Clear(IConsoleShell shell)
    {
        var occupied = new HashSet<EntityUid>();
        var players = EntityManager.EntityQueryEnumerator<ActorComponent, TransformComponent>();
        while (players.MoveNext(out _, out _, out var xform))
        {
            if (xform.GridUid is { } on)
                occupied.Add(on);
        }

        var crews = new HashSet<(EntityUid Grid, string Group)>();
        var members = EntityManager.EntityQueryEnumerator<WGCrewComponent, TransformComponent>();
        while (members.MoveNext(out var uid, out var crew, out var xform))
        {
            if (crew.Group.StartsWith(GroupPrefix + "-", StringComparison.Ordinal)
                && _setup.CrewGrid(uid, crew, xform) is { } grid)
                crews.Add((grid, crew.Group));
        }

        var removed = 0;
        foreach (var (grid, group) in crews)
            removed += _setup.ClearCrew(grid, group);

        var ships = 0;
        var kept = 0;
        var marked = EntityManager.EntityQueryEnumerator<NumobCrewTestComponent>();
        while (marked.MoveNext(out var ship, out _))
        {
            if (occupied.Contains(ship))
            {
                kept++;
                continue;
            }

            EntityManager.QueueDeleteEntity(ship);
            ships++;
        }

        shell.WriteLine(Loc.GetString("cmd-numobcrew-cleared", ("crew", removed), ("ships", ships), ("kept", kept)));
    }

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        if (args.Length == 1)
            return CompletionResult.FromHintOptions(Subcommands, Loc.GetString("cmd-numobcrew-hint-sub"));

        if (args[0] == "clear")
            return CompletionResult.Empty;

        var options = new List<CompletionOption> { new(Stock) };
        if (args[0] == "board")
            options.AddRange(Enum.GetNames<WGCrewSecurityResponse>()
                .Select(name => new CompletionOption(name.ToLowerInvariant())));

        options.AddRange(CompletionHelper.PrototypeIDs<WGCrewProfilePrototype>());
        options.AddRange(CompletionHelper.PrototypeIDs<VesselPrototype>());
        return CompletionResult.FromHintOptions(options, Loc.GetString("cmd-numobcrew-hint-arg"));
    }
}
