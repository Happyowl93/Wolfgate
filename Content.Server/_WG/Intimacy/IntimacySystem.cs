using System.Linq;
using Content.Server.Nutrition.EntitySystems;
using Content.Shared._Common.Consent;
using Content.Shared._WG.CCVar;
using Content.Shared._WG.Genitals;
using Content.Shared._WG.Genitals.Components;
using Content.Shared._WG.Genitals.Systems;
using Content.Shared._WG.Intimacy;
using Content.Shared.ActionBlocker;
using Content.Shared.CombatMode;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.GameTicking;
using Content.Shared.IdentityManagement;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Systems;
using Content.Shared.Verbs;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Dynamics.Joints;
using Robust.Shared.Physics.Systems;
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
    [Dependency] private StaminaSystem _stamina = default!;
    [Dependency] private MobStateSystem _mobs = default!;
    [Dependency] private ActionBlockerSystem _blocker = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private ReproductionSystem _reproduction = default!;

    [Dependency] private FoodSystem _food = default!;
    [Dependency] private SharedJointSystem _joints = default!;
    [Dependency] private IntimacyFluidSystem _fluids = default!;
    [Dependency] private SharedCombatModeSystem _combat = default!;

    /// <summary>Both players must opt in independently.</summary>
    public static readonly ProtoId<ConsentTogglePrototype> Toggle = "WGIntimacy";

    private readonly Dictionary<EntityUid, Session> _sessions = new();
    private readonly Dictionary<EntityUid, TimeSpan> _inviteAfter = new();
    private readonly Dictionary<EntityUid, TimeSpan> _recoverUntil = new();
    private int _revision;
    private TimeSpan _nextCheck;

    private sealed record Participant(EntityUid Body, ICommonSession Player)
    {
        public readonly HashSet<IntimacyGroup> Blocked = new();
        public int GainRemainder;
        public bool Discreet;
        public bool SkipKnot;
        public bool Touch;
        public TimeSpan NextVoice;
        public TimeSpan NextReaction;
        public bool OpeningReaction;
        public bool AlternateEmote;
        public string? PendingReaction;
        public string? PartnerEmote;
        public readonly Queue<string> Recent = new();
        public bool Paused;
    }

    /// <summary>Only the other participant may accept the current proposer's request.</summary>
    private sealed class Session(Participant first, Participant second)
    {
        public readonly Participant First = first;
        public readonly Participant Second = second;
        public Participant Proposer = first;
        public Participant Initiator = first;
        public DistanceJoint? Joint;
        public int KnotSeconds;
        public bool Deposit;
        public bool Face;
        public bool Discreet => First.Discreet || Second.Discreet;
        public bool Paused => First.Paused || Second.Paused;
        public PairPose Stance;
        public bool Embrace;
        public Participant? Arranging;
        public PairPose ProposedStance;
        public bool ProposedEmbrace;
        public Participant? Tuning;
        public InteractionPace ProposedPace;
        public InteractionIntensity ProposedIntensity;
        public TimeSpan TuneUntil;
        public TimeSpan NextTune;
        public TimeSpan NextReaction;
        public GenitalSlotFlags Focus;
        public GenitalSlotFlags PartnerFocus;
        public ConceptionRoute OfferedRoute;
        public TimeSpan NextCue;
        public EggPlan Eggs;
        public int Revision;
        public int FirstRevision;
        public IntimacyPhase Phase;
        public IntimacyActionPrototype? Action;
        public InteractionPace Pace;
        public InteractionIntensity Intensity;
        public TimeSpan Period => Phase == IntimacyPhase.Active
            ? TimeSpan.FromMilliseconds(Action!.Interval(Pace))
            : TimeSpan.FromSeconds(1);
        public TimeSpan Deadline;
        public TimeSpan NextEffect;
        public TimeSpan NextInput;
        public TimeSpan Started;
        public TimeSpan NextPosition;
        public bool Solo => First.Body == Second.Body;
        public Participant Other(Participant who) => who == First ? Second : First;
    }

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<GenitalsComponent, GetVerbsEvent<InteractionVerb>>(OnVerbs);
        SubscribeNetworkEvent<IntimacyRequest>(OnRequest);
        InitializeAphrodisiacs();
        InitializeGear();
        SubscribeLocalEvent<GenitalsComponent, DamageChangedEvent>(OnDamage);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ =>
        {
            foreach (var session in _sessions.Values.Distinct())
                Detach(session);

            _sessions.Clear();
            _inviteAfter.Clear();
            _recoverUntil.Clear();
            _drinks.Clear();
            _nextOffer.Clear();
        });
        Subs.CVar(_cfg, WolfgateCVars.NsfwEnabled, OnFlag);
        Subs.CVar(_cfg, WolfgateCVars.AnatomyEnabled, OnFlag);
        Subs.CVar(_cfg, WolfgateCVars.IntimacyEnabled, OnFlag);
        Subs.CVar(_cfg, WolfgateCVars.IntimacyPositions, OnFlag);
        Subs.CVar(_cfg, WolfgateCVars.IntimacyPhysiology, OnFlag);
        Subs.CVar(_cfg, WolfgateCVars.IntimacyReactions, OnFlag);
        Subs.CVar(_cfg, WolfgateCVars.IntimacySpecies, OnFlag);
        Subs.CVar(_cfg, WolfgateCVars.IntimacyPairing, OnFlag);
        Subs.CVar(_cfg, WolfgateCVars.IntimacyContinuity, OnFlag);
        Subs.CVar(_cfg, WolfgateCVars.ClimaxEnabled, OnFlag);
        Subs.CVar(_cfg, WolfgateCVars.ReproductionEnabled, OnFlag);
        Subs.CVar(_cfg, WolfgateCVars.KnottingEnabled, OnFlag);
        Subs.CVar(_cfg, WolfgateCVars.IntimacyFluids, OnFlag);
    }

    private void OnDamage(Entity<GenitalsComponent> body, ref DamageChangedEvent args)
    {
        if (!args.DamageIncreased || args.Origin is not { } attacker || attacker == body.Owner)
            return;

        if (_sessions.TryGetValue(body.Owner, out var session))
            End(session);
        if (_drinks.TryGetValue(body.Owner, out var drink))
            StopDrink(body.Owner, drink);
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
            && !_combat.IsInCombatMode(body) && _blocker.CanConsciouslyPerformAction(body);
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

    private bool Accessible(EntityUid body, ContactSite site)
    {
        if (site == ContactSite.None)
            return true;
        if (site == ContactSite.Mouth)
            return !_food.IsMouthBlocked(body);
        if (site >= ContactSite.Ears)
            return HasFeature(body, site);
        if (site != ContactSite.Chest && Locked(body))
            return false;

        var anatomy = Comp<GenitalsComponent>(body);
        var coverage = _coverage.GetCoverage((body, anatomy, null));
        var region = site == ContactSite.Chest
            ? _coverage.GetRegion((body, anatomy), GenitalSlot.Breasts) : GenitalRegion.Groin;
        if (((coverage.Clothing | coverage.Undergarments) & region) != 0)
            return false;

        return site switch
        {
            ContactSite.Chest => anatomy.HasExternalOrgan(GenitalSlot.Breasts),
            ContactSite.Groin => anatomy.HasExternalOrgan(GenitalSlot.Penis) || anatomy.HasExternalOrgan(GenitalSlot.Vagina),
            ContactSite.Penis => anatomy.HasExternalOrgan(GenitalSlot.Penis),
            ContactSite.Vagina => anatomy.HasExternalOrgan(GenitalSlot.Vagina),
            ContactSite.Rear => true,
            _ => false,
        };
    }

    /// <summary>Actions are directional. The player requesting an outcome may differ from the initiator.</summary>
    internal bool Available(EntityUid source, EntityUid target, IntimacyActionPrototype action)
    {
        return (source != target || action.Solo)
            && (action.Group != IntimacyGroup.Aftercare || Continuity)
            && (!action.SpeciesAction || SpeciesEnabled)
            && Fits(source, target, action.Stance) && PoseMatches(source, target, action.Pose)
            && GearMatches(source, target, action.Gear) && Accessible(source, action.Source)
            && Accessible(target, action.Target);
    }

    /// <summary>Apply the recipient's session boundaries to discovery and incoming requests.</summary>
    private bool MayPropose(Session s, Participant who, IntimacyActionPrototype action)
    {
        var recipient = s.Other(who);
        return (action.Stance != PairPose.Embrace || CanHold(s, action.Stance))
            && !recipient.Blocked.Contains(action.Group) && Available(who.Body, recipient.Body, action);
    }

    private bool CanClimax(Session s, Participant who)
    {
        return _cfg.GetCVar(WolfgateCVars.ClimaxEnabled) && s.Action is { Intimate: true }
            && _recoverUntil.GetValueOrDefault(who.Body) <= _time.CurTime
            && Accessible(who.Body, ContactSite.Groin)
            && Comp<GenitalsComponent>(who.Body).Arousal == SharedArousalSystem.MaxArousal;
    }

    private bool Ejaculates(EntityUid body) =>
        IntimacyFluidSystem.Production(Comp<GenitalsComponent>(body)).Units > 0;

    private ConceptionRoute Routes(Session s, Participant who)
    {
        if (s.Solo || s.Other(who).Blocked.Contains(IntimacyGroup.Internal) || !CanClimax(s, who) || s.Action == null)
            return ConceptionRoute.None;

        var allowed = _reproduction.AvailableRoutes(who.Body, s.Other(who).Body);
        if (s.Action.Route != ConceptionRoute.None && (s.Initiator == who) != s.Action.Reverse)
            return allowed & s.Action.Route;

        // Preserve the original recipient-selected route for mutual intimate contact.
        return s.Action is { Source: ContactSite.Groin, Target: ContactSite.Groin }
            ? allowed : ConceptionRoute.None;
    }

    private bool CanDeposit(Session s, Participant who)
    {
        return Ejaculates(who.Body) && _fluids.CanDeposit(who.Body, s.Other(who).Body);
    }

    /// <summary>The offer fixes the duration. Never add attachment or a deposit after the recipient saw the prompt.</summary>
    private void Offer(Session s, Participant who, IntimacyPhase phase)
    {
        s.Proposer = who;
        s.KnotSeconds = phase != IntimacyPhase.External && WantsKnot(s, who)
            ? KnotDuration(who.Body, s.Other(who).Body) : 0;
        s.Deposit = CanDeposit(s, who);
        s.Eggs = phase == IntimacyPhase.Pregnancy ? _reproduction.Plan(s.Other(who).Body) : default;
        SetPhase(s, phase);
    }

    private bool StillAvailable(Session s)
    {
        if (s.Phase == IntimacyPhase.Active && !Fits(s.Initiator.Body, s.Other(s.Initiator).Body, s.Stance))
            return false;
        if (s.Action != null && (!Available(s.Initiator.Body, s.Other(s.Initiator).Body, s.Action)
            || !ValidFocus(s.Initiator.Body, s.Focus) || !ValidFocus(s.Other(s.Initiator).Body, s.PartnerFocus)))
            return false;

        var source = s.Proposer;
        if (s.KnotSeconds > 0 && (!CanKnot(source.Body, s.Other(source).Body)
            || s.KnotSeconds > KnotDuration(source.Body, s.Other(source).Body)))
            return false;
        if (s.Phase != IntimacyPhase.Attached && s.Deposit && !CanDeposit(s, source))
            return false;

        return s.Phase switch
        {
            IntimacyPhase.Internal => CanFinishInside(s, source, s.OfferedRoute),
            IntimacyPhase.External => s.Deposit && CanClimax(s, source)
                && (!s.Face || Accessible(s.Other(source).Body, ContactSite.Mouth)),
            IntimacyPhase.Pregnancy => Routes(s, source) != ConceptionRoute.None
                && s.Eggs == _reproduction.Plan(s.Other(source).Body),
            IntimacyPhase.Attached => s.Joint != null && HasJoint(s.Joint),
            _ => true,
        };
    }

    private InteractionPhysiology Settings(EntityUid uid) => _cfg.GetCVar(WolfgateCVars.IntimacyPhysiology)
        ? Comp<GenitalsComponent>(uid).SourceProfile?.Physiology.Normalized() ?? new InteractionPhysiology()
        : new InteractionPhysiology();

    /// <summary>The shortest nonzero limit wins, including the server maximum.</summary>
    internal int KnotDuration(EntityUid source, EntityUid target)
    {
        var limit = Math.Clamp(_cfg.GetCVar(WolfgateCVars.KnottingSeconds), 1, 300);
        var first = Settings(source).KnotSeconds;
        var second = Settings(target).KnotSeconds;
        return Math.Min(limit, Math.Min(first == 0 ? limit : first, second == 0 ? limit : second));
    }

    private bool CanKnot(EntityUid source, EntityUid target)
    {
        return source != target && WolfgateCVars.AllowsClimax(_cfg) && _cfg.GetCVar(WolfgateCVars.KnottingEnabled)
            && Comp<GenitalsComponent>(source).SourceProfile?.CanKnot == true
            && Comp<GenitalsComponent>(target).SourceProfile?.CanBeKnotted == true
            && Accessible(source, ContactSite.Penis) && HasComp<PhysicsComponent>(source) && HasComp<PhysicsComponent>(target)
            && Transform(source).MapID != MapId.Nullspace && Transform(source).MapID == Transform(target).MapID;
    }

    /// <summary>A short distance limit allows moving together without parenting either body to the other.</summary>
    private DistanceJoint Attach(EntityUid source, EntityUid target)
    {
        var joint = _joints.CreateDistanceJoint(source, target, minimumDistance: 0.1f);
        joint.MinLength = 0f;
        joint.MaxLength = 0.85f;
        joint.Length = 0.85f;
        joint.Stiffness = 0f;
        joint.Damping = 0f;
        return joint;
    }

    private bool HasJoint(DistanceJoint joint)
    {
        return TryComp<JointComponent>(joint.BodyAUid, out var joints)
            && joints.GetJoints.TryGetValue(joint.ID, out var existing) && existing == joint;
    }

    private void Detach(Session s)
    {
        if (s.Joint is { } joint && HasJoint(joint))
            _joints.RemoveJoint(joint);
        s.Joint = null;
    }

    private void OnRequest(IntimacyRequest ev, EntitySessionEventArgs args) => Handle(args.SenderSession, ev);

    /// <summary>Reject stale accepts even when the same players immediately start another action.</summary>
    internal void Handle(ICommonSession sender, IntimacyRequest ev)
    {
        if (sender.AttachedEntity is not { } body || !_sessions.TryGetValue(body, out var s))
            return;

        var who = body == s.First.Body ? s.First : s.Second;
        if (who.Player != sender)
            return;

        if (ev.Revision < s.FirstRevision || ev.Revision > s.Revision)
            return;

        if (!Valid(s) || _time.CurTime >= s.Deadline || ev.Command == IntimacyCommand.End)
        {
            End(s);
            return;
        }

        if (ev.Revision != s.Revision && ev.Command != IntimacyCommand.Stop)
            return;

        if (!StillAvailable(s))
        {
            SetPhase(s, IntimacyPhase.Idle);
            return;
        }

        if (s.Paused && ev.Command is not (IntimacyCommand.Pause or IntimacyCommand.Resume
            or IntimacyCommand.Stop or IntimacyCommand.Discreet))
            return;

        switch (ev.Command)
        {
            case IntimacyCommand.Pause or IntimacyCommand.Resume when Continuity && s.Phase == IntimacyPhase.Active:
                if (who.Paused != (ev.Command == IntimacyCommand.Pause))
                {
                    who.Paused = !who.Paused;
                    InterruptRhythm(s);
                }
                break;
            case IntimacyCommand.Arrange or IntimacyCommand.AgreePose or IntimacyCommand.RejectPose
                when Pairing && s.Phase == IntimacyPhase.Active:
                Arrange(s, who, ev);
                break;
            case IntimacyCommand.Tune or IntimacyCommand.AcceptTune or IntimacyCommand.RejectTune
                when s.Phase == IntimacyPhase.Active && s.Arranging == null && s.Action is { Gain: > 0 }:
                Tune(s, who, ev);
                break;
            case IntimacyCommand.Discreet when s.Phase is IntimacyPhase.Active or IntimacyPhase.Idle or IntimacyPhase.Attached:
                who.Discreet = !who.Discreet;
                Refresh(s);
                break;
            case IntimacyCommand.ToggleKnot when s.Phase == IntimacyPhase.Active && CanSwitchKnot(s, who):
                who.SkipKnot = !who.SkipKnot;
                Refresh(s);
                break;
            case IntimacyCommand.AttachedTouch or IntimacyCommand.AttachedRest when s.Phase == IntimacyPhase.Attached:
                if (!s.Other(who).Blocked.Contains(IntimacyGroup.Affection))
                {
                    who.Touch = ev.Command == IntimacyCommand.AttachedTouch;
                    Refresh(s);
                }
                break;
            case IntimacyCommand.Craft or IntimacyCommand.Lock or IntimacyCommand.Unlock
                or IntimacyCommand.UnlockPartner or IntimacyCommand.SafetyRelease
                when s.Phase == IntimacyPhase.Idle:
                GearCommand(s, who, ev);
                break;
            case IntimacyCommand.Accept when who != s.Proposer:
                if (s.Phase == IntimacyPhase.Invitation)
                    SetPhase(s, IntimacyPhase.Idle);
                else if (s.Phase == IntimacyPhase.Proposal)
                    SetPhase(s, IntimacyPhase.Active);
                else if (s.Phase is IntimacyPhase.Internal or IntimacyPhase.External)
                    Finish(s, s.Proposer);
                else if (s.Phase == IntimacyPhase.Pregnancy && (Routes(s, s.Proposer) & ev.Route) == ev.Route
                         && _reproduction.AllowsRoute(s.Proposer.Body, who.Body, ev.Route))
                    Finish(s, s.Proposer, ev.Route);
                break;
            case IntimacyCommand.Stop when s.Phase is not (IntimacyPhase.Invitation or IntimacyPhase.Idle):
                SetPhase(s, IntimacyPhase.Idle);
                break;
            case IntimacyCommand.ToggleBoundary when !s.Solo && s.Phase == IntimacyPhase.Idle && Enum.IsDefined(ev.Group):
                if (!who.Blocked.Add(ev.Group))
                    who.Blocked.Remove(ev.Group);

                SetPhase(s, IntimacyPhase.Idle);
                break;
            case IntimacyCommand.Position when s.Phase == IntimacyPhase.Idle
                && _cfg.GetCVar(WolfgateCVars.IntimacyPositions) && _time.CurTime >= s.NextPosition:
                s.NextPosition = _time.CurTime + TimeSpan.FromSeconds(0.5);
                if (ChangePosition(body, ev.Position))
                {
                    if (Valid(s))
                        SetPhase(s, IntimacyPhase.Idle);
                    else
                        End(s);
                }
                else
                    Send(s, who, "wg-intimacy-position-failed");
                break;
            case IntimacyCommand.Propose when s.Phase == IntimacyPhase.Idle
                || Continuity && s.Phase == IntimacyPhase.Active && s.Arranging == null && s.Tuning == null
                && ev.Action != s.Action?.ID:
                if (_time.CurTime < s.NextInput || ev.Action is not { Length: > 0 and <= 64 } id
                    || !Enum.IsDefined(ev.Pace) || !Enum.IsDefined(ev.Intensity)
                    || !_proto.TryIndex<IntimacyActionPrototype>(id, out var action) || !MayPropose(s, who, action)
                    || !ChooseFocus(body, action.Source == ContactSite.Groin || s.Solo && action.Target == ContactSite.Groin,
                        ev.Focus, out var focus)
                    || !ChooseFocus(s.Other(who).Body, !s.Solo && action.Target == ContactSite.Groin,
                        ev.PartnerFocus, out var partnerFocus))
                    return;

                s.NextInput = _time.CurTime + TimeSpan.FromSeconds(2);
                s.Embrace = action.Stance == PairPose.Embrace;
                s.Stance = action.Stance;
                s.First.SkipKnot = s.Second.SkipKnot = false;
                s.Action = action;
                s.Focus = focus;
                s.PartnerFocus = partnerFocus;
                s.Pace = action.Gain > 0 ? ev.Pace : InteractionPace.Steady;
                s.Intensity = action.Gain > 0 ? ev.Intensity : InteractionIntensity.Normal;
                s.Initiator = s.Proposer = who;
                SetPhase(s, s.Solo ? IntimacyPhase.Active : IntimacyPhase.Proposal);
                break;
            case IntimacyCommand.Climax when s.Phase == IntimacyPhase.Active && CanClimax(s, who):
                Finish(s, who);
                break;
            case IntimacyCommand.SelfFace when s.Phase == IntimacyPhase.Active && CanClimax(s, who)
                && Accessible(body, ContactSite.Mouth) && _fluids.CanDeposit(body, body):
                s.Face = true;
                Finish(s, who);
                break;
            case IntimacyCommand.FinishOnFloor when s.Phase == IntimacyPhase.Active && CanClimax(s, who):
                if (_fluids.FloorUnits(body, spill: true) is > 0 and var spilled)
                    Finish(s, who, transferred: spilled, floor: true);
                else
                    Send(s, who, "wg-intimacy-floor-failed");
                break;
            case IntimacyCommand.FillVessel when s.Phase == IntimacyPhase.Active && CanClimax(s, who):
                if (Ejaculates(body) && TryGetEntity(ev.Vessel, out var vessel) && ReachableVessel(body, vessel.Value)
                    && _fluids.TransferUnits(body, vessel.Value, true) is > 0 and var transferred)
                    Finish(s, who, vessel: vessel, transferred: transferred);
                else
                    Send(s, who, "wg-intimacy-vessel-failed");
                break;
            case IntimacyCommand.RequestInternal when s.Phase == IntimacyPhase.Active:
                var requested = ev.Route == ConceptionRoute.None && (who == s.Initiator) != s.Action!.Reverse
                    ? s.Action!.Route : ev.Route;
                if (!CanFinishInside(s, who, requested))
                    return;

                s.OfferedRoute = requested;
                Offer(s, who, IntimacyPhase.Internal);
                break;
            case IntimacyCommand.RequestExternal or IntimacyCommand.RequestFace
                when s.Phase == IntimacyPhase.Active && !s.Solo && CanClimax(s, who) && CanDeposit(s, who)
                    && (ev.Command != IntimacyCommand.RequestFace || Accessible(s.Other(who).Body, ContactSite.Mouth)):
                s.Face = ev.Command == IntimacyCommand.RequestFace;
                Offer(s, who, IntimacyPhase.External);
                break;
            case IntimacyCommand.RequestPregnancy when s.Phase == IntimacyPhase.Active && Routes(s, who) != ConceptionRoute.None:
                Offer(s, who, IntimacyPhase.Pregnancy);
                break;
            case IntimacyCommand.Wipe or IntimacyCommand.ReleaseFluid or IntimacyCommand.Spill when s.Phase == IntimacyPhase.Idle:
                if (_fluids.Handle(body, ev.Command))
                {
                    if (ev.Command != IntimacyCommand.Wipe)
                        Cue(s, body, body, ev.Command == IntimacyCommand.Spill ? InteractionEffect.Spill : InteractionEffect.Release);
                    SetPhase(s, IntimacyPhase.Idle);
                }
                break;
            case IntimacyCommand.ClearPregnancy when s.Solo && s.Phase == IntimacyPhase.Idle:
                var eggs = TryComp<PrivatePregnancyComponent>(body, out var current) && current.Remaining > 0;
                if (_reproduction.Clear(body))
                    SetPhase(s, IntimacyPhase.Idle, who, eggs ? "wg-intimacy-egg-cleared" : "wg-intimacy-cleared");
                break;
        }
    }

    /// <summary>Resolve once, after a fresh check of the actor and any requested outcome.</summary>
    private void Finish(Session s, Participant who, ConceptionRoute route = ConceptionRoute.None,
        EntityUid? vessel = null, int transferred = 0, bool floor = false)
    {
        var body = who.Body;
        var anatomy = Comp<GenitalsComponent>(body);
        var ejaculated = Ejaculates(body);
        var target = s.Other(who).Body;
        var inside = s.Phase is IntimacyPhase.Internal or IntimacyPhase.Pregnancy;
        if (!_arousal.SetArousal((body, anatomy), 0))
            return;

        _recoverUntil[body] = _time.CurTime + TimeSpan.FromSeconds(Settings(body).RecoverySeconds);
        who.GainRemainder = 0;
        var outcome = "wg-intimacy-complete";
        if (route != ConceptionRoute.None && ejaculated)
            outcome = _reproduction.Conceive(body, s.Other(who).Body, route)
                ? s.Eggs.Count > 0 ? "wg-intimacy-egg-started" : "wg-intimacy-conceived"
                : "wg-intimacy-missed";

        var destination = vessel ?? (s.Deposit ? target : body);
        var site = inside && route == ConceptionRoute.None ? s.OfferedRoute : route;
        if (transferred == 0 && (s.Deposit || s.Phase == IntimacyPhase.Active && ejaculated))
            transferred = _fluids.DepositUnits(body, destination, inside, site, s.Face, s.Discreet);
        Cue(s, body, destination, transferred > 0 ? InteractionEffect.Pour : InteractionEffect.Finish, transferred, site, floor);

        if (inside && s.KnotSeconds > 0)
            s.Joint = Attach(body, target);

        SetPhase(s, s.Joint == null ? IntimacyPhase.Idle : IntimacyPhase.Attached,
            who, floor ? "wg-intimacy-floor-finished" : vessel != null ? "wg-intimacy-vessel-filled" :
                ejaculated ? "wg-intimacy-ejaculation" : "wg-intimacy-finished", outcome);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        UpdateGear();
        UpdateDrinks();
        UpdateDecay();
        var now = _time.CurTime;
        if (_sessions.Count == 0 || now < _nextCheck)
            return;

        _nextCheck = now + TimeSpan.FromSeconds(0.2);
        foreach (var s in _sessions.Values.Distinct().ToArray())
        {
            if (!Valid(s) || now >= s.Deadline && s.Phase != IntimacyPhase.Attached
                && !(Continuity && s.Phase is IntimacyPhase.Active or IntimacyPhase.Proposal))
            {
                End(s);
                continue;
            }

            if (now >= s.Deadline || !StillAvailable(s))
            {
                SetPhase(s, IntimacyPhase.Idle);
                continue;
            }

            if ((s.Tuning != null || s.Arranging != null) && now >= s.TuneUntil)
            {
                s.Tuning = s.Arranging = null;
                Refresh(s);
            }
            if (now < s.NextEffect)
                continue;

            s.NextEffect = now + s.Period;
            if (s.Phase == IntimacyPhase.Active && !s.Paused && s.Action is { } action
                && (action.Gain > 0 || Reactions))
            {
                if (!Perform(s, action, now))
                    continue;
            }

            if (s.Phase == IntimacyPhase.Attached && s.First.Touch && s.Second.Touch && now >= s.NextCue)
            {
                Cue(s, s.First.Body, s.Second.Body, InteractionEffect.Beat);
                s.NextCue = now + TimeSpan.FromSeconds(3);
            }

            if (s.Phase is IntimacyPhase.Idle or IntimacyPhase.Active or IntimacyPhase.Attached)
                Publish(s);
        }
    }

    private void Gain(Participant who, Participant source, int gain)
    {
        if (_recoverUntil.GetValueOrDefault(who.Body) > _time.CurTime)
            return;

        var scaled = who.GainRemainder + gain * Sensitivity(who.Body);
        who.GainRemainder = scaled % 100;
        if (scaled >= 100)
            _arousal.TryAdjustArousal((who.Body, null), scaled / 100, Toggle, source.Body);
    }

    private TimeSpan _nextDecay;

    /// <summary>Distribute whole points across each minute, without rounding low rates down to zero.</summary>
    private void UpdateDecay()
    {
        var now = _time.CurTime;
        if (now < _nextDecay || !_cfg.GetCVar(WolfgateCVars.IntimacyPhysiology)
            || !_cfg.GetCVar(WolfgateCVars.IntimacyEnabled) || !_genitals.AnatomyEnabled)
            return;

        var second = now.Seconds;
        _nextDecay = TimeSpan.FromSeconds(Math.Floor(now.TotalSeconds) + 1);
        var query = EntityQueryEnumerator<GenitalsComponent, ActorComponent>();
        while (query.MoveNext(out var uid, out var anatomy, out _))
        {
            if (anatomy.Arousal == 0 || anatomy.SourceProfile == null
                || _sessions.TryGetValue(uid, out var session) && session.Phase is not (IntimacyPhase.Idle or IntimacyPhase.Invitation))
                continue;

            var rate = anatomy.SourceProfile.Physiology.Normalized().DecayPerMinute;
            if ((second + 1) * rate / 60 != second * rate / 60 && Eligible(uid))
                _arousal.SetArousal((uid, anatomy), (byte) (anatomy.Arousal - 1));
        }
    }

    private void End(Session s)
    {
        _sessions.Remove(s.First.Body);
        _sessions.Remove(s.Second.Body);
        SetPhase(s, IntimacyPhase.Closed);
    }

    private void SetPhase(Session s, IntimacyPhase phase, Participant? actor = null, string? notice = null, string? other = null)
    {
        s.Tuning = s.Arranging = null;
        s.First.Paused = s.Second.Paused = false;
        if (phase == IntimacyPhase.Idle && (s.Phase == IntimacyPhase.Attached || s.Phase == IntimacyPhase.Active && notice == null))
            Cue(s, s.First.Body, s.Second.Body, s.Phase == IntimacyPhase.Attached
                ? InteractionEffect.Untie : InteractionEffect.Stop);
        s.Revision = ++_revision;
        if (s.FirstRevision == 0)
            s.FirstRevision = s.Revision;

        if (phase is IntimacyPhase.Closed or IntimacyPhase.Idle)
        {
            if (s.Phase == IntimacyPhase.Attached)
                notice = other = "wg-intimacy-released";

            Detach(s);
            s.Action = null;
            s.Stance = PairPose.Free;
            s.Embrace = false;
            s.Pace = InteractionPace.Steady;
            s.Intensity = InteractionIntensity.Normal;
            s.KnotSeconds = 0;
            s.Deposit = false;
            s.Face = false;
            s.First.Touch = s.Second.Touch = false;
            s.First.SkipKnot = s.Second.SkipKnot = false;
            s.Focus = s.PartnerFocus = GenitalSlotFlags.None;
            s.OfferedRoute = ConceptionRoute.None;
            s.Eggs = default;
        }

        s.Phase = phase;
        if (phase == IntimacyPhase.Attached)
        {
            s.Started = _time.CurTime;
            Cue(s, s.First.Body, s.Second.Body, InteractionEffect.Tie);
        }
        if (phase == IntimacyPhase.Active)
        {
            s.Started = _time.CurTime;
            s.NextReaction = s.Started + TimeSpan.FromSeconds(Reactions ? 3 : 6);
            s.First.NextReaction = s.Second.NextReaction = s.NextReaction;
            s.First.OpeningReaction = s.Second.OpeningReaction = true;
            s.NextTune = s.Started;
            Cue(s, s.Initiator.Body, s.Other(s.Initiator).Body, InteractionEffect.Start);
            s.NextCue = s.Started + s.Period;
            if (!s.Solo && _cfg.GetCVar(WolfgateCVars.IntimacyPositions))
            {
                Face(s.First.Body, s.Second.Body);
                Face(s.Second.Body, s.First.Body);
            }
        }

        var duration = phase switch
        {
            IntimacyPhase.Idle => 120,
            IntimacyPhase.Active => 60,
            IntimacyPhase.Attached => s.KnotSeconds,
            _ => 30,
        };
        s.Deadline = _time.CurTime + TimeSpan.FromSeconds(duration);
        s.NextEffect = _time.CurTime + s.Period;
        if (phase == IntimacyPhase.Active)
            Publish(s, s.Initiator, s.Solo ? "wg-intimacy-start-solo" : "wg-intimacy-start-lead", "wg-intimacy-start-follow");
        else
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
            DescribeControls(s, who, view);
            DescribeSession(s, who, view);
            if (s.Phase == IntimacyPhase.Idle)
                DescribeGear(s, who, view);
            var settings = Settings(who.Body);
            view.PreferredIntensity = settings.PreferredIntensity;
            view.Sensitivity = Sensitivity(who.Body);
            if (s.Phase != IntimacyPhase.Invitation && _cfg.GetCVar(WolfgateCVars.IntimacyPositions))
                DescribePosition(s, who, view);
            view.CanAccept = who != s.Proposer;
            view.Arousal = Comp<GenitalsComponent>(who.Body).Arousal;
            view.SecondsLeft = MathF.Round((float) (s.Deadline - _time.CurTime).TotalSeconds, 2);
            view.RecoverySeconds = Math.Max(0, (int) Math.Ceiling(
                (_recoverUntil.GetValueOrDefault(who.Body) - _time.CurTime).TotalSeconds));
            if (TryComp<StaminaComponent>(who.Body, out var stamina) && stamina.CritThreshold > 0)
                view.Stamina = Math.Clamp((int) MathF.Round(100 * (1 - _stamina.GetStaminaDamage(who.Body, stamina)
                    / stamina.CritThreshold)), 0, 100);

            view.Pace = s.Pace;
            view.Intensity = s.Intensity;
            view.Action = s.Action?.ID;
            view.Notice = notice;
            view.PartnerEmote = who.PartnerEmote;
            view.Reactions = Reactions;
            if (s.Phase is IntimacyPhase.Active or IntimacyPhase.Attached)
            {
                view.Motion = MotionFor(s, who.Body);
                if (!s.Solo)
                    view.PartnerMotion = MotionFor(s, s.Other(who).Body, partner: true);
            }
            _reproduction.Describe(who.Body, view);
            if (s.Phase == IntimacyPhase.Pregnancy && view.CanAccept)
            {
                view.Routes = Routes(s, s.Proposer);
                view.OfferedEggs = s.Eggs.Count;
                view.EggDelayMinutes = s.Eggs.DelayMinutes;
                view.EggIntervalSeconds = s.Eggs.IntervalSeconds;
                view.Chance = Comp<GenitalsComponent>(who.Body).SourceProfile?.PregnancyChance ?? 0;
            }
            view.PartnerInitiated = !s.Solo && who != s.Initiator;
            view.Focus = view.PartnerInitiated ? s.PartnerFocus : s.Focus;
            view.PartnerFocus = view.PartnerInitiated ? s.Focus : s.PartnerFocus;
            view.OfferedRoute = s.OfferedRoute;
            view.KnotSeconds = s.Phase == IntimacyPhase.Attached
                ? Math.Max(0, (int) Math.Ceiling((s.Deadline - _time.CurTime).TotalSeconds)) : s.KnotSeconds;
            view.DepositsFluid = s.Deposit;
            _fluids.Describe(who.Body, view);
            if (Ejaculates(who.Body))
                _fluids.DescribeReserve(who.Body, view);
            if (s.Phase == IntimacyPhase.Idle)
            {
                view.Blocked = who.Blocked.ToArray();
                view.OfferDelay = MathF.Round(Math.Max(0, (float) (s.NextInput - _time.CurTime).TotalSeconds), 2);
                view.Choices = Choices(s, who).ToArray();
                if (view.Choices.Any(id => _proto.Index<IntimacyActionPrototype>(id).Source == ContactSite.Groin
                    || s.Solo && _proto.Index<IntimacyActionPrototype>(id).Target == ContactSite.Groin))
                    view.Focus = FocusOptions(who.Body);
                if (!s.Solo && view.Choices.Any(id => _proto.Index<IntimacyActionPrototype>(id).Target == ContactSite.Groin))
                    view.PartnerFocus = FocusOptions(s.Other(who).Body);
            }
            if (s.Phase == IntimacyPhase.Active && !s.Paused)
            {
                view.CanClimax = CanClimax(s, who);
                view.CanRequestPregnancy = Routes(s, who) != ConceptionRoute.None;
                view.FinishRoutes = FinishRoutes(s, who);
                view.CanRequestInternal = view.FinishRoutes != ConceptionRoute.None;
                if (view.CanClimax && Ejaculates(who.Body) && _fluids.Allowed(who.Body))
                {
                    view.FloorUnits = _fluids.FloorUnits(who.Body, spill: false);
                    view.Vessels = Vessels(who.Body);
                }
                view.CanRequestExternal = !s.Solo && view.CanClimax && CanDeposit(s, who);
                view.CanRequestFace = view.CanRequestExternal && Accessible(s.Other(who).Body, ContactSite.Mouth);
                view.DepositsFluid = view.CanClimax && Ejaculates(who.Body) && _fluids.CanDeposit(who.Body, who.Body);
                view.CanSelfFace = view.DepositsFluid && Accessible(who.Body, ContactSite.Mouth);
                if ((view.CanRequestInternal || view.CanRequestPregnancy) && WantsKnot(s, who))
                    view.KnotSeconds = KnotDuration(who.Body, s.Other(who).Body);
            }
        }

        RaiseNetworkEvent(view, Filter.SinglePlayer(who.Player), recordReplay: false);
    }
}
