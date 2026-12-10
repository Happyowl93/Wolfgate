using Content.Server._WG.NpcCrew.Components;
using Content.Server.NPC.HTN;
using Content.Shared._WG.CCVar;
using Content.Shared.NPC.Components;
using Content.Shared.NPC.Systems;
using Content.Shared.Whitelist;
using Content.Shared.Zombies;
using Robust.Shared.Configuration;
using Robust.Shared.Prototypes;

namespace Content.Server._WG.Numob;

/// <summary>Matches mobs to their family and gives mobs whose family converts them the mob AI.</summary>
public sealed partial class MobFamilySystem : EntitySystem
{
    [Dependency] private IComponentFactory _factory = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private EntityWhitelistSystem _whitelist = default!;
    [Dependency] private NpcFactionSystem _faction = default!;

    private readonly List<EntityUid> _pending = new();
    private readonly List<MobFamilyPrototype> _families = new();
    private readonly Dictionary<string, HashSet<string>> _parents = new();
    private readonly HashSet<(string, string)> _reportedTies = new();
    private readonly HashSet<string> _roots = new();
    private readonly HashSet<string> _numobRoots = new();
    private bool _convert;
    private bool _enabled;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<NpcFactionMemberComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<NpcFactionMemberComponent, EntityZombifiedEvent>(OnZombified);
        SubscribeLocalEvent<PrototypesReloadedEventArgs>(OnPrototypesReloaded);
        Subs.CVar(_cfg, NumobCVars.NumobConvert, value => _convert = value, true);
        Subs.CVar(_cfg, NumobCVars.NumobEnabled, OnEnabledChanged, true);
        Reload();
    }

    /// <summary>Queues the mobs that spawned while numob was off once it is turned on.</summary>
    private void OnEnabledChanged(bool enabled)
    {
        var was = _enabled;
        _enabled = enabled;
        if (was || !enabled)
            return;

        var query = EntityQueryEnumerator<NpcFactionMemberComponent, HTNComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out _, out var xform))
        {
            if (!HasComp<NumobComponent>(uid) && (_convert || HasComp<NumobConvertMapComponent>(xform.MapUid)))
                _pending.Add(uid);
        }
    }

    private void OnPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
        Reload();
    }

    /// <summary>Loads the convert roots and the families by priority, and logs names that do not exist.</summary>
    private void Reload()
    {
        _families.Clear();
        _parents.Clear();
        _reportedTies.Clear();
        _roots.Clear();
        _numobRoots.Clear();
        _numobRoots.Add(NumobSystem.DefaultRoot);

        foreach (var list in _proto.EnumeratePrototypes<MobConvertRootsPrototype>())
        {
            foreach (var root in list.Roots)
            {
                if (_proto.HasIndex<HTNCompoundPrototype>(root))
                    _roots.Add(root);
                else
                    Log.Error($"Mob convert roots {list.ID} names the HTN compound {root}, which does not exist.");
            }
        }

        foreach (var family in _proto.EnumeratePrototypes<MobFamilyPrototype>())
        {
            _families.Add(family);
            if (family.Root is { } root)
                _numobRoots.Add(root);

            foreach (var parent in family.Parents)
            {
                if (!_proto.TryGetMapping(typeof(EntityPrototype), parent, out _))
                    Log.Error($"Mob family {family.ID} names the parent prototype {parent}, which does not exist.");
            }
        }

        _families.Sort((a, b) =>
        {
            var order = b.Priority.CompareTo(a.Priority);
            return order != 0 ? order : string.CompareOrdinal(a.ID, b.ID);
        });
    }

    /// <summary>Whether the HTN root task is one numob sets: the default or a family's.</summary>
    public bool IsNumobRoot(string root)
    {
        return _numobRoots.Contains(root);
    }

    private void OnMapInit(Entity<NpcFactionMemberComponent> ent, ref MapInitEvent args)
    {
        if (_enabled
            && HasComp<HTNComponent>(ent)
            && !HasComp<NumobComponent>(ent)
            && (_convert || HasComp<NumobConvertMapComponent>(Transform(ent).MapUid)))
            _pending.Add(ent);
    }

    /// <summary>Queues a mob that turns zombie for conversion.</summary>
    private void OnZombified(Entity<NpcFactionMemberComponent> ent, ref EntityZombifiedEvent args)
    {
        if (_enabled
            && HasComp<HTNComponent>(ent)
            && !HasComp<NumobComponent>(ent)
            && (_convert || HasComp<NumobConvertMapComponent>(Transform(ent).MapUid)))
            _pending.Add(ent);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_pending.Count == 0)
            return;

        foreach (var uid in _pending)
        {
            if (Deleted(uid)
                || HasComp<NumobComponent>(uid)
                || HasComp<WGCrewComponent>(uid)
                || !TryComp<HTNComponent>(uid, out var htn)
                || Find(uid) is not { Convert: true } family
                || IsExcluded(uid, family))
                continue;

            if (!_roots.Contains(htn.RootTask.Task) && !family.Roots.Contains(htn.RootTask.Task))
            {
                Log.Debug($"{ToPrettyString(uid)} is in mob family {family.ID} but runs {htn.RootTask.Task}, which is not a convert root. Left alone.");
                continue;
            }

            AddComp(uid, _factory.GetComponent<NumobComponent>());
        }

        _pending.Clear();
    }

    /// <summary>The highest-priority family that matches the mob, logging a tie once.</summary>
    public MobFamilyPrototype? Find(EntityUid uid)
    {
        MobFamilyPrototype? best = null;
        foreach (var family in _families)
        {
            if (best != null && family.Priority < best.Priority)
                break;

            if (!Matches(uid, family))
                continue;

            if (best == null)
            {
                best = family;
                continue;
            }

            if (_reportedTies.Add((best.ID, family.ID)))
                Log.Error($"Mob families {best.ID} and {family.ID} both match {ToPrettyString(uid)} at priority {best.Priority}. {best.ID} is used.");
        }

        return best;
    }

    /// <summary>
    /// The highest-priority family that matches a prototype's own factions and parents, and would convert it.
    /// Whitelist families never match, since a whitelist needs a spawned entity.
    /// </summary>
    public MobFamilyPrototype? FindForPrototype(EntityPrototype prototype)
    {
        var factions = prototype.TryGetComponent<NpcFactionMemberComponent>(out var member, _factory)
            ? member.Factions
            : null;

        foreach (var family in _families)
        {
            if (family.Whitelist != null)
                continue;

            if (family.Factions.Count > 0 || family.Parents.Count > 0)
            {
                var inFaction = false;
                if (factions != null)
                {
                    foreach (var faction in family.Factions)
                    {
                        if (factions.Contains(faction))
                        {
                            inFaction = true;
                            break;
                        }
                    }
                }

                if (!inFaction && !HasParent(prototype.ID, family.Parents))
                    continue;
            }

            return family.Convert && !HasParent(prototype.ID, family.Exclude) ? family : null;
        }

        return null;
    }

    /// <summary>Whether the mob fits the family's factions, parents or whitelist, or the family sets none.</summary>
    private bool Matches(EntityUid uid, MobFamilyPrototype family)
    {
        if (family.Factions.Count == 0 && family.Parents.Count == 0 && family.Whitelist == null)
            return true;

        if (_faction.IsMemberOfAny(uid, family.Factions))
            return true;

        if (MetaData(uid).EntityPrototype is { } prototype && HasParent(prototype.ID, family.Parents))
            return true;

        return family.Whitelist != null && _whitelist.IsWhitelistPass(family.Whitelist, uid);
    }

    /// <summary>Whether the mob's prototype is or inherits one the family leaves alone.</summary>
    private bool IsExcluded(EntityUid uid, MobFamilyPrototype family)
    {
        return MetaData(uid).EntityPrototype is { } prototype && HasParent(prototype.ID, family.Exclude);
    }

    /// <summary>Whether the prototype is or inherits any of the listed prototypes.</summary>
    private bool HasParent(string id, List<string> listed)
    {
        if (listed.Count == 0)
            return false;

        var parents = GetParents(id);
        foreach (var parent in listed)
        {
            if (parents.Contains(parent))
                return true;
        }

        return false;
    }

    /// <summary>All parents of an entity prototype, itself included, cached per ID.</summary>
    private HashSet<string> GetParents(string id)
    {
        if (_parents.TryGetValue(id, out var parents))
            return parents;

        parents = new HashSet<string>();
        foreach (var (parent, _) in _proto.EnumerateAllParents<EntityPrototype>(id, true))
        {
            parents.Add(parent);
        }

        _parents[id] = parents;
        return parents;
    }
}
