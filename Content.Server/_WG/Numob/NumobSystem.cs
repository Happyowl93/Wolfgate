using Content.Server._WG.Numob.HTN;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Pathfinding;
using Content.Server.Shuttles.Systems;
using Content.Shared._WG.CCVar;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.Zombies;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Explosion.Components;
using Content.Shared.Interaction;
using Content.Shared.Physics;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Wieldable.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Content.Server.NPC;
using Content.Shared.NPC;
using Robust.Shared.Timing;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.Markdown.Value;

namespace Content.Server._WG.Numob;

/// <summary>Takes mobs onto numob as they spawn, applies mob traits and holds helpers for guns, reach and the leash.</summary>
public sealed partial class NumobSystem : EntitySystem
{
    [Dependency] private IComponentFactory _factory = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private ISerializationManager _serialization = default!;
    [Dependency] private DockingSystem _docking = default!;
    [Dependency] private HTNSystem _htn = default!;
    [Dependency] private ItemSlotsSystem _itemSlots = default!;
    [Dependency] private MobAggroSystem _aggro = default!;
    [Dependency] private MobFamilySystem _family = default!;
    [Dependency] private MobInventorySystem _inventory = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private MobSensesSystem _senses = default!;
    [Dependency] private MobWarySystem _wary = default!;
    [Dependency] private SharedGunSystem _gun = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    /// <summary>The HTN root task a mob runs when neither it nor its family names one.</summary>
    public static readonly ProtoId<HTNCompoundPrototype> DefaultRoot = "WGNumobCompound";

    private const string VisionKey = "VisionRadius";
    private const string AggroVisionKey = "AggroVisionRadius";
    private const int MaxHolderDepth = 3;

    private readonly Dictionary<string, TraitPlan> _plans = new();
    private readonly List<ProtoId<MobTraitPrototype>> _collected = new();

    /// <summary>Whether numob takes the mobs that spawn now, from its cvar.</summary>
    public bool Enabled { get; private set; }

    private const float IdleReplan = 0.1f;

    /// <summary>How far past its melee range a swing may plan (<see cref="NumobBlackboard.MeleeSwingRange"/>).</summary>
    private const float MeleeSwingMargin = 0.1f;

    /// <summary>Most rethinks replanned in one tick; the rest carry over to the next.</summary>
    private const int MaxRethinks = 8;

    /// <summary>A rethink whose sense pass hasn't come by then replans anyway.</summary>
    private static readonly TimeSpan RethinkWait = TimeSpan.FromSeconds(0.5);

    private readonly Dictionary<(EntityUid Owner, EntityUid Target), bool> _clearShots = new();
    private GameTick _clearShotsTick;
    private const double CloseSpread = 20;
    private const double LongSpread = 8;

    private readonly Dictionary<(string Gun, string Round), MobGunClass> _gunClasses = new();
    private readonly List<EntityUid> _died = new();

    /// <summary>The most grids a reach check walks through docks, so a long chain of docked ships stays cheap.</summary>
    private const int MaxReachGrids = 8;

    private readonly Queue<EntityUid> _reachQueue = new();
    private readonly HashSet<EntityUid> _reached = new();

    /// <summary>How many living mobs run numob.</summary>
    public int Count { get; private set; }

    /// <summary>
    /// Whether any numob work is needed: at least one living mob runs it, with the cvar on or in a family that
    /// always does. Only active mobs carry the trait components the other numob systems act on.
    /// </summary>
    public bool Running => Count > 0;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<NumobComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<NumobComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<NumobComponent, MobStateChangedEvent>(OnMobStateChanged);
        SubscribeLocalEvent<NumobComponent, EntityZombifiedEvent>(OnZombified);
        SubscribeLocalEvent<PrototypesReloadedEventArgs>(OnPrototypesReloaded);

        // Read as each mob spawns: switching it leaves the mobs already spawned as they are.
        Subs.CVar(_cfg, NumobCVars.NumobEnabled, enabled => Enabled = enabled, true);

        // Rethinks from this tick's sense passes replan before the NPCs plan.
        UpdatesAfter.Add(typeof(MobSensesSystem));
        UpdatesBefore.Add(typeof(Content.Server.NPC.Systems.NPCSystem));
    }

    /// <summary>A mob that loses Numob drops its traits and goes back to its prototype's root task.</summary>
    private void OnShutdown(Entity<NumobComponent> ent, ref ComponentShutdown args)
    {
        SetLive(ent, false);
        if (TerminatingOrDeleted(ent))
            return;

        if (TryComp<HTNComponent>(ent, out var htn))
        {
            htn.Blackboard.Remove<bool>(PathfindingSystem.WgAvoidHazardsKey);
            RestoreVision(ent, htn);
            RestoreDoorUse(ent, htn);
            if (ent.Comp.ActiveRoot != null
                && MetaData(ent).EntityPrototype is { } prototype
                && prototype.TryGetComponent<HTNComponent>(out var original, _factory))
                SetRoot((ent, htn), original.RootTask.Task);
        }

        ent.Comp.ActiveRoot = null;
        RemoveTraits(ent);
    }

    private void OnPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
        _plans.Clear();
        _gunClasses.Clear();

        if (args.WasModified<MobFamilyPrototype>())
            Reroot();
    }

    /// <summary>Moves live mobs onto their family's root after the family was changed, such as by an upload.</summary>
    private void Reroot()
    {
        var query = EntityQueryEnumerator<NumobComponent, HTNComponent>();
        while (query.MoveNext(out var uid, out var numob, out var htn))
        {
            // A dead mob has no family until it rises, and takes its root then.
            if (numob.ActiveRoot is not { } active || !numob.TraitsApplied)
                continue;

            var root = ResolveRoot(numob);
            if (root == active)
                continue;

            numob.ActiveRoot = root;
            SetRoot((uid, htn), root);
        }
    }

    /// <summary>The root the mob should run: its own, else its family's, else the default.</summary>
    private ProtoId<HTNCompoundPrototype> ResolveRoot(NumobComponent numob)
    {
        return numob.Root
            ?? (_proto.TryIndex(numob.ActiveFamily, out var family) ? family.Root : null)
            ?? DefaultRoot;
    }

    /// <summary>The family the mob's Numob names, else the highest-priority one that matches it.</summary>
    private MobFamilyPrototype? FindFamily(Entity<NumobComponent> ent)
    {
        return ent.Comp.Family != null && _proto.TryIndex(ent.Comp.Family, out var family)
            ? family
            : _family.Find(ent);
    }

    private void OnMapInit(Entity<NumobComponent> ent, ref MapInitEvent args)
    {
        if (ShouldRun(ent))
            Activate(ent);
    }

    /// <summary>Whether numob takes the mob now: with the cvar on, or always for a family that needs it.</summary>
    private bool ShouldRun(Entity<NumobComponent> ent)
    {
        return Enabled || FindFamily(ent)?.Always == true;
    }

    private void OnMobStateChanged(Entity<NumobComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState == MobState.Dead)
        {
            // A nested change, such as zombifying on death, can make the mob alive again before this handler runs.
            if (!_mobState.IsDead(ent))
                return;

            SetLive(ent, false);
            _died.Add(ent);
        }
        // Numob took the mob as it spawned, so it runs it again on rising whatever the cvar says now.
        else if (args.OldMobState == MobState.Dead && ent.Comp.ActiveRoot != null)
        {
            _died.Remove(ent);
            Activate(ent);
        }
    }

    /// <summary>A zombie drops a family or traits named on its Numob for the family its new faction matches.</summary>
    private void OnZombified(Entity<NumobComponent> ent, ref EntityZombifiedEvent args)
    {
        Reresolve(ent, true);
    }

    /// <summary>
    /// Picks the mob's family again after its factions changed. A mob numob runs swaps to the new family's traits and
    /// root; one it doesn't run is taken if numob would take it as it spawned. With <paramref name="unpin"/>, a
    /// family and traits named on its Numob give way to the matching family, as for a zombie.
    /// </summary>
    public void Reresolve(Entity<NumobComponent> ent, bool unpin = false)
    {
        if (unpin && _family.Find(ent)?.ID != ent.Comp.ActiveFamily?.Id)
        {
            ent.Comp.Family = null;
            ent.Comp.Traits.Clear();
        }

        if (ent.Comp.ActiveRoot == null)
        {
            if (ShouldRun(ent))
                Activate(ent);

            return;
        }

        // A dead mob has no traits on; it takes the new family's as it rises.
        if (ent.Comp.TraitsApplied && FindFamily(ent)?.ID != ent.Comp.ActiveFamily?.Id)
            RemoveTraits(ent);

        // Puts the root back too, which zombifying swaps for its own.
        Activate(ent);
    }

    private void SetLive(Entity<NumobComponent> ent, bool live)
    {
        if (ent.Comp.Live == live)
            return;

        ent.Comp.Live = live;
        Count += live ? 1 : -1;
    }

    /// <summary>Removes components the traits added, except inventory, and restores the ones they replaced.</summary>
    private void RemoveTraits(Entity<NumobComponent> ent)
    {
        if (!ent.Comp.TraitsApplied)
            return;

        _wary.Reset(ent.Owner);
        _aggro.ReleaseAll(ent.Owner, MobSensesSystem.AlertAggro);

        // Works from what was recorded when the traits went on, which a prototype reload since can't change.
        var inventory = _factory.GetComponentName(typeof(MobInventoryComponent));
        foreach (var name in ent.Comp.AddedComponents)
        {
            if (name != inventory && _factory.TryGetRegistration(name, out var registration))
                RemComp(ent, registration.Type);
        }

        // A mob that changes family must not keep its old family's values on its own components.
        if (MetaData(ent).EntityPrototype is { } prototype && ent.Comp.ReplacedComponents.Count > 0)
        {
            var original = new ComponentRegistry();
            foreach (var name in ent.Comp.ReplacedComponents)
            {
                if (prototype.Components.TryGetValue(name, out var entry))
                    original[name] = entry;
            }

            EntityManager.AddComponents(ent, original);
        }

        if (TryComp<HTNComponent>(ent, out var htn))
        {
            RestoreVision(ent, htn);
            RestoreDoorUse(ent, htn);
        }

        ent.Comp.AddedComponents.Clear();
        ent.Comp.ReplacedComponents.Clear();
        ent.Comp.ActiveFamily = null;
        ent.Comp.ActiveTraits.Clear();
        ent.Comp.TraitsApplied = false;
    }

    /// <summary>
    /// Applies traits, sets the leash home and switches the mob's HTN root and vision to numob's. The first time it
    /// also rearms a kit mob.
    /// </summary>
    private void Activate(Entity<NumobComponent> ent)
    {
        if (_mobState.IsDead(ent))
            return;

        if (!ent.Comp.TraitsApplied)
            ApplyTraits(ent);

        if (TryComp<MobLeashComponent>(ent, out var leash))
            TrySetHome(ent, leash);

        // Traits go on without an HTN, but only a mob with one runs numob.
        if (!TryComp<HTNComponent>(ent, out var htn))
            return;

        htn.Blackboard.SetValue(PathfindingSystem.WgAvoidHazardsKey, true);
        htn.Blackboard.SetValue(NumobBlackboard.MeleeSwingRange,
            htn.Blackboard.GetValueOrDefault<float>("MeleeRange", EntityManager) + MeleeSwingMargin);

        if (ent.Comp.ActiveRoot == null && TryComp<MobInventoryComponent>(ent, out var inventory))
            _inventory.Rearm((ent, inventory));

        SyncVision(ent, htn);

        var root = ResolveRoot(ent.Comp);
        ent.Comp.ActiveRoot = root;
        if (htn.RootTask.Task != root)
            SetRoot((ent, htn), root);

        SetLive(ent, true);
    }

    /// <summary>Swaps the HTN root task, dropping any current plan.</summary>
    private void SetRoot(Entity<HTNComponent> ent, string root)
    {
        var wasEnabled = ent.Comp.Enabled;
        if (ent.Comp.Plan != null || ent.Comp.Planning)
            _htn.SetHTNEnabled(ent, false);

        ent.Comp.RootTask = new HTNCompoundTask { Task = root };
        _htn.SetHTNEnabled(ent, wasEnabled);
    }

    /// <summary>Picks the mob's family, adds or overrides its trait components and applies difficulty.</summary>
    private void ApplyTraits(Entity<NumobComponent> ent)
    {
        ent.Comp.TraitsApplied = true;

        var family = FindFamily(ent);
        ent.Comp.ActiveFamily = family?.ID;

        var prototype = MetaData(ent).EntityPrototype;
        var plan = GetPlan(family, CollectTraits(ent), prototype);
        ent.Comp.ActiveTraits.Clear();
        ent.Comp.ActiveTraits.AddRange(plan.Traits);

        // Only components the mob lacks now are added, and only those are removed again with the traits.
        ent.Comp.AddedComponents.Clear();
        foreach (var name in plan.Add.Keys)
        {
            if (!HasComp(ent, _factory.GetRegistration(name).Type))
                ent.Comp.AddedComponents.Add(name);
        }

        ent.Comp.ReplacedComponents.Clear();
        ent.Comp.ReplacedComponents.AddRange(plan.Replace.Keys);

        EntityManager.AddComponents(ent, plan.Add, false);
        EntityManager.AddComponents(ent, plan.Replace);
        ResetScaled(ent, plan, prototype);
        ApplyDifficulty(ent);

        if (TryComp<HTNComponent>(ent, out var htn))
            SyncDoorUse(ent, htn);

        var applied = new MobTraitsAppliedEvent();
        RaiseLocalEvent(ent, ref applied);
    }

    /// <summary>
    /// Plans the mob's traits again, for a module whose <see cref="MobCollectTraitsEvent"/> answer changed, such as a
    /// crewman given a new skill, and raises <see cref="MobTraitsAppliedEvent"/> again. New traits that keep the same
    /// components, such as a tuning swapped for another, put their values on the components in place, which keep what
    /// they hold, such as known hostiles; any other change takes the old traits off and puts the new on. Difficulty is
    /// scaled afresh either way. A dead mob, or one numob doesn't run yet, plans its traits as it activates.
    /// </summary>
    public void ReapplyTraits(EntityUid uid)
    {
        if (!TryComp<NumobComponent>(uid, out var numob) || !numob.TraitsApplied)
            return;

        Entity<NumobComponent> ent = (uid, numob);
        var family = FindFamily(ent);
        if (family?.ID != numob.ActiveFamily?.Id)
        {
            Reresolve(ent);
            return;
        }

        var prototype = MetaData(uid).EntityPrototype;
        var plan = GetPlan(family, CollectTraits(ent), prototype);
        if (SameTraits(plan.Traits, numob.ActiveTraits))
        {
            var applied = new MobTraitsAppliedEvent();
            RaiseLocalEvent(uid, ref applied);
            return;
        }

        if (TryRetune(ent, plan, prototype))
            return;

        RemoveTraits(ent);
        ApplyTraits(ent);
    }

    /// <summary>
    /// Puts a plan's values on the trait components already on the mob, when it adds and replaces the same components as
    /// the traits on it, then scales difficulty afresh. False, changing nothing, when it doesn't.
    /// </summary>
    private bool TryRetune(Entity<NumobComponent> ent, TraitPlan plan, EntityPrototype? prototype)
    {
        var added = ent.Comp.AddedComponents;
        var replaced = ent.Comp.ReplacedComponents;
        if (replaced.Count != plan.Replace.Count)
            return false;

        foreach (var name in replaced)
        {
            if (!plan.Replace.ContainsKey(name))
                return false;
        }

        foreach (var name in added)
        {
            if (!plan.Add.ContainsKey(name))
                return false;
        }

        // A component the plan adds that the mob lacks needs the full apply.
        foreach (var name in plan.Add.Keys)
        {
            if (!added.Contains(name) && !HasComp(ent, _factory.GetRegistration(name).Type))
                return false;
        }

        // As when the traits went on, a component the mob had from elsewhere keeps its values, and so does its
        // inventory, which the traits never take off again.
        var inventory = _factory.GetComponentName(typeof(MobInventoryComponent));
        foreach (var name in added)
        {
            if (name != inventory)
                CopyOnto(ent, name, plan.Add[name]);
        }

        foreach (var (name, entry) in plan.Replace)
        {
            CopyOnto(ent, name, entry);
        }

        ent.Comp.ActiveTraits.Clear();
        ent.Comp.ActiveTraits.AddRange(plan.Traits);
        ResetScaled(ent, plan, prototype);
        ApplyDifficulty(ent);

        if (TryComp<HTNComponent>(ent, out var htn))
        {
            SyncVision(ent, htn);
            SyncDoorUse(ent, htn);
        }

        var applied = new MobTraitsAppliedEvent();
        RaiseLocalEvent(ent, ref applied);
        return true;
    }

    /// <summary>
    /// Sets the HTN vision ranges to the mob's <see cref="MobSensesComponent.VisionRange"/>, keeping the blackboard's own
    /// the first time, or puts its own back when the range is gone.
    /// </summary>
    private void SyncVision(Entity<NumobComponent> ent, HTNComponent htn)
    {
        if (!TryComp<MobSensesComponent>(ent, out var senses) || senses.VisionRange <= 0f)
        {
            RestoreVision(ent, htn);
            return;
        }

        if (!ent.Comp.VisionSet)
        {
            ent.Comp.VisionSet = true;
            ent.Comp.OriginalVision = htn.Blackboard.ContainsKey(VisionKey) ? htn.Blackboard.GetValue<float>(VisionKey) : null;
            ent.Comp.OriginalAggroVision = htn.Blackboard.ContainsKey(AggroVisionKey)
                ? htn.Blackboard.GetValue<float>(AggroVisionKey)
                : null;
        }

        htn.Blackboard.SetValue(VisionKey, senses.VisionRange);
        htn.Blackboard.SetValue(AggroVisionKey, senses.VisionRange);
    }

    /// <summary>Puts back the vision ranges numob replaced.</summary>
    private static void RestoreVision(Entity<NumobComponent> ent, HTNComponent htn)
    {
        if (!ent.Comp.VisionSet)
            return;

        ent.Comp.VisionSet = false;
        RestoreValue(htn, VisionKey, ent.Comp.OriginalVision);
        RestoreValue(htn, AggroVisionKey, ent.Comp.OriginalAggroVision);
    }

    /// <summary>Lets the pathfinder open doors while the mob has <see cref="MobDoorUseComponent"/>, else puts back its own.</summary>
    private void SyncDoorUse(Entity<NumobComponent> ent, HTNComponent htn)
    {
        if (!HasComp<MobDoorUseComponent>(ent))
        {
            RestoreDoorUse(ent, htn);
            return;
        }

        if (!ent.Comp.NavInteractSet)
        {
            ent.Comp.NavInteractSet = true;
            ent.Comp.OriginalNavInteract = htn.Blackboard.ContainsKey(NPCBlackboard.NavInteract)
                ? htn.Blackboard.GetValue<bool>(NPCBlackboard.NavInteract)
                : null;
        }

        htn.Blackboard.SetValue(NPCBlackboard.NavInteract, true);
    }

    /// <summary>Puts back the NavInteract numob replaced: the prototype's own, or none.</summary>
    private static void RestoreDoorUse(Entity<NumobComponent> ent, HTNComponent htn)
    {
        if (!ent.Comp.NavInteractSet)
            return;

        ent.Comp.NavInteractSet = false;
        if (ent.Comp.OriginalNavInteract is { } original)
            htn.Blackboard.SetValue(NPCBlackboard.NavInteract, original);
        else
            htn.Blackboard.Remove<bool>(NPCBlackboard.NavInteract);
    }

    private static void RestoreValue(HTNComponent htn, string key, float? original)
    {
        if (original is { } value)
            htn.Blackboard.SetValue(key, value);
        else
            htn.Blackboard.Remove<float>(key);
    }

    /// <summary>Copies a registry entry's data fields onto the mob's component of that name, keeping its runtime state.</summary>
    private void CopyOnto(EntityUid uid, string name, EntityPrototype.ComponentRegistryEntry entry)
    {
        if (!EntityManager.TryGetComponent(uid, _factory.GetRegistration(name).Type, out var existing))
            return;

        object? target = existing;
        _serialization.CopyTo(entry.Component, ref target, notNullableOverride: true);
    }

    private static bool SameTraits(List<ProtoId<MobTraitPrototype>> a, List<ProtoId<MobTraitPrototype>> b)
    {
        if (a.Count != b.Count)
            return false;

        for (var i = 0; i < a.Count; i++)
        {
            if (a[i] != b[i])
                return false;
        }

        return true;
    }

    /// <summary>
    /// The mob's own traits: those modules add for it (<see cref="MobCollectTraitsEvent"/>), then those named on its
    /// Numob. Scratch, valid until the next call.
    /// </summary>
    private List<ProtoId<MobTraitPrototype>> CollectTraits(Entity<NumobComponent> ent)
    {
        _collected.Clear();
        var ev = new MobCollectTraitsEvent(_collected);
        RaiseLocalEvent(ent, ref ev);
        _collected.AddRange(ent.Comp.Traits);
        return _collected;
    }

    /// <summary>Merges the family's and the mob's traits into components to add and replace, cached.</summary>
    private TraitPlan GetPlan(MobFamilyPrototype? family, List<ProtoId<MobTraitPrototype>> own, EntityPrototype? prototype)
    {
        var key = $"{family?.ID}|{string.Join(',', own)}|{prototype?.ID}";
        if (_plans.TryGetValue(key, out var plan))
            return plan;

        plan = new TraitPlan();

        MobTraitPrototype? body = null;
        MobTraitPrototype? doctrine = null;
        var abilities = new List<MobTraitPrototype>();
        var tunings = new List<MobTraitPrototype>();

        void Sort(List<ProtoId<MobTraitPrototype>> ids)
        {
            foreach (var id in ids)
            {
                if (!_proto.TryIndex(id, out var trait))
                    continue;

                switch (trait.Layer)
                {
                    case MobTraitLayer.Body:
                        body = trait;
                        break;
                    case MobTraitLayer.Doctrine:
                        doctrine = trait;
                        break;
                    case MobTraitLayer.Ability:
                        if (!abilities.Contains(trait))
                            abilities.Add(trait);
                        break;
                    case MobTraitLayer.Tuning:
                        tunings.Remove(trait);
                        tunings.Add(trait);
                        break;
                }
            }
        }

        if (family != null)
            Sort(family.Traits);

        Sort(own);

        var merged = new Dictionary<string, MappingDataNode>();
        var existingData = prototype == null ? null : _proto.GetPrototypeData(prototype);

        void Merge(MobTraitPrototype trait, bool tuning)
        {
            plan.Traits.Add(trait.ID);
            foreach (var (name, mapping) in TraitData(trait))
            {
                if (merged.TryGetValue(name, out var below))
                    merged[name] = Compose(name, below, mapping);
                else if (!tuning || existingData != null && existingData.ContainsKey(name))
                    merged[name] = mapping;
            }
        }

        // Layers merge in order body, doctrine, abilities, tunings. A tuning only touches components the mob
        // already has or an earlier layer adds.
        if (body != null)
            Merge(body, false);

        if (doctrine != null)
            Merge(doctrine, false);

        foreach (var trait in abilities)
        {
            Merge(trait, false);
        }

        foreach (var trait in tunings)
        {
            Merge(trait, true);
        }

        foreach (var (name, mapping) in merged)
        {
            if (existingData == null || !existingData.TryGetValue(name, out var existing))
            {
                plan.Add[name] = Build(name, mapping);
                continue;
            }

            var composed = Compose(name, mapping, existing);
            if (composed.Count > existing.Count)
                plan.Replace[name] = Build(name, composed);
        }

        _plans[key] = plan;
        return plan;
    }

    /// <summary>The YAML of each component a trait lists, by component name.</summary>
    private Dictionary<string, MappingDataNode> TraitData(MobTraitPrototype trait)
    {
        var data = new Dictionary<string, MappingDataNode>();
        if (!_proto.TryGetMapping(typeof(MobTraitPrototype), trait.ID, out var mapping)
            || !mapping.TryGet<SequenceDataNode>("components", out var components))
            return data;

        foreach (var component in components)
        {
            if (component is not MappingDataNode node || !node.TryGet<ValueDataNode>("type", out var type))
                continue;

            var copy = node.Copy();
            copy.Remove("type");
            data[type.Value] = copy;
        }

        return data;
    }

    private MappingDataNode Compose(string name, MappingDataNode below, MappingDataNode above)
    {
        return (MappingDataNode) _serialization.PushComposition(_factory.GetRegistration(name).Type, below, above);
    }

    private EntityPrototype.ComponentRegistryEntry Build(string name, MappingDataNode mapping)
    {
        var component = (IComponent) _serialization.Read(_factory.GetRegistration(name).Type, mapping, notNullableOverride: true)!;
        return new EntityPrototype.ComponentRegistryEntry(component);
    }

    /// <summary>Removes traits from dead mobs, replans on sense changes and hurries idle alerted mobs.</summary>
    public override void Update(float frameTime)
    {
        foreach (var uid in _died)
        {
            if (TryComp<NumobComponent>(uid, out var ai) && _mobState.IsDead(uid))
                RemoveTraits((uid, ai));
        }

        _died.Clear();

        if (!Running)
            return;

        var now = _timing.CurTime;
        var rethinks = 0;
        var query = EntityQueryEnumerator<MobSensesComponent, HTNComponent, ActiveNPCComponent>();
        while (query.MoveNext(out var uid, out var senses, out var htn, out _))
        {
            if (senses.Rethink)
            {
                // The replan plans on fresh senses: it waits for the staggered pass MobSensesSystem.Rethink brought
                // forward, unless the mob senses no passes or the pass is overdue.
                var fresh = senses.LastSense >= senses.RethinkAt
                    || now - senses.RethinkAt >= RethinkWait
                    || !TryComp<NumobComponent>(uid, out var ai)
                    || !ai.Live;
                if (!fresh || rethinks >= MaxRethinks)
                    continue;

                rethinks++;
                MobSensesSystem.MarkPlanned(senses);
                _htn.Replan(htn);
            }
            else if (htn.Plan == null && htn.PlanningJob == null && (senses.Hostile != null || now < senses.AlertUntil))
            {
                htn.PlanAccumulator = MathF.Min(htn.PlanAccumulator, IdleReplan);
            }
        }
    }

    /// <summary>The names of the components a family's traits put on every member.</summary>
    public HashSet<string> TraitComponents(MobFamilyPrototype family)
    {
        var plan = GetPlan(family, new List<ProtoId<MobTraitPrototype>>(), null);
        var names = new HashSet<string>(plan.Add.Keys);
        names.UnionWith(plan.Replace.Keys);
        return names;
    }

    /// <summary>The merged traits and the components they add to or replace on a mob.</summary>
    private sealed class TraitPlan
    {
        public readonly List<ProtoId<MobTraitPrototype>> Traits = new();
        public readonly ComponentRegistry Add = new();
        public readonly ComponentRegistry Replace = new();
    }

    private static readonly string[] DecisionNames = Enum.GetNames<MobDecisionKind>();

    /// <summary>Records one of numob's own decisions in the mob's log and counts it.</summary>
    public void Log(EntityUid uid, MobDecisionKind kind, MapCoordinates? position = null, float score = 0f)
    {
        Log(uid, DecisionNames[(int) kind], position, score);
    }

    /// <summary>Records a decision another module names in the mob's log and counts it.</summary>
    public void Log(EntityUid uid, string kind, MapCoordinates? position = null, float score = 0f)
    {
        if (!TryComp<NumobComponent>(uid, out var ai))
            return;

        ai.Log[ai.LogNext] = new MobDecision(_timing.CurTime, kind, position?.Position ?? default, score);
        ai.LogNext = (ai.LogNext + 1) % ai.Log.Length;
        ai.Counts[kind] = ai.Counts.GetValueOrDefault(kind) + 1;
    }

    /// <summary>Whether the mob has a gun to fire.</summary>
    public bool HasGun(EntityUid uid)
    {
        return _gun.TryGetGun(uid, out _);
    }

    /// <summary>
    /// Whether nothing solid lies between the mob and the target, the line the NPC gun check uses. Cached per pair for
    /// the tick, as several preconditions and operators ask it of the same pair.
    /// </summary>
    public bool HasClearShot(EntityUid uid, EntityUid target)
    {
        if (!Exists(target))
            return false;

        var tick = _timing.CurTick;
        if (tick != _clearShotsTick)
        {
            _clearShots.Clear();
            _clearShotsTick = tick;
        }

        if (_clearShots.TryGetValue((uid, target), out var clear))
            return clear;

        var distance = (_transform.GetWorldPosition(target) - _transform.GetWorldPosition(uid)).Length();
        clear = _interaction.InRangeUnobstructed(uid, target, distance + 0.1f,
            CollisionGroup.Impassable | CollisionGroup.InteractImpassable);
        _clearShots[(uid, target)] = clear;
        return clear;
    }

    /// <summary>True while a visible hostile is within the stand distance and the mob's gun has rounds.</summary>
    public bool StandsAndFires(EntityUid uid)
    {
        return TryComp<MobKeepDistanceComponent>(uid, out var keep)
            && keep.StandDistance > 0f
            && _senses.Sense(uid) is { Hostile: not null, HostileVisible: true } senses
            && senses.HostileDistance <= keep.StandDistance
            && HasGun(uid)
            && !HasEmptyGun(uid);
    }

    /// <summary>Sorts a gun by the range it is meant for, from its spread, wielding and the round it fires.</summary>
    public MobGunClass GetGunClass(EntityUid gun)
    {
        if (!TryComp<GunComponent>(gun, out var comp))
            return MobGunClass.None;

        // Cached per gun and round, since the class depends on what is loaded. A gun with no round isn't cached.
        var round = TryGetRound(gun);
        var id = MetaData(gun).EntityPrototype?.ID;
        (string, string)? key = id != null && round is { } loaded ? (id, loaded.Id) : null;
        if (key is { } cachedKey && _gunClasses.TryGetValue(cachedKey, out var cached))
            return cached;

        var result = MobGunClass.Medium;
        if (round != null && _proto.TryIndex(round.Value, out var cartridge))
        {
            if (cartridge.TryGetComponent<ProjectileSpreadComponent>(out var spread, _factory) && spread.Count > 1)
                result = MobGunClass.Close;
            else if (cartridge.TryGetComponent<CartridgeAmmoComponent>(out var ammo, _factory)
                && _proto.TryIndex(ammo.Prototype, out var projectile)
                && projectile.TryGetComponent<ExplosiveComponent>(out _, _factory))
                result = MobGunClass.Explosive;
        }

        if (result == MobGunClass.Medium)
        {
            if (comp.MaxAngle.Degrees >= CloseSpread)
                result = MobGunClass.Close;
            else if (HasComp<WieldableComponent>(gun) && comp.MaxAngle.Degrees <= LongSpread)
                result = MobGunClass.Long;
        }

        if (key is { } newKey)
            _gunClasses[newKey] = result;

        return result;
    }

    private EntProtoId? TryGetRound(EntityUid gun)
    {
        if (TryComp<BallisticAmmoProviderComponent>(gun, out var ballistic) && ballistic.Proto is { } own)
            return own;

        if (_itemSlots.TryGetSlot(gun, "gun_magazine", out var slot)
            && TryComp<BallisticAmmoProviderComponent>(slot.Item, out var magazine))
            return magazine.Proto;

        return TryComp<RevolverAmmoProviderComponent>(gun, out var revolver) ? revolver.FillPrototype : null;
    }

    /// <summary>The distance the mob backs off to from a hostile, for the gun it holds.</summary>
    public float KeepDistance(EntityUid uid, MobKeepDistanceComponent keep)
    {
        if (!TryComp<MobEngageRangeComponent>(uid, out var engage) || !_gun.TryGetGun(uid, out var gun))
            return keep.Distance;

        var scale = keep.Distance / 3f;
        return scale * GetGunClass(gun) switch
        {
            MobGunClass.Close => engage.CloseMin,
            MobGunClass.Long => engage.LongMin,
            MobGunClass.Explosive => engage.ExplosiveMin,
            _ => engage.MediumMin,
        };
    }

    /// <summary>How far out from the hostile the mob looks for cover to fire from, for the gun it holds.</summary>
    public float FireBand(EntityUid uid, float fallback)
    {
        if (!TryComp<MobEngageRangeComponent>(uid, out var engage) || !_gun.TryGetGun(uid, out var gun))
            return fallback;

        return GetGunClass(gun) switch
        {
            MobGunClass.Close => engage.CloseBand,
            MobGunClass.Long => engage.LongBand,
            MobGunClass.Explosive => engage.ExplosiveBand,
            _ => engage.MediumBand,
        };
    }

    /// <summary>Whether the mob's gun has no rounds or needs racking.</summary>
    public bool HasEmptyGun(EntityUid uid)
    {
        if (!_gun.TryGetGun(uid, out var gun))
            return false;

        return _inventory.IsEmpty(gun);
    }

    /// <summary>Whether the mob can fly, swims through space or uses a jetpack.</summary>
    public bool CanMoveInSpace(EntityUid uid)
    {
        return HasComp<CanMoveInAirComponent>(uid)
            || HasComp<MovementAlwaysTouchingComponent>(uid)
            || HasComp<JetpackUserComponent>(uid);
    }

    /// <summary>The point relative to the grid under it, or to its map off a grid, as the pathfinder needs.</summary>
    public EntityCoordinates ToGridCoordinates(MapCoordinates point)
    {
        return _map.TryFindGridAt(point, out var grid, out _)
            ? _transform.ToCoordinates(grid, point)
            : _transform.ToCoordinates(point);
    }

    /// <summary>The mob behind a damage origin: the holder of a gun or tool, else the origin itself.</summary>
    public EntityUid Attacker(EntityUid origin)
    {
        var uid = origin;
        for (var i = 0; i < MaxHolderDepth; i++)
        {
            if (HasComp<MobStateComponent>(uid))
                return uid;

            var parent = Transform(uid).ParentUid;
            if (!parent.IsValid() || HasComp<MapGridComponent>(parent) || HasComp<MapComponent>(parent))
                break;

            uid = parent;
        }

        return HasComp<MobStateComponent>(uid) ? uid : origin;
    }

    /// <summary>
    /// Whether the target is on the mob's grid or one joined to it through docks, such as ship, station and the ship
    /// docked beyond it, or the mob can move in space.
    /// </summary>
    public bool CanReach(EntityUid uid, MapCoordinates target)
    {
        if (CanMoveInSpace(uid))
            return true;

        if (Transform(uid).GridUid is not { } ownGrid || !_map.TryFindGridAt(target, out var targetGrid, out _))
            return false;

        if (targetGrid == ownGrid)
            return true;

        _reachQueue.Clear();
        _reached.Clear();
        _reachQueue.Enqueue(ownGrid);
        _reached.Add(ownGrid);
        while (_reached.Count < MaxReachGrids && _reachQueue.TryDequeue(out var grid))
        {
            foreach (var dock in _docking.GetDocks(grid))
            {
                if (dock.Comp.DockedWith is not { } other || Transform(other).GridUid is not { } next || !_reached.Add(next))
                    continue;

                if (next == targetGrid)
                    return true;

                _reachQueue.Enqueue(next);
            }
        }

        return false;
    }

    /// <summary>Sets the leash home to where the mob stands, if it has none yet.</summary>
    private bool TrySetHome(EntityUid uid, MobLeashComponent leash)
    {
        if (leash.Home.IsValid(EntityManager))
            return true;

        var xform = Transform(uid);
        if ((xform.GridUid ?? xform.MapUid) is not { } parent)
            return false;

        leash.HomeGrid = xform.GridUid;
        leash.Home = _transform.ToCoordinates(parent, _transform.GetMapCoordinates(uid, xform));
        return true;
    }

    /// <summary>True if within leash range on the home grid or with no leash. Sets home first if unset.</summary>
    public bool IsInsideLeash(EntityUid uid, EntityUid? grid, MapCoordinates position)
    {
        if (!TryComp<MobLeashComponent>(uid, out var leash) || leash.Range <= 0f)
            return true;

        if (!TrySetHome(uid, leash))
            return true;

        if (grid != leash.HomeGrid)
            return false;

        var home = _transform.ToMapCoordinates(leash.Home);
        return position.MapId == home.MapId && (position.Position - home.Position).Length() <= leash.Range;
    }
}
