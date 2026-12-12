using Content.Server.NPC.HTN;
using Content.Server._WG.Numob;
using System.Numerics;
using Content.Server.Chat.Systems;
using Content.Server.Stack;
using Content.Shared._WG.Caverns;
using Content.Shared._WG.Planets;
using Content.Shared.Chat;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._WG.CavernEncounters;

/// <summary>
/// The lost surveyor follows whoever offers to lead him (activate him), comes along when they climb or drop a level,
/// and pays whoever brought him once he stands alive on the ground above his cavern.
/// </summary>
public sealed partial class WGCavernSurveyorSystem : EntitySystem, IMobJob
{
    private static readonly IReadOnlyCollection<string> JobStages = MobJobSystem.StagesOf<WGCavernSurveyorStage>();

    string IMobJob.JobName => "CavernSurveyor";
    IReadOnlyCollection<string> IMobJob.Stages => JobStages;
    string IMobJob.Stage(EntityUid mob) => Stage(mob).ToString();

    bool IMobJob.Goal(EntityUid mob, out EntityCoordinates goal, out float? range)
    {
        range = null;
        return Goal(mob, out goal);
    }

    void IMobJob.GoalEnded(EntityUid mob, MobJobEnd end) => EndLeave(mob);

    [Dependency] private ChatSystem _chat = default!;
    [Dependency] private DamageableSystem _damage = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private StackSystem _stack = default!;
    [Dependency] private HTNSystem _htn = default!;

    /// <summary>Whoever is paid must stand within this many tiles of him.</summary>
    private const float PayRange = 10f;

    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(0.5);

    private static readonly ProtoId<DamageTypePrototype> WoundType = "Blunt";

    private TimeSpan _nextCheck;

    /// <inheritdoc/>
    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<WGCavernSurveyorComponent, ActivateInWorldEvent>(OnActivate);
    }

    private void OnActivate(Entity<WGCavernSurveyorComponent> ent, ref ActivateInWorldEvent args)
    {
        if (args.Handled || ent.Comp.Paid || !_mobState.IsAlive(ent) || args.User == ent.Owner)
            return;

        args.Handled = true;
        Lead(ent, args.User);
    }

    /// <summary>What the surveyor is doing: following whoever leads him, walking off once paid, or nothing.</summary>
    public WGCavernSurveyorStage Stage(EntityUid uid)
    {
        if (!TryComp<WGCavernSurveyorComponent>(uid, out var surveyor))
            return WGCavernSurveyorStage.None;

        if (surveyor.Paid)
            return surveyor.LeaveTo != null ? WGCavernSurveyorStage.Leave : WGCavernSurveyorStage.None;

        return surveyor.Leader is { } leader && !TerminatingOrDeleted(leader)
            ? WGCavernSurveyorStage.Follow
            : WGCavernSurveyorStage.None;
    }

    /// <summary>Whom the surveyor is following out, if anyone.</summary>
    public EntityUid? Leader(EntityUid uid)
    {
        return Stage(uid) == WGCavernSurveyorStage.Follow ? Comp<WGCavernSurveyorComponent>(uid).Leader : null;
    }

    /// <summary>Where the paid-up surveyor walks off to.</summary>
    public bool Goal(EntityUid uid, out EntityCoordinates coordinates)
    {
        coordinates = default;
        if (Stage(uid) != WGCavernSurveyorStage.Leave)
            return false;

        coordinates = Comp<WGCavernSurveyorComponent>(uid).LeaveTo!.Value;
        return true;
    }

    /// <summary>Ends the surveyor's walk off, reached or not.</summary>
    public void EndLeave(EntityUid uid)
    {
        if (TryComp<WGCavernSurveyorComponent>(uid, out var surveyor))
            surveyor.LeaveTo = null;
    }

    /// <summary>Has the surveyor follow someone out.</summary>
    public void Lead(Entity<WGCavernSurveyorComponent> ent, EntityUid leader)
    {
        if (ent.Comp.Leader == leader)
            return;

        ent.Comp.Leader = leader;
        Replan(ent);
        _popup.PopupEntity(Loc.GetString("wg-cavern-surveyor-follows", ("surveyor", ent.Owner)), ent, leader);
        _chat.TrySendInGameICMessage(ent, Loc.GetString("wg-cavern-surveyor-led"), InGameICChatType.Speak,
            hideChat: false, hideLog: true, ignoreActionBlocker: true);
    }

    /// <inheritdoc/>
    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_timing.CurTime < _nextCheck)
            return;

        _nextCheck = _timing.CurTime + CheckInterval;

        var query = EntityQueryEnumerator<WGCavernSurveyorComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var surveyor, out var xform))
        {
            if (!surveyor.Hurt)
            {
                surveyor.Hurt = true;
                if (HasComp<WGCavernLayerComponent>(xform.MapUid))
                    surveyor.Cavern = xform.MapUid;
                if (surveyor.Wounds > 0f)
                    _damage.TryChangeDamage(uid, new DamageSpecifier(_proto.Index(WoundType), surveyor.Wounds), true);
                continue;
            }

            if (surveyor.Paid || !_mobState.IsAlive(uid))
                continue;

            Bring((uid, surveyor), xform);

            if (surveyor.Cavern is { } cavern
                && TryComp<WGCavernLayerComponent>(cavern, out var layer)
                && xform.MapUid == layer.Ground)
                TryPay((uid, surveyor), xform);
        }
    }

    /// <summary>Puts him beside his leader when the leader has climbed or dropped to another level of the same world close by.</summary>
    private void Bring(Entity<WGCavernSurveyorComponent> ent, TransformComponent xform)
    {
        if (ent.Comp.Leader is not { } leader || TerminatingOrDeleted(leader))
            return;

        var leaderXform = Transform(leader);
        if (leaderXform.MapUid is not { } leaderMap || leaderMap == xform.MapUid
            || !TryComp<WGPlanetLayerComponent>(leaderMap, out var leaderLayer)
            || !TryComp<WGPlanetLayerComponent>(xform.MapUid, out var ownLayer)
            || leaderLayer.Network != ownLayer.Network)
            return;

        // The levels of a world share one frame, so a level change keeps x and y.
        var leaderPosition = _transform.GetWorldPosition(leaderXform);
        if (Vector2.Distance(leaderPosition, _transform.GetWorldPosition(xform)) > ent.Comp.BringRange)
            return;

        _transform.SetMapCoordinates(ent, new MapCoordinates(leaderPosition, leaderXform.MapID));
        Replan(ent);
    }

    /// <summary>Pays his leader, or the nearest player if the leader isn't by him, once he is on the surface.</summary>
    private void TryPay(Entity<WGCavernSurveyorComponent> ent, TransformComponent xform)
    {
        var here = _transform.GetWorldPosition(xform);
        EntityUid? payee = null;

        if (ent.Comp.Leader is { } leader && !TerminatingOrDeleted(leader) && _mobState.IsAlive(leader)
            && Transform(leader).MapUid == xform.MapUid
            && Vector2.Distance(_transform.GetWorldPosition(leader), here) <= PayRange)
        {
            payee = leader;
        }
        else
        {
            var best = PayRange;
            var actors = EntityQueryEnumerator<ActorComponent, TransformComponent>();
            while (actors.MoveNext(out var actor, out _, out var other))
            {
                if (other.MapUid != xform.MapUid || !_mobState.IsAlive(actor))
                    continue;

                var distance = Vector2.Distance(_transform.GetWorldPosition(other), here);
                if (distance > best)
                    continue;

                best = distance;
                payee = actor;
            }
        }

        if (payee is not { } who)
            return;

        ent.Comp.Paid = true;
        _chat.TrySendInGameICMessage(ent, Loc.GetString("wg-cavern-surveyor-thanks"), InGameICChatType.Speak,
            hideChat: false, hideLog: true, ignoreActionBlocker: true);
        if (ent.Comp.Reward > 0)
            _stack.SpawnMultiple("SpaceCash", ent.Comp.Reward, who);

        var angle = _random.NextFloat(MathF.Tau);
        ent.Comp.LeaveTo = xform.Coordinates.Offset(new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * 15f);
        Replan(ent);
    }

    /// <summary>Has the NPC plan again now, as what this system has it doing changed.</summary>
    private void Replan(EntityUid uid)
    {
        if (TryComp<HTNComponent>(uid, out var htn))
            _htn.Replan(htn);
    }
}

/// <summary>What the lost surveyor is doing.</summary>
public enum WGCavernSurveyorStage : byte
{
    /// <summary>Nothing: lost and waiting, or paid up and gone his way.</summary>
    None,

    /// <summary>Following whoever leads him out.</summary>
    Follow,

    /// <summary>Paid up, walking off.</summary>
    Leave,
}
