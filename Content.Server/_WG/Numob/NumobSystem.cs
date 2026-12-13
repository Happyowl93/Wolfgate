using Content.Server._WG.NpcCrew.Components;
using Content.Server._WG.Numob.Ship;
using Content.Server.NPC.Components;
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

/// <summary>Turns numob on and off, applies mob traits and holds helpers for guns, reach and the leash.</summary>
public sealed partial class NumobSystem : EntitySystem
{
    [Dependency] private IComponentFactory _factory = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private MobAreaSystem _area = default!;
    [Dependency] private MobPatrolSystem _patrol = default!;
    [Dependency] private ISerializationManager _serialization = default!;
    [Dependency] private DockingSystem _docking = default!;
    [Dependency] private HTNSystem _htn = default!;
    [Dependency] private ItemSlotsSystem _itemSlots = default!;
    [Dependency] private MobFamilySystem _family = default!;
    [Dependency] private MobInventorySystem _inventory = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private MobSensesSystem _senses = default!;
    [Dependency] private MobWarySystem _wary = default!;
    [Dependency] private SharedGunSystem _gun = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private const string VisionKey = "VisionRadius";
    private const string AggroVisionKey = "AggroVisionRadius";
    private const int MaxHolderDepth = 3;

    private readonly Dictionary<string, TraitPlan> _plans = new();

    /// <summary>Whether numob is turned on by its cvar.</summary>
    public bool Enabled { get; private set; }

    /// <summary>Blackboard key that lets the planner stop once it lands on the running plan's branch.</summary>
    public const string PlanEarlyExitKey = "WGPlanEarlyExit";

    private bool _planEarlyExit;

    private const double CloseSpread = 20;
    private const double LongSpread = 8;
    private const float StuckChecks = 4f;
    private const float KeepBase = 3f;

    private readonly Dictionary<(string Gun, string Round), MobGunClass> _gunClasses = new();
    private readonly List<EntityUid> _died = new();

    /// <summary>How many living mobs run numob.</summary>
    public int Count { get; private set; }

    /// <summary>Whether any numob work is needed: the system is on and at least one living mob runs it.</summary>
    public bool Running => Enabled && Count > 0;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<NumobComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<NumobComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<NumobComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<NumobComponent, MobStateChangedEvent>(OnMobStateChanged);
        SubscribeLocalEvent<NumobComponent, EntityZombifiedEvent>(OnZombified);
        SubscribeLocalEvent<PrototypesReloadedEventArgs>(OnPrototypesReloaded);
        InitializeStats();
        InitializeDifficulty();
        InitializeTrace();

        Subs.CVar(_cfg, NumobCVars.NumobEnabled, OnEnabledChanged, true);
        Subs.CVar(_cfg, NumobCVars.NumobPlanEarlyExit, OnPlanEarlyExitChanged, true);
    }

    /// <summary>Sets or clears the planner's early exit on every live mob.</summary>
    private void OnPlanEarlyExitChanged(bool value)
    {
        _planEarlyExit = value;
        var query = EntityQueryEnumerator<NumobComponent, HTNComponent>();
        while (query.MoveNext(out _, out var ai, out var htn))
        {
            if (ai.Live)
                SetPlanEarlyExit(htn, value);
        }
    }

    private static void SetPlanEarlyExit(HTNComponent htn, bool value)
    {
        if (value)
            htn.Blackboard.SetValue(PlanEarlyExitKey, true);
        else
            htn.Blackboard.Remove<bool>(PlanEarlyExitKey);
    }

    private void OnShutdown(Entity<NumobComponent> ent, ref ComponentShutdown args)
    {
        SetLive(ent, false);
        if (TerminatingOrDeleted(ent))
            return;

        Deactivate(ent);
        RemoveTraits(ent);
    }

    private void OnPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
        _plans.Clear();
        _gunClasses.Clear();
    }

    /// <summary>
    /// Picks a mob loaded from a save back up: it gets no map init, and its saved state may not match the cvar.
    /// </summary>
    private void OnStartup(Entity<NumobComponent> ent, ref ComponentStartup args)
    {
        if (MetaData(ent).EntityLifeStage < EntityLifeStage.MapInitialized || !ent.Comp.TraitsApplied)
            return;

        if (Enabled)
            Activate(ent);
        else
            Deactivate(ent);
    }

    private void OnMapInit(Entity<NumobComponent> ent, ref MapInitEvent args)
    {
        if (Enabled)
            Activate(ent);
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
            _patrol.Died(ent);
        }
        else if (args.OldMobState == MobState.Dead && Enabled)
        {
            _died.Remove(ent);
            Activate(ent);
        }
    }

    private void OnZombified(Entity<NumobComponent> ent, ref EntityZombifiedEvent args)
    {
        if (ent.Comp.TraitsApplied && _family.Find(ent)?.ID != ent.Comp.ActiveFamily?.Id)
        {
            RemoveTraits(ent);
            ent.Comp.Family = null;
            ent.Comp.Traits.Clear();
        }

        ent.Comp.OriginalRoot = null;
        if (Enabled)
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
        _senses.ClearAggro(ent.Owner);
        _family.RemoveRelations(ent);

        // Works from what was recorded when the traits went on, which a prototype reload since can't change.
        var inventory = _factory.GetComponentName(typeof(MobInventoryComponent));
        foreach (var name in ent.Comp.AddedComponents)
        {
            if (name != inventory && _factory.TryGetRegistration(name, out var registration))
                RemComp(ent, registration.Type);
        }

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

        if (ent.Comp.NavInteractSet && TryComp<HTNComponent>(ent, out var htn))
        {
            if (ent.Comp.OriginalNavInteract is { } interact)
                htn.Blackboard.SetValue(NPCBlackboard.NavInteract, interact);
            else
                htn.Blackboard.Remove<bool>(NPCBlackboard.NavInteract);
        }

        ent.Comp.NavInteractSet = false;
        ent.Comp.OriginalNavInteract = null;
        ent.Comp.AddedComponents.Clear();
        ent.Comp.ReplacedComponents.Clear();
        ent.Comp.ActiveFamily = null;
        ent.Comp.ActiveTraits.Clear();
        ent.Comp.TraitsApplied = false;
    }

    private void OnEnabledChanged(bool enabled)
    {
        if (Enabled == enabled)
            return;

        Enabled = enabled;
        var query = AllEntityQuery<NumobComponent, MetaDataComponent>();
        while (query.MoveNext(out var uid, out var ai, out var meta))
        {
            if (meta.EntityLifeStage < EntityLifeStage.MapInitialized)
                continue;

            if (enabled)
                Activate((uid, ai));
            else
                Deactivate((uid, ai));
        }
    }

    /// <summary>Applies traits, sets the leash home, rearms the mob and switches its HTN root and vision.</summary>
    private void Activate(Entity<NumobComponent> ent)
    {
        // A crewman runs numob only when the crew system gave it to him.
        if (HasComp<WGCrewComponent>(ent) && ent.Comp.Family != MobShipCrewSystem.Family)
        {
            SetLive(ent, false);
            return;
        }

        if (_mobState.IsDead(ent))
            return;

        if (!ent.Comp.TraitsApplied)
            ApplyTraits(ent);

        if (TryComp<MobLeashComponent>(ent, out var leash))
            TrySetHome(ent, leash);

        if (TryComp<HTNComponent>(ent, out var nav))
        {
            nav.Blackboard.SetValue(PathfindingSystem.WgAvoidHazardsKey, true);
            SetPlanEarlyExit(nav, _planEarlyExit);
        }

        if (ent.Comp.OriginalRoot != null)
        {
            SetLive(ent, true);
            return;
        }

        if (!TryComp<HTNComponent>(ent, out var htn))
            return;

        if (TryComp<MobInventoryComponent>(ent, out var inventory))
            _inventory.Rearm((ent, inventory));

        if (TryComp<MobSensesComponent>(ent, out var senses) && senses.VisionRange > 0f)
        {
            ent.Comp.OriginalVision ??= htn.Blackboard.GetValueOrDefault<float>(VisionKey, EntityManager);
            ent.Comp.OriginalAggroVision ??= htn.Blackboard.GetValueOrDefault<float>(AggroVisionKey, EntityManager);
            htn.Blackboard.SetValue(VisionKey, senses.VisionRange);
            htn.Blackboard.SetValue(AggroVisionKey, senses.VisionRange);
        }

        ent.Comp.OriginalRoot = htn.RootTask.Task;
        if (ent.Comp.OriginalRoot == ent.Comp.Root.Id
            && MetaData(ent).EntityPrototype is { } prototype
            && prototype.TryGetComponent<HTNComponent>(out var original, _factory))
            ent.Comp.OriginalRoot = original.RootTask.Task;

        SetRoot((ent, htn), ent.Comp.Root.Id);
        SetLive(ent, true);
    }

    /// <summary>Restores the mob's original HTN root, vision and built-in weapons, then removes its traits.</summary>
    private void Deactivate(Entity<NumobComponent> ent)
    {
        SetLive(ent, false);
        if (TryComp<HTNComponent>(ent, out var htn))
        {
            htn.Blackboard.Remove<bool>(PathfindingSystem.WgAvoidHazardsKey);
            SetPlanEarlyExit(htn, false);
            if (TryComp<MobSensesComponent>(ent, out var slowed) && slowed.OwnPlanInterval > 0f)
                htn.PlanCooldown = slowed.OwnPlanInterval;
            if (ent.Comp.OriginalRoot is { } original)
            {
                if (ent.Comp.OriginalVision is { } vision)
                    htn.Blackboard.SetValue(VisionKey, vision);

                if (ent.Comp.OriginalAggroVision is { } aggroVision)
                    htn.Blackboard.SetValue(AggroVisionKey, aggroVision);

                SetRoot((ent, htn), original);
            }
        }

        // Traits go on before the root swap and without an HTN, so they come off whether or not the root was swapped.
        ent.Comp.OriginalVision = null;
        ent.Comp.OriginalAggroVision = null;
        ent.Comp.OriginalRoot = null;

        if (TryComp<MobInventoryComponent>(ent, out var inventory))
            _inventory.RestoreBuiltIn((ent, inventory));

        RemoveTraits(ent);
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

        MobFamilyPrototype? family;
        if (ent.Comp.Family == null || !_proto.TryIndex(ent.Comp.Family, out family))
            family = _family.Find(ent);

        ent.Comp.ActiveFamily = family?.ID;
        _family.ApplyRelations(ent, family);

        var prototype = MetaData(ent).EntityPrototype;
        var plan = GetPlan(family, ent.Comp.Traits, prototype);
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

        if (HasComp<MobDoorUseComponent>(ent) && TryComp<HTNComponent>(ent, out var htn))
        {
            if (!ent.Comp.NavInteractSet)
            {
                ent.Comp.NavInteractSet = true;
                ent.Comp.OriginalNavInteract = htn.Blackboard.ContainsKey(NPCBlackboard.NavInteract)
                    ? htn.Blackboard.GetValue<bool>(NPCBlackboard.NavInteract)
                    : null;
            }

            htn.Blackboard.SetValue(NPCBlackboard.NavInteract, true);
        }
    }

    /// <summary>Puts one more trait on a live mob without touching the components it already has.</summary>
    public bool AddTrait(Entity<NumobComponent?> ent, ProtoId<MobTraitPrototype> id)
    {
        if (!Resolve(ent, ref ent.Comp, false)
            || !ent.Comp.TraitsApplied
            || ent.Comp.ActiveTraits.Contains(id)
            || !_proto.TryIndex(id, out var trait))
            return false;

        foreach (var name in trait.Components.Keys)
        {
            if (!HasComp(ent, _factory.GetRegistration(name).Type))
                ent.Comp.AddedComponents.Add(name);
        }

        EntityManager.AddComponents(ent, trait.Components, false);
        ent.Comp.Traits.Add(id);
        ent.Comp.ActiveTraits.Add(id);
        return true;
    }

    /// <summary>Merges the family's and the mob's traits into components to add and replace, cached.</summary>
    private TraitPlan GetPlan(MobFamilyPrototype? family, List<ProtoId<MobTraitPrototype>> own,
        EntityPrototype? prototype)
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
        var component = (IComponent) _serialization.Read(_factory.GetRegistration(name).Type, mapping,
            notNullableOverride: true)!;
        return new EntityPrototype.ComponentRegistryEntry(component);
    }

    /// <summary>
    /// Lets a mob that breaks obstacles on its path do so only while <paramref name="smash"/> is set.
    /// </summary>
    private void UpdateSmashing(MobSensesComponent senses, HTNComponent htn, bool smash)
    {
        if (senses.OwnSmash == null)
        {
            senses.OwnSmash = htn.Blackboard.TryGetValue<bool>(NPCBlackboard.NavSmash, out var own, EntityManager)
                && own;
            senses.Smashing = senses.OwnSmash.Value;
        }

        if (!senses.OwnSmash.Value || senses.Smashing == smash)
            return;

        senses.Smashing = smash;
        htn.Blackboard.SetValue(NPCBlackboard.NavSmash, smash);
    }

    /// <summary>
    /// Fails the walk of a mob that has not moved for its stuck time, and sends its next paths round obstacles.
    /// </summary>
    private void CheckStuck(EntityUid uid, MobSensesComponent senses, TimeSpan now)
    {
        var position = _transform.GetWorldPosition(uid);
        if (!TryComp<NPCSteeringComponent>(uid, out var steering)
            || steering.Status != SteeringStatus.Moving
            || (position - senses.StuckPosition).Length() > senses.StuckDistance)
        {
            senses.StuckPosition = position;
            senses.StuckSince = now;
            return;
        }

        if ((now - senses.StuckSince).TotalSeconds < senses.StuckTime)
            return;

        senses.StuckSince = now;
        senses.DetourUntil = now + TimeSpan.FromSeconds(senses.StuckDetour);
        steering.Status = SteeringStatus.NoPath;
        Record(uid, MobDecisionKind.NoPath, _transform.GetMapCoordinates(uid));
    }

    /// <summary>
    /// Removes traits from dead mobs, fails stuck walks, sets how often each mob plans and replans on sense changes.
    /// </summary>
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
        UpdateStats(now);
        if (_trace)
            PollTrace(now);

        var query = EntityQueryEnumerator<MobSensesComponent, HTNComponent, ActiveNPCComponent>();
        while (query.MoveNext(out var mob, out var senses, out var htn, out _))
        {
            var calm = senses.Hostile == null && now >= senses.AlertUntil;
            if (senses.StuckTime > 0f && now >= senses.NextStuckCheck)
            {
                senses.NextStuckCheck = now + TimeSpan.FromSeconds(senses.StuckTime / StuckChecks);
                CheckStuck(mob, senses, now);
            }

            if (senses.CalmPlanInterval > 0f)
            {
                if (senses.OwnPlanInterval <= 0f)
                    senses.OwnPlanInterval = htn.PlanCooldown;

                htn.PlanCooldown = calm ? senses.CalmPlanInterval : senses.OwnPlanInterval;
            }

            UpdateSmashing(senses, htn, (senses.CalmSmash || !calm) && now >= senses.DetourUntil);

            if (senses.Rethink)
            {
                senses.Rethink = false;
                senses.NextSense = TimeSpan.Zero;
                _htn.Replan(htn);
            }
            else if (htn.Plan == null && htn.PlanningJob == null)
            {
                // A mob with no plan waits at most its own plan interval, or the idle one with a hostile or alert.
                var wait = calm ? senses.OwnPlanInterval : senses.IdlePlanInterval;
                if (wait > 0f)
                    htn.PlanAccumulator = MathF.Min(htn.PlanAccumulator, wait);
            }
        }
    }

    /// <summary>The merged traits and the components they add to or replace on a mob.</summary>
    private sealed class TraitPlan
    {
        public readonly List<ProtoId<MobTraitPrototype>> Traits = new();
        public readonly ComponentRegistry Add = new();
        public readonly ComponentRegistry Replace = new();
    }

    /// <summary>Records a decision in the mob's log and counts it.</summary>
    public void Record(EntityUid uid, MobDecisionKind kind, MapCoordinates? position = null, float score = 0f)
    {
        if (!TryComp<NumobComponent>(uid, out var ai))
            return;

        ai.Log[ai.LogNext] = new MobDecision(_timing.CurTime, kind, position?.Position ?? default, score);
        ai.LogNext = (ai.LogNext + 1) % ai.Log.Length;
        ai.Counts[kind] = ai.Counts.GetValueOrDefault(kind) + 1;
        if (_trace)
            TraceDecision((uid, ai), kind, position, score);
    }

    /// <summary>Whether the mob has a gun to fire.</summary>
    public bool HasGun(EntityUid uid)
    {
        return _gun.TryGetGun(uid, out _);
    }

    /// <summary>Whether nothing solid lies between the mob and the target, the line the NPC gun check uses.</summary>
    public bool HasClearShot(EntityUid uid, EntityUid target)
    {
        if (!Exists(target))
            return false;

        var distance = (_transform.GetWorldPosition(target) - _transform.GetWorldPosition(uid)).Length();
        return _interaction.InRangeUnobstructed(uid, target, distance + 0.1f,
            CollisionGroup.Impassable | CollisionGroup.InteractImpassable);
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

        var scale = keep.Distance / KeepBase;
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

    /// <summary>
    /// The mob behind a damage origin: the holder of a gun or tool, else the origin itself. The origin can be
    /// deleted already, such as the shooter of a bullet still in flight, and is then returned as it is.
    /// </summary>
    public EntityUid Attacker(EntityUid origin)
    {
        var uid = origin;
        for (var i = 0; i < MaxHolderDepth; i++)
        {
            if (HasComp<MobStateComponent>(uid))
                return uid;

            if (!TryComp(uid, out TransformComponent? xform))
                break;

            var parent = xform.ParentUid;
            if (!parent.IsValid() || HasComp<MapGridComponent>(parent) || HasComp<MapComponent>(parent))
                break;

            uid = parent;
        }

        return HasComp<MobStateComponent>(uid) ? uid : origin;
    }

    /// <summary>Whether the target is on the mob's grid or a grid docked to it, or the mob can move in space.</summary>
    public bool CanReach(EntityUid uid, MapCoordinates target)
    {
        if (CanMoveInSpace(uid))
            return true;

        if (Transform(uid).GridUid is not { } ownGrid || !_map.TryFindGridAt(target, out var targetGrid, out _))
            return false;

        if (targetGrid == ownGrid)
            return true;

        foreach (var dock in _docking.GetDocks(ownGrid))
        {
            if (dock.Comp.DockedWith is { } other && Transform(other).GridUid == targetGrid)
                return true;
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

    /// <summary>
    /// True if on the home grid and within leash range of home, or within Stray of the home area for a leash that
    /// uses one, or with no leash. Sets home first if unset.
    /// </summary>
    public bool IsInsideLeash(EntityUid uid, EntityUid? grid, MapCoordinates position)
    {
        if (!TryComp<MobLeashComponent>(uid, out var leash) || leash.Range <= 0f)
            return true;

        if (!TrySetHome(uid, leash))
            return true;

        if (grid != leash.HomeGrid)
            return false;

        if (leash.Area && _area.TryGetArea((uid, leash), out var box, out var areaGrid))
            return _area.IsInBox(areaGrid, box.Enlarged(leash.Stray), position);

        var home = _transform.ToMapCoordinates(leash.Home);
        return position.MapId == home.MapId && (position.Position - home.Position).Length() <= leash.Range;
    }
}
