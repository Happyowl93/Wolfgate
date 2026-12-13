using System.Linq;
using System.Text;
using Content.Server.Administration.Managers;
using Content.Server.NPC.HTN;
using Content.Shared._WG.Numob;
using Content.Shared.Administration;
using Content.Shared.NPC;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Enums;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob;

/// <summary>Sends subscribed admins a text readout of each numob's state near them.</summary>
public sealed partial class NumobDebugSystem : EntitySystem
{
    [Dependency] private IAdminManager _admin = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private MobCommsSystem _comms = default!;
    [Dependency] private MobHiveSystem _hive = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private MobAimSystem _aim = default!;
    [Dependency] private MobInventorySystem _inventory = default!;
    [Dependency] private MobMoraleSystem _moraleSystem = default!;
    [Dependency] private NumobSystem _ai = default!;
    [Dependency] private MobSquadSystem _squadSystem = default!;
    [Dependency] private SharedGunSystem _gun = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private const float Range = 20f;
    private const int Lines = 5;
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(0.5);
    private static readonly TimeSpan ReportShown = TimeSpan.FromSeconds(3);

    private readonly HashSet<ICommonSession> _subscribers = new();
    private readonly List<ICommonSession> _dropped = new();
    private readonly HashSet<Entity<NumobComponent>> _mobs = new();
    private readonly StringBuilder _text = new();
    private TimeSpan _next;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<RequestNumobDebugMessage>(OnRequest);
    }

    private void OnRequest(RequestNumobDebugMessage msg, EntitySessionEventArgs args)
    {
        if (msg.Enabled && _admin.HasAdminFlag(args.SenderSession, AdminFlags.Debug))
            _subscribers.Add(args.SenderSession);
        else
            _subscribers.Remove(args.SenderSession);
    }

    public override void Update(float frameTime)
    {
        if (_subscribers.Count == 0 || _timing.CurTime < _next)
            return;

        _next = _timing.CurTime + Interval;

        foreach (var session in _subscribers)
        {
            if (session.Status == SessionStatus.Disconnected)
            {
                _dropped.Add(session);
                continue;
            }

            var message = new NumobDebugMessage();

            if (!_admin.HasAdminFlag(session, AdminFlags.Debug))
            {
                _dropped.Add(session);
                RaiseNetworkEvent(message, session.Channel);
                continue;
            }

            if (session.AttachedEntity is { } attached)
            {
                _mobs.Clear();
                _lookup.GetEntitiesInRange(_transform.GetMapCoordinates(attached), Range, _mobs);

                foreach (var mob in _mobs)
                {
                    message.Text[GetNetEntity(mob)] = Describe(mob);
                }
            }

            RaiseNetworkEvent(message, session.Channel);
        }

        foreach (var session in _dropped)
        {
            _subscribers.Remove(session);
        }

        _dropped.Clear();
    }

    /// <summary>Builds the readout for one mob.</summary>
    private string Describe(Entity<NumobComponent> mob)
    {
        var ai = mob.Comp;
        _text.Clear();
        _text.Append(ai.ActiveFamily?.Id ?? "-");

        if (ai.ActiveTraits.Count > 0)
            _text.Append("  ").AppendJoin('+', ai.ActiveTraits);

        var state = false;

        if (!HasComp<ActiveNPCComponent>(mob))
            AppendState(ref state, Loc.GetString("numob-debug-asleep"));

        if (TryComp<MobWaryComponent>(mob, out var wary))
            AppendState(ref state, Loc.GetString("numob-debug-wary", ("state", wary.State.ToString())));

        if (TryComp<MobMoraleComponent>(mob, out var morale))
        {
            AppendState(ref state,
                Loc.GetString("numob-debug-morale",
                    ("state", morale.State.ToString()),
                    ("morale", morale.Morale.ToString("F2")),
                    ("suppression", _moraleSystem.GetSuppression(mob).ToString("F2"))));

            if (morale.LastStand)
                AppendState(ref state, Loc.GetString("numob-debug-last-stand"));
        }

        if (TryComp<MobDormantComponent>(mob, out var dormant))
        {
            AppendState(ref state,
                Loc.GetString(dormant.Returning ? "numob-debug-returning"
                    : dormant.Awake ? "numob-debug-awake"
                    : "numob-debug-dormant"));
        }

        var now = _timing.CurTime;
        AppendPlan(mob);

        if (TryComp<MobSensesComponent>(mob, out var senses))
        {
            if (senses.Hostile is { } hostile && Exists(hostile))
            {
                var seen = senses.HostileVisible ? "numob-debug-target-seen" : "numob-debug-target-hidden";
                AppendLine(Loc.GetString(seen,
                    ("name", Name(hostile)),
                    ("distance", senses.HostileDistance.ToString("F1"))));
            }

            if (TryComp<MobHiveComponent>(mob, out var body) && _hive.TryGetHive(mob, out var hive))
            {
                var task = body.Withdrawing ? "numob-debug-hive-withdrawing"
                    : body.SentAt != null ? "numob-debug-hive-sent"
                    : now < body.ScoutUntil ? "numob-debug-hive-scout"
                    : senses.Hostile != null ? "numob-debug-hive-fighting"
                    : "numob-debug-hive-held";
                AppendLine(Loc.GetString("numob-debug-hive",
                    ("id", hive.Id),
                    ("bodies", hive.Members.Count),
                    ("committed", hive.Committed),
                    ("known", hive.Known.Count),
                    ("mode", hive.Mode.ToString()),
                    ("task", Loc.GetString(task))));
            }

            if (TryComp<MobCommsComponent>(mob, out var comms))
            {
                if (comms.Pending != null || now - comms.LastReport < ReportShown
                    && comms.LastReport > TimeSpan.Zero)
                    AppendLine(Loc.GetString("numob-debug-comms-report"));
                else if (_comms.IsResponding(comms, senses, now))
                    AppendLine(Loc.GetString("numob-debug-comms-responding"));
                else if (now < senses.BracedUntil)
                    AppendLine(Loc.GetString("numob-debug-comms-braced"));
            }

            if (now < senses.AlertUntil)
            {
                AppendLine(Loc.GetString("numob-debug-alert",
                    ("kind", senses.AlertKind.ToString()),
                    ("seconds", (senses.AlertUntil - now).TotalSeconds.ToString("F0"))));
            }

            if (now < senses.TenseUntil)
                AppendLine(Loc.GetString("numob-debug-tense",
                    ("seconds", (senses.TenseUntil - now).TotalSeconds.ToString("F0"))));

            if (senses.Awareness.Count > 0)
            {
                AppendLine(Loc.GetString("numob-debug-noticing",
                    ("awareness", senses.Awareness.Values.Max().ToString("F2"))));
            }

            if (now < senses.NextRetreatSearch)
            {
                AppendLine(Loc.GetString("numob-debug-no-back-off",
                    ("seconds", (senses.NextRetreatSearch - now).TotalSeconds.ToString("F1"))));
            }
        }

        if (_gun.TryGetGun(mob, out var gun))
        {
            var count = new GetAmmoCountEvent();
            RaiseLocalEvent(gun.Owner, ref count);
            AppendLine(Loc.GetString("numob-debug-gun",
                ("name", Name(gun.Owner)),
                ("count", count.Count),
                ("capacity", count.Capacity),
                ("class", _ai.GetGunClass(gun.Owner).ToString())));

            if (TryComp<MobInventoryComponent>(mob, out var carried) && carried.MostReserve > 0)
            {
                _text.Append(' ').Append(Loc.GetString("numob-debug-ammo",
                    ("reserve", carried.Reserve),
                    ("most", carried.MostReserve),
                    ("state", carried.AmmoState.ToString())));
            }

            if (_inventory.IsDry(mob, false))
                _text.Append(' ').Append(Loc.GetString("numob-debug-dry"));

            if (_aim.IsBlocked(mob))
                _text.Append(' ').Append(Loc.GetString("numob-debug-blocked"));
        }

        if (TryComp<MobCoverComponent>(mob, out var cover))
        {
            if (now < cover.DuckUntil)
            {
                AppendLine(Loc.GetString("numob-debug-ducking",
                    ("seconds", (cover.DuckUntil - now).TotalSeconds.ToString("F1"))));
            }
            else if (now < cover.NoCoverUntil)
                AppendLine(Loc.GetString("numob-debug-no-cover"));
        }

        if (_squadSystem.TryGetGroup(mob, out var group) && TryComp<MobSquadComponent>(mob, out var member))
        {
            AppendLine(Loc.GetString("numob-debug-squad",
                ("id", group.Id),
                ("count", group.Members.Count),
                ("role", member.Role.ToString()),
                ("confidence", group.Confidence.ToString("F2"))));

            if (group.Retreating)
                _text.Append(' ').Append(Loc.GetString("numob-debug-retreating"));

            if (group.Surrendered)
                _text.Append(' ').Append(Loc.GetString("numob-debug-surrendered"));
            else if (group.Routing)
                _text.Append(' ').Append(Loc.GetString("numob-debug-routing"));
        }

        if (TryComp<MobSquadComponent>(mob, out var squad) && squad.SlotTarget != null && now < squad.SlotUntil)
        {
            AppendLine(Loc.GetString("numob-debug-slot",
                ("seconds", (squad.SlotUntil - now).TotalSeconds.ToString("F1"))));
        }

        if (TryComp<MobOrderComponent>(mob, out var order) && now < order.Until)
            AppendLine(Loc.GetString("numob-debug-order", ("kind", order.Kind.ToString())));

        if (TryComp<MobAreaComponent>(mob, out var area))
        {
            AppendLine(Loc.GetString("numob-debug-area",
                ("left", area.Box.Left.ToString("F0")),
                ("bottom", area.Box.Bottom.ToString("F0")),
                ("right", area.Box.Right.ToString("F0")),
                ("top", area.Box.Top.ToString("F0"))));
        }

        for (var i = 1; i <= Lines; i++)
        {
            var decision = ai.Log[(ai.LogNext - i + ai.Log.Length) % ai.Log.Length];
            if (decision.Kind == MobDecisionKind.None)
                break;

            var age = (_timing.CurTime - decision.At).TotalSeconds;
            _text.Append('\n').Append($"{decision.Kind,-15}{decision.Score,6:F2}{age,7:F1}s");
        }

        return _text.ToString();
    }

    /// <summary>Appends the mob's top compound task and current operator.</summary>
    private void AppendPlan(EntityUid mob)
    {
        if (!TryComp<HTNComponent>(mob, out var htn) || htn.Plan is not { } plan)
            return;

        var task = plan.CurrentOperator.GetType().Name.Replace("Operator", string.Empty);
        if (plan.BranchTraversalRecord.Count > 0
            && _proto.TryIndex<HTNCompoundPrototype>(htn.RootTask.Task, out var root)
            && plan.BranchTraversalRecord[0] < root.Branches.Count
            && root.Branches[plan.BranchTraversalRecord[0]].Tasks is { Count: > 0 } tasks
            && tasks[0] is HTNCompoundTask compound)
        {
            task = $"{compound.Task.Replace("WGNumob", string.Empty).Replace("Compound", string.Empty)} > {task}";
        }

        AppendLine(Loc.GetString("numob-debug-doing", ("task", task)));
    }

    private void AppendLine(string text)
    {
        _text.Append('\n').Append(text);
    }

    private void AppendState(ref bool any, string text)
    {
        _text.Append(any ? "  " : "\n").Append(text);
        any = true;
    }
}
