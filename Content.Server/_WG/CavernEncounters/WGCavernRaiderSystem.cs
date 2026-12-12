using Content.Server.NPC.HTN;
using Content.Server._WG.Numob;
using System.Numerics;
using Content.Server._WG.NpcCrew.Systems;
using Content.Server.Stack;
using Content.Shared._Onyx.Wounds;
using Content.Shared.Damage;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Map;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._WG.CavernEncounters;

/// <summary>Tunnel raiders run once badly hurt, away from whoever hurt them, and drop their scrap and cash when they die.</summary>
public sealed partial class WGCavernRaiderSystem : EntitySystem, IMobJob
{
    private static readonly IReadOnlyCollection<string> JobStages = MobJobSystem.StagesOf<WGCavernRaiderStage>();

    string IMobJob.JobName => "CavernRaider";
    IReadOnlyCollection<string> IMobJob.Stages => JobStages;
    string IMobJob.Stage(EntityUid mob) => Stage(mob).ToString();

    bool IMobJob.Goal(EntityUid mob, out EntityCoordinates goal, out float? range)
    {
        range = null;
        return Goal(mob, out goal);
    }

    void IMobJob.GoalEnded(EntityUid mob, MobJobEnd end) => EndRun(mob);

    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private StackSystem _stack = default!;
    [Dependency] private HTNSystem _htn = default!;
    [Dependency] private WGCrewSystem _crew = default!;
    [Dependency] private WoundDamageRoutingSystem _wounds = default!;

    /// <summary>A running raider picks a new spot this often, while whoever hurt him is near.</summary>
    private static readonly TimeSpan LookInterval = TimeSpan.FromSeconds(3);

    /// <summary>He keeps running while whoever hurt him is this close.</summary>
    private const float ThreatRange = 14f;

    /// <inheritdoc/>
    public override void Initialize()
    {
        base.Initialize();

        // Before the wound system cancels the hit and loses who threw it.
        SubscribeLocalEvent<WGCavernRaiderComponent, BeforeDamageChangedEvent>(OnBeforeDamage,
            before: new[] { typeof(WoundDamageRoutingSystem) });
        SubscribeLocalEvent<WGCavernRaiderComponent, MobStateChangedEvent>(OnMobStateChanged);
    }

    private void OnBeforeDamage(Entity<WGCavernRaiderComponent> ent, ref BeforeDamageChangedEvent args)
    {
        // The wound system's routed pass raises this again for the same hit.
        if (args.Cancelled || _wounds.IsRouting(ent) || !args.Damage.AnyPositive() || !_mobState.IsAlive(ent))
            return;

        ent.Comp.Taken += args.Damage.GetTotal().Float();
        if (args.Origin is { } source && source != ent.Owner && !TerminatingOrDeleted(source))
            ent.Comp.Attacker = _crew.Wielder(source);

        if (!ent.Comp.Fleeing && ent.Comp.Taken >= ent.Comp.FleeAt)
        {
            ent.Comp.Fleeing = true;
            Run(ent);
        }
    }

    private void OnMobStateChanged(Entity<WGCavernRaiderComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Dead || ent.Comp.Dropped)
            return;

        ent.Comp.Dropped = true;
        var coords = Transform(ent).Coordinates;
        foreach (var loot in ent.Comp.Loot)
        {
            Spawn(loot, coords);
        }

        var cash = _random.Next(ent.Comp.CashMin, ent.Comp.CashMax + 1);
        if (cash > 0)
            _stack.SpawnMultiple("SpaceCash", cash, coords);
    }

    /// <inheritdoc/>
    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<WGCavernRaiderComponent>();
        while (query.MoveNext(out var uid, out var raider))
        {
            if (!raider.Fleeing || now < raider.NextLook || !_mobState.IsAlive(uid))
                continue;

            if (raider.Attacker is { } attacker && !TerminatingOrDeleted(attacker)
                && Transform(attacker).MapUid == Transform(uid).MapUid
                && Vector2.Distance(_transform.GetWorldPosition(attacker), _transform.GetWorldPosition(uid)) <= ThreatRange)
                Run((uid, raider));
        }
    }

    /// <summary>What a raider is doing other than fighting.</summary>
    public WGCavernRaiderStage Stage(EntityUid uid)
    {
        return TryComp<WGCavernRaiderComponent>(uid, out var raider) && raider.Fleeing && raider.RunTo != null
            ? WGCavernRaiderStage.Flee
            : WGCavernRaiderStage.None;
    }

    /// <summary>Where a fleeing raider runs to.</summary>
    public bool Goal(EntityUid uid, out EntityCoordinates coordinates)
    {
        coordinates = default;
        if (!TryComp<WGCavernRaiderComponent>(uid, out var raider) || !raider.Fleeing || raider.RunTo is not { } spot)
            return false;

        coordinates = spot;
        return true;
    }

    /// <summary>Ends a raider's run, reached or not: he fights again until he next looks over his shoulder.</summary>
    public void EndRun(EntityUid uid)
    {
        if (TryComp<WGCavernRaiderComponent>(uid, out var raider))
            raider.RunTo = null;
    }

    /// <summary>Sends a raider running directly away from whoever last hurt him, or anywhere if nobody did.</summary>
    public void Run(Entity<WGCavernRaiderComponent> ent)
    {
        ent.Comp.NextLook = _timing.CurTime + LookInterval;

        var xform = Transform(ent);
        var here = _transform.GetWorldPosition(xform);
        var away = new Vector2(_random.NextFloat(-1f, 1f), _random.NextFloat(-1f, 1f));

        if (ent.Comp.Attacker is { } attacker && !TerminatingOrDeleted(attacker) && Transform(attacker).MapUid == xform.MapUid)
            away = here - _transform.GetWorldPosition(attacker);

        if (away.LengthSquared() < 0.01f)
            away = Vector2.UnitX;

        ent.Comp.RunTo = xform.Coordinates.Offset(Vector2.Normalize(away) * ent.Comp.FleeDistance);
        Replan(ent);
    }

    /// <summary>Has the NPC plan again now, as what this system has it doing changed.</summary>
    private void Replan(EntityUid uid)
    {
        if (TryComp<HTNComponent>(uid, out var htn))
            _htn.Replan(htn);
    }
}

/// <summary>What a tunnel raider is doing other than fighting.</summary>
public enum WGCavernRaiderStage : byte
{
    /// <summary>Nothing: he fights.</summary>
    None,

    /// <summary>Running from whoever hurt him.</summary>
    Flee,
}
