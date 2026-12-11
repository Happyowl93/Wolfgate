using Content.Server._WG.NpcCrew.Components;
using Content.Server._WG.Numob;
using Content.Shared.NPC.Systems;
using Robust.Shared.Timing;

namespace Content.Server._WG.NpcCrew.Systems;

/// <summary>
/// Crew are numob mobs (the Crew mob family) that keep their own rules of engagement: numob's senses notice and track
/// only the hostiles <see cref="WGCrewWeaponSystem.Assess"/> says to fight, or the one a command sends them after.
/// Each of those goes into numob's memory where it stands, so numob's combat takes it up as soon as the crew's rules
/// do, without numob's own noticing, and hunts the ones only marks, shared hostiles or radio sightings tell of. Their
/// tree stays <c>WGCrewCompound</c>, which fights through numob's combat subtree and takes commands.
/// </summary>
public sealed partial class WGCrewNumobSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private MobCommandSystem _commands = default!;
    [Dependency] private MobSensesSystem _senses = default!;
    [Dependency] private NpcFactionSystem _factions = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private WGCrewAlertSystem _alerts = default!;
    [Dependency] private WGCrewWeaponSystem _weapons = default!;

    private readonly HashSet<EntityUid> _seen = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<WGCrewComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<WGCrewComponent, MobSenseHostilesEvent>(OnSenseHostiles);
    }

    /// <summary>Makes every crewman a numob mob, including a profile body that becomes crew after it spawned.</summary>
    private void OnStartup(Entity<WGCrewComponent> ent, ref ComponentStartup args)
    {
        EnsureComp<NumobComponent>(ent);
    }

    private void OnSenseHostiles(Entity<WGCrewComponent> ent, ref MobSenseHostilesEvent args)
    {
        var hostiles = args.Hostiles;
        _seen.Clear();
        _seen.UnionWith(hostiles);

        // The crew's own sources: marked hostiles, ones the crew shares and radio sightings.
        foreach (var target in _factions.GetHostiles(ent.Owner))
        {
            Add(hostiles, target);
        }

        if (Transform(ent).GridUid is { } grid)
        {
            foreach (var target in _alerts.GetSharedHostiles(grid, ent.Comp.Group))
            {
                Add(hostiles, target);
            }
        }

        foreach (var target in ent.Comp.RadioSightings.Keys)
        {
            Add(hostiles, target);
        }

        var attack = _commands.AttackTarget(ent);
        if (attack is { } ordered)
            Add(hostiles, ordered);

        var uid = ent.Owner;
        hostiles.RemoveAll(target => target != attack && !_weapons.CanEngage(uid, target));
        args.Known.RemoveAll(entry => entry.Uid != attack && !_weapons.CanEngage(uid, entry.Uid));

        if (!TryComp<MobSensesComponent>(uid, out var senses))
            return;

        var now = _timing.CurTime;
        foreach (var target in hostiles)
        {
            _senses.MarkHostile((uid, senses), _transform.GetMapCoordinates(target), null, target, now);
        }
    }

    /// <summary>Adds a hostile the crewman knows of from the crew's own sources, once.</summary>
    private void Add(List<EntityUid> hostiles, EntityUid target)
    {
        if (_seen.Add(target))
            hostiles.Add(target);
    }
}
