using Content.Server._WG.NpcCrew.Components;
using Content.Server._WG.Numob;
using Content.Shared.NPC.Systems;
using Robust.Shared.Player;

namespace Content.Server._WG.NpcCrew.Systems;

/// <summary>
/// Crew are numob mobs (the Crew mob family) that keep their own rules of engagement. Numob's senses notice, see,
/// track, share and report the hostiles; <see cref="WGCrewWeaponSystem.Assess"/> only judges them, once a pass through
/// numob's <see cref="MobJudgeHostileEvent"/>, into those a crewman may engage, those he keeps track of but only covers
/// (numob's held hostiles) and those he leaves be. The crew's marked hostiles add to the pass. His skill is a numob trait (<see cref="WGCrewSkills.Profile.Trait"/>) and his kit sets numob's values as
/// the traits go on; a spawner that changes either calls <see cref="NumobSystem.ReapplyTraits"/>.
/// What his crewmates saw reaches him through numob's squad memory and radio reports; anything else that names a
/// hostile tells his senses through <see cref="MobSensesSystem.Report"/>. A crewman's allies are those his own weapons
/// spare (<see cref="WGCrewFriendlyFireSystem.IsCrewAlly"/>). His numob group (<see cref="MobGroupKey"/>) is his crew
/// on his post's grid. Their tree stays <c>WGCrewCompound</c>, which fights through numob's combat subtree and takes
/// commands.
/// </summary>
public sealed partial class WGCrewNumobSystem : EntitySystem
{
    [Dependency] private NpcFactionSystem _factions = default!;
    [Dependency] private WGCrewFriendlyFireSystem _friendlyFire = default!;
    [Dependency] private WGCrewSystem _crew = default!;
    [Dependency] private WGCrewWeaponSystem _weapons = default!;

    private EntityQuery<WGCrewComponent> _crewQuery;

    /// <summary>Scratch for one handler call: every hostile the pass offered so far.</summary>
    private readonly HashSet<EntityUid> _seen = new();

    public override void Initialize()
    {
        base.Initialize();
        _crewQuery = GetEntityQuery<WGCrewComponent>();
        SubscribeLocalEvent<WGCrewComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<WGCrewComponent, MobSenseHostilesEvent>(OnSenseHostiles);
        SubscribeLocalEvent<WGCrewComponent, MobAllyCheckEvent>(OnAllyCheck);
        SubscribeLocalEvent<WGCrewComponent, MobGroupKeyEvent>(OnGroupKey);
        SubscribeLocalEvent<WGCrewComponent, MobCollectTraitsEvent>(OnCollectTraits);
        SubscribeLocalEvent<WGCrewComponent, MobTraitsAppliedEvent>(OnTraitsApplied);
        SubscribeLocalEvent<MobJudgeHostileEvent>(OnJudgeHostile);
    }

    /// <summary>
    /// The crewman's effective skill is one of numob's tuning traits; one who never fights also panics at an alarm
    /// (<see cref="WGCrewSystem.ShelterTrait"/>).
    /// </summary>
    private void OnCollectTraits(Entity<WGCrewComponent> ent, ref MobCollectTraitsEvent args)
    {
        args.Traits.Add(WGCrewSkills.Of(ent.Comp).Trait);
        if (_crew.GetEngagement(ent) == MobEngagement.Never)
        {
            args.Traits.Add(WGCrewSystem.ShelterTrait);
            args.Traits.Add("WGCrewShelter");
        }
    }

    /// <summary>
    /// Ammunition that never runs out (<see cref="WGCrewComponent.InfiniteAmmo"/>) is his kit, not a trait. His post is
    /// his leash home again, as new traits may have replaced the leash.
    /// </summary>
    private void OnTraitsApplied(Entity<WGCrewComponent> ent, ref MobTraitsAppliedEvent args)
    {
        if (TryComp<MobInventoryComponent>(ent, out var inventory))
            inventory.Bottomless = ent.Comp.InfiniteAmmo;
        _crew.SyncHome(ent, ent.Comp);
    }

    /// <summary>Prefix that keeps a crew's group name apart from the faction names other mobs group by.</summary>
    public const string GroupPrefix = "crew:";

    /// <summary>A crewman's numob group is his crew, on his post's grid when he has a post.</summary>
    private void OnGroupKey(Entity<WGCrewComponent> ent, ref MobGroupKeyEvent args)
    {
        if (string.IsNullOrEmpty(ent.Comp.Group))
            return;

        args.Name = GroupPrefix + ent.Comp.Group;
        if (ent.Comp.Post is { } post)
            args.Grid = post.EntityId;
    }

    /// <summary>
    /// Makes every crewman a numob mob whose hostiles go through the rules (<see cref="MobRulesComponent"/>), including
    /// a profile body that becomes crew after it spawned.
    /// </summary>
    private void OnStartup(Entity<WGCrewComponent> ent, ref ComponentStartup args)
    {
        EnsureComp<NumobComponent>(ent);
        EnsureComp<MobRulesComponent>(ent);
    }

    /// <summary>A crewman run by the AI counts as allies exactly those his own weapons would spare.</summary>
    private void OnAllyCheck(Entity<WGCrewComponent> ent, ref MobAllyCheckEvent args)
    {
        if (!HasComp<ActorComponent>(ent))
            args.Ally = _friendlyFire.IsCrewAlly(ent, args.Other);
    }

    /// <summary>
    /// Adds his marked hostiles to the pass, wherever they are. An attack command's target is among them: numob's
    /// command claims it hostile under <see cref="MobCommandSystem.CommandAggro"/>.
    /// </summary>
    private void OnSenseHostiles(Entity<WGCrewComponent> ent, ref MobSenseHostilesEvent args)
    {
        var hostiles = args.Hostiles;
        _seen.Clear();
        _seen.UnionWith(hostiles);

        foreach (var target in _factions.GetHostiles(ent.Owner))
        {
            if (_seen.Add(target))
                hostiles.Add(target);
        }
    }

    /// <summary>The crew's rules of engagement: engaged, braced for (held) or left be.</summary>
    private void OnJudgeHostile(ref MobJudgeHostileEvent args)
    {
        if (!_crewQuery.HasComp(args.Mob))
            return;

        args.Rule(_weapons.Assess(args.Mob, args.Target) switch
        {
            WGCrewEngage.Engage => MobVerdict.Engage,
            WGCrewEngage.Brace => MobVerdict.Hold,
            _ => MobVerdict.Ignore,
        });
    }
}
