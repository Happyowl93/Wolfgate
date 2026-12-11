using Content.Server._WG.Numob;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using Content.Shared._WG.Traders;
using Content.Shared.DoAfter;
using Content.Shared.Devour;
using Content.Shared.Devour.Components;
using Content.Shared.Humanoid;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC;
using Content.Shared.Popups;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Server._WG.Traders;

/// <summary>
/// A trader who eats the people left dead or dying near his post. This system picks the body and gives one up that
/// he can't get to; the devour branches of <c>WGTraderCompound</c> walk him to it and have him swallow it with his
/// devourer's do-after.
/// He gives everyone he has eaten back up when he dies.
/// </summary>
public sealed class TraderDevourSystem : EntitySystem, IMobJob
{
    private static readonly IReadOnlyCollection<string> JobStages = MobJobSystem.StagesOf<TraderDevourStage>();

    string IMobJob.JobName => "TraderDevour";
    IReadOnlyCollection<string> IMobJob.Stages => JobStages;
    string IMobJob.Stage(EntityUid mob) => Stage(mob).ToString();

    bool IMobJob.Goal(EntityUid mob, out EntityCoordinates goal, out float? range)
    {
        range = null;
        return Goal(mob, out goal);
    }

    HTNOperatorStatus IMobJob.Act(EntityUid mob, string stage)
    {
        return stage == nameof(TraderDevourStage.Eat) ? MobJobSystem.Until(Eat(mob)) : HTNOperatorStatus.Finished;
    }

    private static readonly TimeSpan ThinkInterval = TimeSpan.FromSeconds(1);

    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private HTNSystem _htn = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private NPCSystem _npc = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private SharedDoAfterSystem _doAfter = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private TraderSystem _trader = default!;

    private readonly HashSet<Entity<MobStateComponent>> _bodies = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<TraderDevourComponent, MobStateChangedEvent>(OnMobStateChanged);
        SubscribeLocalEvent<TraderDevourComponent, EntityTerminatingEvent>(OnTerminating);
    }

    private void OnMobStateChanged(Entity<TraderDevourComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState == MobState.Dead)
            Disgorge(ent);
    }

    private void OnTerminating(Entity<TraderDevourComponent> ent, ref EntityTerminatingEvent args)
    {
        Disgorge(ent);
    }

    /// <summary>Gives up everyone he has eaten, where he stands.</summary>
    private void Disgorge(EntityUid uid)
    {
        if (_container.TryGetContainer(uid, "stomach", out var stomach))
            _container.EmptyContainer(stomach, true);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<TraderDevourComponent, DevourerComponent, HTNComponent>();
        while (query.MoveNext(out var uid, out var devour, out _, out var htn))
        {
            if (now < devour.NextThink)
                continue;

            devour.NextThink = now + ThinkInterval;
            Think((uid, devour), htn, now);
        }
    }

    /// <summary>Keeps the body he is going for: drops one that is gone or out of reach too long, and finds the next.</summary>
    private void Think(Entity<TraderDevourComponent> ent, HTNComponent htn, TimeSpan now)
    {
        // His post is where he first stands awake: a site is laid and turned before its entities unpause.
        ent.Comp.Home ??= _transform.GetMapCoordinates(ent);

        // Dead, downed, or running from someone, he has other things on his mind.
        if (!_mobState.IsAlive(ent)
            || TryComp<TraderFleeComponent>(ent, out var flee) && flee.Threat != null
            || ent.Comp.Home is not { } home)
        {
            ent.Comp.Meal = null;
            return;
        }

        if (ent.Comp.Meal is { } eating && (!IsMeal(eating, home, ent.Comp.Radius) || now - ent.Comp.MealSince > ent.Comp.GiveUp))
            ent.Comp.Meal = null;

        if (ent.Comp.Meal == null)
        {
            if (FindMeal(ent, home) is not { } found)
                return;

            ent.Comp.Meal = found;
            ent.Comp.MealSince = now;
            _htn.Replan(htn);
        }

        // His tree does the rest, so he is kept awake for it with no player near.
        if (!HasComp<ActiveNPCComponent>(ent))
        {
            _npc.WakeNPC(ent, htn);
            _htn.Replan(htn);
        }
    }

    /// <summary>Whether he has a body to go for, and whether he stands over it yet.</summary>
    public TraderDevourStage Stage(EntityUid mob)
    {
        if (!TryComp<TraderDevourComponent>(mob, out var devour) || devour.Meal is not { } meal || devour.Home is not { } home
            || !_mobState.IsAlive(mob) || !IsMeal(meal, home, devour.Radius)
            || TryComp<TraderFleeComponent>(mob, out var flee) && flee.Threat != null)
            return TraderDevourStage.None;

        var here = _transform.GetMapCoordinates(mob);
        var there = _transform.GetMapCoordinates(meal);
        return (here.Position - there.Position).Length() > devour.Reach ? TraderDevourStage.Approach : TraderDevourStage.Eat;
    }

    /// <summary>Where the body he is going for lies.</summary>
    public bool Goal(EntityUid mob, out EntityCoordinates coordinates)
    {
        coordinates = default;
        if (Stage(mob) != TraderDevourStage.Approach || Comp<TraderDevourComponent>(mob).Meal is not { } meal)
            return false;

        coordinates = Transform(meal).Coordinates;
        return true;
    }

    /// <summary>
    /// Swallows the body he stands over, with his devourer's do-after, trying again each second it is not under way.
    /// False while the body is still there to eat.
    /// </summary>
    public bool Eat(EntityUid mob)
    {
        if (Stage(mob) != TraderDevourStage.Eat || !TryComp<DevourerComponent>(mob, out var devourer))
            return true;

        var devour = Comp<TraderDevourComponent>(mob);
        var now = _timing.CurTime;
        if (now < devour.NextBite)
            return false;

        devour.NextBite = now + ThinkInterval;
        var target = devour.Meal!.Value;

        // At the table: whoever he was serving can wait.
        if (TryComp<TraderComponent>(mob, out var trader) && trader.Customer != null)
            _trader.EndConversation((mob, trader), false);

        var args = new DoAfterArgs(EntityManager, mob, devourer.DevourTime, new DevourDoAfterEvent(), mob, target: target, used: mob)
        {
            BreakOnMove = true,
            // Each try starts one only when none is under way.
            CancelDuplicate = false,
        };

        if (_doAfter.TryStartDoAfter(args))
            _popup.PopupEntity(Loc.GetString("trader-devour-start", ("trader", mob), ("target", target)), mob, PopupType.LargeCaution);
        return false;
    }

    /// <summary>The nearest person lying dead or dying in his place.</summary>
    private EntityUid? FindMeal(Entity<TraderDevourComponent> ent, MapCoordinates home)
    {
        _bodies.Clear();
        _lookup.GetEntitiesInRange(home, ent.Comp.Radius, _bodies);
        var here = _transform.GetMapCoordinates(ent).Position;
        EntityUid? best = null;
        var bestDistance = float.MaxValue;
        foreach (var body in _bodies)
        {
            if (body.Owner == ent.Owner || !IsMeal(body, home, ent.Comp.Radius))
                continue;

            var distance = (_transform.GetMapCoordinates(body).Position - here).Length();
            if (distance >= bestDistance)
                continue;

            best = body;
            bestDistance = distance;
        }

        return best;
    }

    /// <summary>A person, not another trader, down or dead, lying loose within his place.</summary>
    private bool IsMeal(EntityUid uid, MapCoordinates home, float radius)
    {
        if (TerminatingOrDeleted(uid)
            || !HasComp<HumanoidAppearanceComponent>(uid)
            || HasComp<TraderComponent>(uid)
            || _mobState.IsAlive(uid)
            || _container.IsEntityInContainer(uid))
            return false;

        var at = _transform.GetMapCoordinates(uid);
        return at.MapId == home.MapId && (at.Position - home.Position).Length() <= radius;
    }
}

/// <summary>Where a trader with a hunger stands with the body he is going for.</summary>
public enum TraderDevourStage : byte
{
    /// <summary>Nobody to eat, or he is in no state to.</summary>
    None,

    /// <summary>A body lies in his place, out of reach.</summary>
    Approach,

    /// <summary>He stands over it.</summary>
    Eat,
}
