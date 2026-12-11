using Content.Server._WG.NpcCrew.Components;
using Content.Server._WG.Numob;
using Content.Shared.NPC.Systems;

namespace Content.Server._WG.NpcCrew.Systems;

/// <summary>
/// Crew are numob mobs (the Crew mob family) that keep their own rules of engagement: numob's senses notice and track
/// only the hostiles <see cref="WGCrewWeaponSystem.Assess"/> says to fight, or the one a command sends them after.
/// Their tree stays <c>WGCrewCompound</c>, which fights through numob's combat subtree and takes commands.
/// </summary>
public sealed class WGCrewNumobSystem : EntitySystem
{
    [Dependency] private MobCommandSystem _commands = default!;
    [Dependency] private NpcFactionSystem _factions = default!;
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

        // The crew's own sources: marked hostiles, ones the crew shares and radio sightings. Sensing still needs sight.
        foreach (var target in _factions.GetHostiles(ent.Owner))
        {
            if (_seen.Add(target))
                hostiles.Add(target);
        }

        if (Transform(ent).GridUid is { } grid)
        {
            foreach (var target in _alerts.GetSharedHostiles(grid, ent.Comp.Group))
            {
                if (_seen.Add(target))
                    hostiles.Add(target);
            }
        }

        foreach (var target in ent.Comp.RadioSightings.Keys)
        {
            if (_seen.Add(target))
                hostiles.Add(target);
        }

        var attack = _commands.AttackTarget(ent);
        if (attack is { } ordered && _seen.Add(ordered))
            hostiles.Add(ordered);

        var uid = ent.Owner;
        hostiles.RemoveAll(target => target != attack && !_weapons.CanEngage(uid, target));
        args.Known.RemoveAll(entry => entry.Uid != attack && !_weapons.CanEngage(uid, entry.Uid));
    }
}
