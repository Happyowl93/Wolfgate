using System.Linq;
using Content.Shared._Common.Consent;
using Content.Shared._WG.CCVar;
using Content.Shared._WG.Genitals;
using Content.Shared._WG.Genitals.Components;
using Content.Shared._WG.Genitals.Systems;
using Content.Shared._WG.Intimacy;
using Content.Shared.ActionBlocker;
using Content.Shared.GameTicking;
using Content.Shared.IdentityManagement;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Systems;
using Content.Shared.Verbs;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._WG.Intimacy;

/// <summary>Pairs consenting players and validates each invitation, action and timed effect on the server.</summary>
public sealed partial class IntimacySystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IGameTiming _time = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private SharedGenitalsSystem _genitals = default!;
    [Dependency] private GenitalConsentSystem _consent = default!;
    [Dependency] private GenitalCoverageSystem _coverage = default!;
    [Dependency] private SharedArousalSystem _arousal = default!;
    [Dependency] private MobStateSystem _mobs = default!;
    [Dependency] private ActionBlockerSystem _blocker = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private ReproductionSystem _reproduction = default!;

    /// <summary>Both players must opt in independently.</summary>
    public static readonly ProtoId<ConsentTogglePrototype> Toggle = "WGIntimacy";

    private readonly Dictionary<EntityUid, Session> _sessions = new();
    private readonly Dictionary<EntityUid, TimeSpan> _inviteAfter = new();
    private readonly Dictionary<EntityUid, TimeSpan> _recoverUntil = new();
    private int _revision;
    private TimeSpan _nextCheck;

    private sealed record Participant(EntityUid Body, ICommonSession Player);

    /// <summary>Only the other participant may accept the current proposer's request.</summary>
    private sealed class Session(Participant first, Participant second)
    {
        public readonly Participant First = first;
        public readonly Participant Second = second;
        public Participant Proposer = first;
        public int Revision;
        public int FirstRevision;
        public IntimacyPhase Phase;
        public IntimacyActionPrototype? Action;
        public TimeSpan Deadline;
        public TimeSpan NextEffect;
        public TimeSpan NextInput;
        public bool Solo => First.Body == Second.Body;
        public Participant Other(Participant who) => who == First ? Second : First;
    }

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<GenitalsComponent, GetVerbsEvent<InteractionVerb>>(OnVerbs);
        SubscribeNetworkEvent<IntimacyRequest>(OnRequest);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ =>
        {
            _sessions.Clear();
            _inviteAfter.Clear();
            _recoverUntil.Clear();
        });
        Subs.CVar(_cfg, WolfgateCVars.NsfwEnabled, OnFlag);
        Subs.CVar(_cfg, WolfgateCVars.AnatomyEnabled, OnFlag);
        Subs.CVar(_cfg, WolfgateCVars.IntimacyEnabled, OnFlag);
        Subs.CVar(_cfg, WolfgateCVars.ClimaxEnabled, OnFlag);
        Subs.CVar(_cfg, WolfgateCVars.ReproductionEnabled, OnFlag);
    }

    private void OnFlag(bool enabled)
    {
        if (enabled)
            return;

        foreach (var session in _sessions.Values.Distinct().ToArray())
            End(session);
    }

    /// <summary>Strict opt-in, adult character, live player and conscious body are all required.</summary>
    public bool Eligible(EntityUid body)
    {
        return _cfg.GetCVar(WolfgateCVars.IntimacyEnabled) && _genitals.AnatomyEnabled
            && !TerminatingOrDeleted(body) && _genitals.IsAdult(body) && _genitals.IsEligible(body)
            && HasComp<GenitalsComponent>(body) && _mobs.IsAlive(body)
            && _consent.TargetConsents(body) && _consent.HasStrictConsent(body, Toggle)
            && _blocker.CanConsciouslyPerformAction(body);
    }

    private bool CanPair(EntityUid a, EntityUid b)
    {
        return Eligible(a) && (a == b || Eligible(b) && _blocker.CanInteract(a, b)
            && _blocker.CanInteract(b, a) && _interaction.InRangeUnobstructed(a, b, 1.5f, popup: false));
    }

    private void OnVerbs(Entity<GenitalsComponent> ent, ref GetVerbsEvent<InteractionVerb> args)
    {
        var user = args.User;
        var target = ent.Owner;
        if (!args.CanAccess || !args.CanInteract || !CanPair(user, target)
            || !HasComp<ActorComponent>(user) || !HasComp<ActorComponent>(target))
            return;

        args.Verbs.Add(new InteractionVerb
        {
            Text = Loc.GetString(user == target ? "wg-intimacy-self" : "wg-intimacy-verb"),
            Act = () => Invite(user, target),
        });
    }

    /// <summary>Bind the invitation to both bodies and both current connections.</summary>
    private void Invite(EntityUid user, EntityUid target)
    {
        var now = _time.CurTime;
        if (_sessions.ContainsKey(user) || _sessions.ContainsKey(target)
            || user != target && (_inviteAfter.GetValueOrDefault(user) > now || _inviteAfter.GetValueOrDefault(target) > now)
            || !CanPair(user, target) || !TryComp<ActorComponent>(user, out var a)
            || !TryComp<ActorComponent>(target, out var b))
            return;

        var session = new Session(new(user, a.PlayerSession), new(target, b.PlayerSession));
        _sessions[user] = _sessions[target] = session;
        if (!session.Solo)
            _inviteAfter[user] = _inviteAfter[target] = now + TimeSpan.FromSeconds(15);

        SetPhase(session, session.Solo ? IntimacyPhase.Idle : IntimacyPhase.Invitation);
    }

    private bool Valid(Session s)
    {
        return s.First.Player.AttachedEntity == s.First.Body && s.Second.Player.AttachedEntity == s.Second.Body
            && CanPair(s.First.Body, s.Second.Body);
    }

    private bool Accessible(EntityUid body)
    {
        var anatomy = Comp<GenitalsComponent>(body);
        var coverage = _coverage.GetCoverage((body, anatomy, null));
        return ((coverage.Clothing | coverage.Undergarments) & GenitalRegion.Groin) == 0
            && (anatomy.HasExternalOrgan(GenitalSlot.Penis) || anatomy.HasExternalOrgan(GenitalSlot.Vagina));
    }

    private bool Available(Session s, IntimacyActionPrototype action)
    {
        return (!s.Solo || action.Solo)
            && (!action.Intimate || Accessible(s.First.Body) && Accessible(s.Second.Body));
    }

    private bool CanClimax(Session s, Participant who)
    {
        return _cfg.GetCVar(WolfgateCVars.ClimaxEnabled) && s.Action is { Intimate: true }
            && _recoverUntil.GetValueOrDefault(who.Body) <= _time.CurTime
            && Comp<GenitalsComponent>(who.Body).Arousal == SharedArousalSystem.MaxArousal;
    }

    private bool CanConceive(Session s, Participant who)
    {
        return !s.Solo && CanClimax(s, who) && _reproduction.CanConceive(who.Body, s.Other(who).Body);
    }

    /// <summary>Reject stale accepts even when the same players immediately start another action.</summary>
    private void OnRequest(IntimacyRequest ev, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is not { } body || !_sessions.TryGetValue(body, out var s))
            return;

        var who = body == s.First.Body ? s.First : s.Second;
        if (who.Player != args.SenderSession)
            return;

        if (ev.Revision < s.FirstRevision || ev.Revision > s.Revision)
            return;

        if (!Valid(s) || _time.CurTime >= s.Deadline || ev.Command == IntimacyCommand.End)
        {
            End(s);
            return;
        }

        if (ev.Revision != s.Revision)
            return;

        if (s.Action != null && !Available(s, s.Action))
        {
            SetPhase(s, IntimacyPhase.Idle);
            return;
        }

        switch (ev.Command)
        {
            case IntimacyCommand.Accept when who != s.Proposer:
                if (s.Phase == IntimacyPhase.Invitation)
                    SetPhase(s, IntimacyPhase.Idle);
                else if (s.Phase == IntimacyPhase.Proposal)
                    SetPhase(s, IntimacyPhase.Active);
                else if (s.Phase == IntimacyPhase.Pregnancy && CanConceive(s, s.Proposer))
                {
                    if (_reproduction.AllowsRoute(s.Proposer.Body, who.Body, ev.Route))
                        Finish(s, s.Proposer, ev.Route);
                }
                break;
            case IntimacyCommand.Stop when s.Phase is IntimacyPhase.Proposal or IntimacyPhase.Active or IntimacyPhase.Pregnancy:
                SetPhase(s, IntimacyPhase.Idle);
                break;
            case IntimacyCommand.Propose when s.Phase == IntimacyPhase.Idle:
                if (_time.CurTime < s.NextInput || ev.Action is not { Length: > 0 and <= 64 } id
                    || !_proto.TryIndex<IntimacyActionPrototype>(id, out var action) || !Available(s, action))
                    return;

                s.NextInput = _time.CurTime + TimeSpan.FromSeconds(2);
                s.Action = action;
                s.Proposer = who;
                SetPhase(s, s.Solo ? IntimacyPhase.Active : IntimacyPhase.Proposal);
                break;
            case IntimacyCommand.Climax when s.Phase == IntimacyPhase.Active && CanClimax(s, who):
                Finish(s, who);
                break;
            case IntimacyCommand.RequestPregnancy when s.Phase == IntimacyPhase.Active && CanConceive(s, who):
                s.Proposer = who;
                SetPhase(s, IntimacyPhase.Pregnancy);
                break;
            case IntimacyCommand.ClearPregnancy when s.Solo && s.Phase == IntimacyPhase.Idle:
                if (_reproduction.Clear(body))
                    SetPhase(s, IntimacyPhase.Idle, who, "wg-intimacy-cleared");
                break;
        }
    }

    /// <summary>Resolve once, after a fresh check of the actor and any requested outcome.</summary>
    private void Finish(Session s, Participant who, ConceptionRoute route = ConceptionRoute.None)
    {
        var body = who.Body;
        var anatomy = Comp<GenitalsComponent>(body);
        var ejaculated = anatomy.HasExternalOrgan(GenitalSlot.Penis) && anatomy.Testicles != null
            && (anatomy.Lost & GenitalSlotFlags.Testicles) == 0;
        if (!_arousal.SetArousal((body, anatomy), 0))
            return;

        _recoverUntil[body] = _time.CurTime + TimeSpan.FromSeconds(15);
        var outcome = "wg-intimacy-complete";
        if (route != ConceptionRoute.None && ejaculated)
            outcome = _reproduction.Conceive(body, s.Other(who).Body, route)
                ? "wg-intimacy-conceived" : "wg-intimacy-missed";

        SetPhase(s, IntimacyPhase.Idle, who, ejaculated ? "wg-intimacy-ejaculation" : "wg-intimacy-finished", outcome);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = _time.CurTime;
        if (_sessions.Count == 0 || now < _nextCheck)
            return;

        _nextCheck = now + TimeSpan.FromSeconds(0.2);
        foreach (var s in _sessions.Values.Distinct().ToArray())
        {
            if (!Valid(s) || now >= s.Deadline)
            {
                End(s);
                continue;
            }

            if (s.Action != null && !Available(s, s.Action)
                || s.Phase == IntimacyPhase.Pregnancy && !CanConceive(s, s.Proposer))
            {
                SetPhase(s, IntimacyPhase.Idle);
                continue;
            }

            if (now < s.NextEffect)
                continue;

            s.NextEffect = now + TimeSpan.FromSeconds(1);
            if (s.Phase == IntimacyPhase.Active && s.Action is { Gain: > 0 } action)
            {
                Gain(s.First, s.Second, action.Gain);
                if (!s.Solo)
                    Gain(s.Second, s.First, action.Gain);
            }

            if (s.Phase is IntimacyPhase.Idle or IntimacyPhase.Active)
                Publish(s);
        }
    }

    private void Gain(Participant who, Participant source, int gain)
    {
        if (_recoverUntil.GetValueOrDefault(who.Body) <= _time.CurTime)
            _arousal.TryAdjustArousal((who.Body, null), gain, Toggle, source.Body);
    }

    private void End(Session s)
    {
        _sessions.Remove(s.First.Body);
        _sessions.Remove(s.Second.Body);
        SetPhase(s, IntimacyPhase.Closed);
    }

    private void SetPhase(Session s, IntimacyPhase phase, Participant? actor = null, string? notice = null, string? other = null)
    {
        s.Revision = ++_revision;
        if (s.FirstRevision == 0)
            s.FirstRevision = s.Revision;

        s.Phase = phase;
        if (phase == IntimacyPhase.Idle)
            s.Action = null;

        var duration = phase switch
        {
            IntimacyPhase.Idle => 120,
            IntimacyPhase.Active => 60,
            _ => 30,
        };
        s.Deadline = _time.CurTime + TimeSpan.FromSeconds(duration);
        s.NextEffect = _time.CurTime + TimeSpan.FromSeconds(1);
        Publish(s, actor, notice, other);
    }

    private void Publish(Session s, Participant? actor = null, string? notice = null, string? other = null)
    {
        Send(s, s.First, s.First == actor ? notice : other);
        if (!s.Solo)
            Send(s, s.Second, s.Second == actor ? notice : other);
    }

    /// <summary>Send only the viewer's own physiology. Keep the panel out of replay events.</summary>
    private void Send(Session s, Participant who, string? notice)
    {
        if (who.Player.Status != SessionStatus.InGame)
            return;

        var view = new IntimacyView { Revision = s.Revision, Phase = s.Phase };
        if (s.Phase != IntimacyPhase.Closed)
        {
            view.Partner = Identity.Name(s.Other(who).Body, EntityManager, who.Body);
            view.Solo = s.Solo;
            view.CanAccept = who != s.Proposer;
            view.Arousal = Comp<GenitalsComponent>(who.Body).Arousal;
            view.Action = s.Action?.ID;
            view.Notice = notice;
            view.PregnancyStage = _reproduction.Stage(who.Body);
            if (s.Phase == IntimacyPhase.Pregnancy && view.CanAccept)
            {
                view.Routes = _reproduction.AvailableRoutes(s.Proposer.Body, who.Body);
                view.Chance = Comp<GenitalsComponent>(who.Body).SourceProfile?.PregnancyChance ?? 0;
            }
            if (s.Phase == IntimacyPhase.Idle)
                view.Choices = _proto.EnumeratePrototypes<IntimacyActionPrototype>()
                    .Where(a => Available(s, a)).OrderBy(a => a.Gain).Select(a => a.ID).ToArray();
            if (s.Phase == IntimacyPhase.Active)
            {
                view.CanClimax = CanClimax(s, who);
                view.CanRequestPregnancy = CanConceive(s, who);
            }
        }

        RaiseNetworkEvent(view, Filter.SinglePlayer(who.Player), recordReplay: false);
    }
}
