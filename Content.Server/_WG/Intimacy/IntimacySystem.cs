using System.Linq;
using Content.Server.Nutrition.EntitySystems;
using Content.Shared._Common.Consent;
using Content.Shared._WG.CCVar;
using Content.Shared._WG.Genitals;
using Content.Shared._WG.Genitals.Components;
using Content.Shared._WG.Genitals.Systems;
using Content.Shared._WG.Intimacy;
using Content.Shared.ActionBlocker;
using Content.Shared.Administration.Logs;
using Content.Shared.Database;
using Robust.Shared.Network;
using Content.Shared.CombatMode;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.GameTicking;
using Content.Shared.IdentityManagement;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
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

/// <summary>Validates opt-ins, boundaries, actions and timed effects on the server.</summary>
public sealed partial class IntimacySystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private INetConfigurationManager _netConfig = default!;
    [Dependency] private ISharedAdminLogManager _adminLog = default!;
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
    [Dependency] private InteractionGearSystem _gear = default!;
    [Dependency] private InteractionDrinkSystem _drinkEffects = default!;
    [Dependency] private SharedCombatModeSystem _combat = default!;
    [Dependency] private SharedPopupSystem _popup = default!;

    /// <summary>Both players must opt in independently.</summary>
    public static readonly ProtoId<ConsentTogglePrototype> Toggle = "WGIntimacy";

    private readonly Dictionary<EntityUid, Session> _sessions = new();
    private readonly Dictionary<NetUserId, TimeSpan> _openAfter = new();
    private readonly Dictionary<(NetUserId From, NetUserId To), TimeSpan> _contactAfter = new();
    private readonly HashSet<(NetUserId From, NetUserId To)> _blocked = new();
    private readonly Dictionary<EntityUid, TimeSpan> _recoverUntil = new();
    private int _revision;
    private TimeSpan _nextCheck;

    private sealed record Participant(EntityUid Body, ICommonSession Player)
    {
        public int Boundaries;
        public bool Blocks(IntimacyGroup group) => (Boundaries & (1 << (int) group)) != 0;
        public int GainRemainder;
        public readonly PleasureMeter Pleasure = new();
        public bool Released;
        public TimeSpan? ClimaxAt;
        public TimeSpan? LastClimax;
        public InteractionFinish Finish;
        public int HeldBack;
        public TimeSpan NextHoldBack;
        public string[]? SentChoices;
        public string[] Choices = Array.Empty<string>();
        public (int Revision, TimeSpan At) ChoicesFrom;
        public bool Discreet;
        public bool ShareNearby;
        public bool SkipKnot;
        public TimeSpan HoldAfter;
        public TimeSpan NextVoice;
        public TimeSpan NextReaction;
        public bool OpeningReaction;
        public bool AlternateEmote;
        public string? PendingReaction;
        public string? PartnerEmote;
        public readonly Queue<string> Recent = new();
        public bool Paused;
    }

    /// <summary>One private panel shared by two players or opened for personal settings.</summary>
    private sealed class Session(Participant first, Participant second)
    {
        public readonly Participant First = first;
        public readonly Participant Second = second;
        public Participant Initiator = first;
        public DistanceJoint? Joint;
        public int KnotSeconds;
        public EntityUid Finisher;
        public bool Face;
        public bool SharesChat => !Discreet && First.ShareNearby && (Solo || Second.ShareNearby);
        public bool Discreet => First.Discreet || Second.Discreet;
        public bool Paused => First.Paused || Second.Paused;
        public PairPose Stance;
        public bool Posed => Stance != PairPose.Free || Embrace;
        public Participant? Front;
        public HeldPosition? Hold;
        public TimeSpan NextHold;
        public bool HoldingHands;
        public bool Embrace;
        public TimeSpan NextTune;
        public TimeSpan? MannerAt;
        public string? Manner;
        public TimeSpan NextArrange;
        public TimeSpan NextReaction;
        public GenitalSlotFlags Focus;
        public GenitalSlotFlags PartnerFocus;
        public TimeSpan NextCue;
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
        public TimeSpan? PausedAt;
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
        Subs.CVar(_cfg, WolfgateCVars.IntimacyEquipment, OnFlag);
        SubscribeLocalEvent<GenitalsComponent, DamageChangedEvent>(OnDamage);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ =>
        {
            foreach (var session in _sessions.Values.Distinct().ToArray())
                End(session);

            _openAfter.Clear();
            _contactAfter.Clear();
            _blocked.Clear();
            _recoverUntil.Clear();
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
        return OptedIn(body) && !_combat.IsInCombatMode(body) && _blocker.CanConsciouslyPerformAction(body);
    }

    /// <summary>A living adult character whose player opted in, whatever they are doing right now.</summary>
    internal bool OptedIn(EntityUid body)
    {
        return _cfg.GetCVar(WolfgateCVars.IntimacyEnabled) && _genitals.AnatomyEnabled
            && !TerminatingOrDeleted(body) && _genitals.IsAdult(body) && _genitals.IsEligible(body)
            && HasComp<GenitalsComponent>(body) && _mobs.IsAlive(body)
            && _consent.TargetConsents(body) && _consent.HasStrictConsent(body, Toggle);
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
            || !TryComp<ActorComponent>(user, out var a) || !TryComp<ActorComponent>(target, out var b)
            || user != target && !MayContact(a.PlayerSession, b.PlayerSession))
            return;

        // A disabled verb on a busy partner would tell others about their private session.
        var busy = _sessions.ContainsKey(user);
        if (!busy && user != target && _time.CurTime < _openAfter.GetValueOrDefault(a.PlayerSession.UserId))
            return;
        if (!busy && _sessions.ContainsKey(target))
            return;

        args.Verbs.Add(new InteractionVerb
        {
            Text = Loc.GetString(user == target ? "wg-intimacy-self" : "wg-intimacy-verb"),
            Disabled = busy,
            Message = busy ? Loc.GetString("wg-intimacy-verb-busy") : null,
            Act = () => Open(user, target),
        });
    }

    /// <summary>Keep blocks and cooldowns across reconnects and body changes for this round.</summary>
    private bool CanOpen(ICommonSession from, ICommonSession to) =>
        _time.CurTime >= _openAfter.GetValueOrDefault(from.UserId) && MayContact(from, to);

    private bool MayContact(ICommonSession from, ICommonSession to)
    {
        var pair = (from.UserId, to.UserId);
        return !_blocked.Contains(pair) && !_blocked.Contains((to.UserId, from.UserId))
            && _time.CurTime >= _contactAfter.GetValueOrDefault(pair);
    }

    private int Boundaries(ICommonSession player) => player.Channel is { } channel
        ? _netConfig.GetClientCVar(channel, InteractionPreferences.BlockedGroups) : 0;

    private void Open(EntityUid user, EntityUid target)
    {
        if (_sessions.ContainsKey(user) || _sessions.ContainsKey(target)
            || !CanPair(user, target) || !TryComp<ActorComponent>(user, out var a)
            || !TryComp<ActorComponent>(target, out var b)
            || user != target && !CanOpen(a.PlayerSession, b.PlayerSession))
        {
            _popup.PopupEntity(Loc.GetString("wg-intimacy-open-failed"), user, user);
            return;
        }

        var session = new Session(new(user, a.PlayerSession), new(target, b.PlayerSession));
        session.First.Boundaries = Boundaries(a.PlayerSession);
        session.Second.Boundaries = Boundaries(b.PlayerSession);
        _sessions[user] = _sessions[target] = session;
        if (!session.Solo)
        {
            _openAfter[a.PlayerSession.UserId] = _time.CurTime + TimeSpan.FromSeconds(15);
            _adminLog.Add(LogType.WGAnatomy, LogImpact.Low,
                $"{a.PlayerSession:actor} opened a private interaction with {b.PlayerSession:target}");
        }

        SetPhase(session, IntimacyPhase.Idle);
    }

    /// <summary>Apply client settings before the next action, even if the last panel snapshot is stale.</summary>
    private bool SyncBoundaries(Session s)
    {
        var first = Boundaries(s.First.Player);
        var second = Boundaries(s.Second.Player);
        if (first == s.First.Boundaries && second == s.Second.Boundaries)
            return false;

        s.First.Boundaries = first;
        s.Second.Boundaries = second;
        ValidateHold(s);
        if (!s.Solo && s.Phase != IntimacyPhase.Idle)
            SetPhase(s, IntimacyPhase.Idle);
        else
            Refresh(s);
        return true;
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
        if (site != ContactSite.Chest && _gear.Locked(body))
            return false;

        var anatomy = Comp<GenitalsComponent>(body);
        var coverage = _coverage.GetCoverage((body, anatomy, null));
        bool Exposed(GenitalSlot slot) => _coverage.GetExposure((body, anatomy), slot, coverage).Exposed;

        return site switch
        {
            ContactSite.Chest => Exposed(GenitalSlot.Breasts),
            ContactSite.Groin => Exposed(GenitalSlot.Penis) || Exposed(GenitalSlot.Vagina),
            ContactSite.Penis => Exposed(GenitalSlot.Penis),
            ContactSite.Vagina => Exposed(GenitalSlot.Vagina),
            // The rear has no organ visibility setting. Revealing a different slot cannot expose it.
            ContactSite.Rear => ((coverage.Clothing | coverage.Undergarments) & GenitalRegion.Groin) == 0,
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
            && _gear.GearMatches(source, target, action.Gear) && Accessible(source, action.Source)
            && Accessible(target, action.Target);
    }

    /// <summary>Check incoming categories on both discovery and execution.</summary>
    private bool MayStart(Session s, Participant who, IntimacyActionPrototype action)
    {
        var recipient = s.Other(who);
        return (s.Solo || _time.CurTime >= _contactAfter.GetValueOrDefault((who.Player.UserId, recipient.Player.UserId)))
            && (action.Stance != PairPose.Embrace || CanHold(s, action.Stance))
            && (s.Solo || !recipient.Blocks(action.Group)) && Available(who.Body, recipient.Body, action);
    }

    private bool CanClimax(Session s, Participant who) => who.Pleasure.Value == 100
        && !Recovering(who.Body) && MayClimax(s, who);

    /// <summary>Destinations can be chosen before pleasure is full.</summary>
    private bool MayClimax(Session s, Participant who)
    {
        return _cfg.GetCVar(WolfgateCVars.ClimaxEnabled) && s.Action is { Intimate: true } && !s.Paused
            && Accessible(who.Body, ContactSite.Groin);
    }

    private bool Ejaculates(EntityUid body) =>
        IntimacyFluidSystem.Production(Comp<GenitalsComponent>(body)).Units > 0;

    private ConceptionRoute Routes(Session s, Participant who)
    {
        if (s.Solo || s.Other(who).Blocks(IntimacyGroup.Internal) || !MayClimax(s, who) || s.Action == null
            || !Accessible(who.Body, ContactSite.Penis))
            return ConceptionRoute.None;

        var target = s.Other(who).Body;
        var allowed = _reproduction.AvailableRoutes(who.Body, target);
        if (!Accessible(target, ContactSite.Vagina))
            allowed &= ~ConceptionRoute.Vaginal;
        if (!Accessible(target, ContactSite.Rear))
            allowed &= ~ConceptionRoute.Anal;
        if (s.Action.Route != ConceptionRoute.None && (s.Initiator == who) != s.Action.Reverse)
            return allowed & s.Action.Route;

        return s.Action is { Source: ContactSite.Groin, Target: ContactSite.Groin }
            ? allowed : ConceptionRoute.None;
    }

    private bool CanExternal(Session s, Participant who) =>
        !s.Other(who).Blocks(IntimacyGroup.Intimate) && CanDeposit(s, who);

    private bool CanDeposit(Session s, Participant who)
    {
        return Ejaculates(who.Body) && _fluids.CanDeposit(who.Body, s.Other(who).Body);
    }

    private bool StillAvailable(Session s)
    {
        if (s.Phase == IntimacyPhase.Active && !Fits(s.Initiator.Body, s.Other(s.Initiator).Body, s.Stance))
            return false;
        if (s.Action != null && (!Available(s.Initiator.Body, s.Other(s.Initiator).Body, s.Action)
            || !ValidFocus(s.Initiator.Body, s.Focus) || !ValidFocus(s.Other(s.Initiator).Body, s.PartnerFocus)))
            return false;

        return s.Phase != IntimacyPhase.Attached || s.Joint != null && HasJoint(s.Joint)
            && CanKnot(s.Finisher, s.Finisher == s.First.Body ? s.Second.Body : s.First.Body);
    }

    internal bool Recovering(EntityUid body) => _recoverUntil.GetValueOrDefault(body) > _time.CurTime;

    internal InteractionPhysiology Settings(EntityUid uid) => _cfg.GetCVar(WolfgateCVars.IntimacyPhysiology)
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

    /// <summary>Use the same deadlines for incoming commands and periodic updates.</summary>
    private bool Expired(Session s)
    {
        if (!Valid(s) || s.Phase == IntimacyPhase.Idle && _time.CurTime >= s.Deadline)
        {
            End(s);
            return true;
        }

        // A pause holds the action clock, but an abandoned one still ends.
        if (_time.CurTime < (s.PausedAt is { } paused ? paused + TimeSpan.FromMinutes(10) : s.Deadline))
            return false;

        // A short gesture simply finishes. Reaching the full limit is worth explaining.
        var gesture = s.PausedAt == null && s.Action is { Duration: < 180 };
        var notice = gesture ? "wg-intimacy-settled" : "wg-intimacy-timeout";
        SetPhase(s, IntimacyPhase.Idle, s.First, notice, notice, keepStance: gesture);
        return true;
    }

    /// <summary>Safety controls tolerate a refresh within this session. Other commands need the current view.</summary>
    internal void Handle(ICommonSession sender, IntimacyRequest ev)
    {
        if (sender.AttachedEntity is not { } body || !_sessions.TryGetValue(body, out var s))
            return;

        var who = body == s.First.Body ? s.First : s.Second;
        if (who.Player != sender)
            return;

        if (ev.Revision < s.FirstRevision || ev.Revision > s.Revision)
            return;

        if (ev.Command is IntimacyCommand.End or IntimacyCommand.Block)
        {
            if (!s.Solo)
            {
                var other = s.Other(who).Player;
                var pair = (other.UserId, sender.UserId);
                if (ev.Command == IntimacyCommand.Block)
                {
                    _blocked.Add(pair);
                    _adminLog.Add(LogType.WGAnatomy, LogImpact.Low,
                        $"{sender:actor} blocked private interactions with {other:target} for this round");
                }
                else
                    _contactAfter[pair] = _time.CurTime + TimeSpan.FromMinutes(2);
            }
            End(s, who);
            return;
        }

        // A timeout can return the session to idle with a pose or sharing still enabled.
        if (Expired(s) && (s.Phase == IntimacyPhase.Closed || ev.Command is not
            (IntimacyCommand.Stop or IntimacyCommand.ReleaseHold or IntimacyCommand.ReleaseStance or IntimacyCommand.UnshareNearby
                or IntimacyCommand.Settle)))
            return;

        // Withdrawal must still work when the partner has just changed the panel revision.
        if (ev.Command == IntimacyCommand.UnshareNearby)
        {
            if (who.ShareNearby)
            {
                who.ShareNearby = false;
                if (s.Hold is { Shared: true } held)
                    s.Hold = held with { Shared = false };
                Refresh(s);
            }
            return;
        }

        if (ev.Command == IntimacyCommand.ReleaseStance)
        {
            if (s.Phase != IntimacyPhase.Active && s.Posed)
            {
                s.Stance = PairPose.Free;
                s.Embrace = false;
                Refresh(s);
            }
            return;
        }

        if (ev.Command == IntimacyCommand.ReleaseHold)
        {
            if (s.Hold is { } held)
            {
                ShareRelease(s, held);
                s.Hold = null;
                s.Other(who).HoldAfter = _time.CurTime + TimeSpan.FromMinutes(2);
                HoldChanged(s, "wg-intimacy-hold-released");
            }
            return;
        }

        // An ordinary ending for either player, without the wait that Stop puts on the partner.
        if (ev.Command == IntimacyCommand.Settle)
        {
            if (s.Phase == IntimacyPhase.Active)
                SetPhase(s, IntimacyPhase.Idle, who, "wg-intimacy-settled", "wg-intimacy-settled", keepStance: true);
            return;
        }

        if (ev.Command == IntimacyCommand.Stop)
        {
            if (s.Phase != IntimacyPhase.Idle || s.Hold != null || s.Posed)
            {
                if (!s.Solo)
                {
                    var other = s.Other(who);
                    _adminLog.Add(LogType.WGAnatomy, LogImpact.Low,
                        $"{sender:actor} stopped a private interaction with {other.Player:target}");
                    _contactAfter[(other.Player.UserId, sender.UserId)] = _time.CurTime + TimeSpan.FromMinutes(2);
                }
                if (s.Hold is { } stopped)
                    ShareRelease(s, stopped);
                s.Hold = null;
                s.Front = null;
                s.Stance = PairPose.Free;
                s.Embrace = false;
                SetPhase(s, IntimacyPhase.Idle, who, s.Solo ? null : "wg-intimacy-stopped", "wg-intimacy-stopped");
            }
            return;
        }

        if (SyncBoundaries(s) || ev.Revision != s.Revision)
            return;

        if (!StillAvailable(s))
        {
            SetPhase(s, IntimacyPhase.Idle);
            return;
        }

        if (s.Paused && ev.Command is not (IntimacyCommand.Pause or IntimacyCommand.Resume
            or IntimacyCommand.Discreet or IntimacyCommand.ShareNearby or IntimacyCommand.SetLayer))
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
            case IntimacyCommand.SetLayer when Pairing && !s.Solo && !s.Discreet && Enum.IsDefined(ev.Layer):
                s.Front = ev.Layer switch
                {
                    InteractionLayer.Self => who,
                    InteractionLayer.Partner => s.Other(who),
                    _ => null,
                };
                Refresh(s);
                break;
            case IntimacyCommand.Arrange
                when Pairing && s.Phase == IntimacyPhase.Active:
                Arrange(s, ev);
                break;
            case IntimacyCommand.Tune
                when s.Phase == IntimacyPhase.Active && s.Action is { Tunable: true }:
                Tune(s, ev);
                break;
            case IntimacyCommand.ShareNearby when !s.Discreet && !who.ShareNearby:
                who.ShareNearby = true;
                Refresh(s);
                break;
            case IntimacyCommand.Discreet when s.Phase is IntimacyPhase.Active or IntimacyPhase.Idle or IntimacyPhase.Attached:
                who.Discreet = !who.Discreet;
                if (s.Discreet)
                {
                    s.Front = null;
                    s.First.ShareNearby = s.Second.ShareNearby = false;
                    if (s.Hold is { Shared: true } activeHold)
                        s.Hold = activeHold with { Shared = false };
                }
                Refresh(s);
                break;
            case IntimacyCommand.ToggleKnot when s.Phase == IntimacyPhase.Active && CanSwitchKnot(s, who):
                who.SkipKnot = !who.SkipKnot;
                Refresh(s);
                break;
            case IntimacyCommand.AttachedTouch or IntimacyCommand.AttachedRest when s.Phase == IntimacyPhase.Attached:
                if (CanHold(s, PairPose.Free) && s.HoldingHands != (ev.Command == IntimacyCommand.AttachedTouch))
                {
                    s.HoldingHands = !s.HoldingHands;
                    Refresh(s);
                }
                break;
            case IntimacyCommand.Lock or IntimacyCommand.Unlock
                or IntimacyCommand.UnlockPartner or IntimacyCommand.SafetyRelease
                when s.Phase == IntimacyPhase.Idle:
                if (_gear.Handle(body, s.Other(who).Body, sender, ev))
                    Refresh(s);
                break;
            case IntimacyCommand.SetHold:
                SetHold(s, who, ev.Hold);
                break;
            case IntimacyCommand.Position when s.Phase == IntimacyPhase.Idle
                && _cfg.GetCVar(WolfgateCVars.IntimacyPositions) && _time.CurTime >= s.NextPosition:
                s.NextPosition = _time.CurTime + TimeSpan.FromSeconds(0.5);
                if (ChangePosition(body, ev.Position))
                {
                    if (Valid(s))
                    {
                        var move = $"wg-intimacy-move-{ev.Position}";
                        SetPhase(s, IntimacyPhase.Idle, who, move, move);
                        ShareLine(s, who, move);
                    }
                    else
                        End(s);
                }
                else
                    Send(s, who, "wg-intimacy-position-failed");
                break;
            case IntimacyCommand.Start when s.Phase == IntimacyPhase.Idle
                || Continuity && s.Phase == IntimacyPhase.Active
                && ev.Action != s.Action?.ID:
                if (_time.CurTime < s.NextInput || ev.Action is not { Length: > 0 and <= 64 } id
                    || !Enum.IsDefined(ev.Pace) || !Enum.IsDefined(ev.Intensity)
                    || !_proto.TryIndex<IntimacyActionPrototype>(id, out var action) || !MayStart(s, who, action)
                    || !ChooseFocus(body, action.Source == ContactSite.Groin || s.Solo && action.Target == ContactSite.Groin,
                        ev.Focus, out var focus)
                    || !ChooseFocus(s.Other(who).Body, !s.Solo && action.Target == ContactSite.Groin,
                        ev.PartnerFocus, out var partnerFocus))
                    return;

                s.NextInput = _time.CurTime + TimeSpan.FromSeconds(2);
                if (action.Stance != PairPose.Free || !Fits(body, s.Other(who).Body, s.Stance))
                {
                    s.Embrace = action.Stance == PairPose.Embrace;
                    s.Stance = action.Stance;
                }
                s.First.SkipKnot = s.Second.SkipKnot = false;
                s.Action = action;
                s.Focus = focus;
                s.PartnerFocus = partnerFocus;
                s.Pace = action.Tunable ? ev.Pace : InteractionPace.Steady;
                s.Intensity = action.Tunable ? ev.Intensity : InteractionIntensity.Normal;
                s.Initiator = who;
                if (!s.Solo)
                    _contactAfter.Remove((s.Other(who).Player.UserId, who.Player.UserId));
                SetPhase(s, IntimacyPhase.Active);
                break;
            case IntimacyCommand.Climax or IntimacyCommand.SelfFace or IntimacyCommand.FinishOnFloor
                or IntimacyCommand.FillVessel or IntimacyCommand.FinishExternal or IntimacyCommand.FinishFace
                or IntimacyCommand.FinishInternal or IntimacyCommand.FinishConceive
                when s.Phase == IntimacyPhase.Active && CanClimax(s, who):
                var route = ev.Command == IntimacyCommand.FinishInternal && ev.Route == ConceptionRoute.None
                    && (who == s.Initiator) != s.Action!.Reverse ? s.Action.Route : ev.Route;
                if (!Finish(s, who, new InteractionFinish(ev.Command, route, ev.Vessel))
                    && ev.Command is IntimacyCommand.FinishOnFloor or IntimacyCommand.FillVessel)
                    Send(s, who, ev.Command == IntimacyCommand.FinishOnFloor
                        ? "wg-intimacy-floor-failed" : "wg-intimacy-vessel-failed");
                break;
            case IntimacyCommand.SetFinish when s.Phase == IntimacyPhase.Active
                && (ev.Finish.Command == IntimacyCommand.None || MayFinish(s, who, ev.Finish)):
                who.Finish = ev.Finish;
                Send(s, who, null);
                break;
            case IntimacyCommand.HoldBack when s.Phase == IntimacyPhase.Active:
                HoldBack(s, who);
                break;
            case IntimacyCommand.Wipe or IntimacyCommand.ReleaseFluid when s.Phase == IntimacyPhase.Idle:
                if (_fluids.Handle(body, ev.Command))
                {
                    if (ev.Command == IntimacyCommand.ReleaseFluid)
                        Cue(s, body, body, InteractionEffect.Release);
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

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        UpdateDecay();
        var now = _time.CurTime;
        if (_sessions.Count == 0 || now < _nextCheck)
            return;

        _nextCheck = now + TimeSpan.FromSeconds(0.2);
        foreach (var s in _sessions.Values.Distinct().ToArray())
        {
            if (Expired(s) || SyncBoundaries(s))
                continue;

            if (!StillAvailable(s))
            {
                SetPhase(s, IntimacyPhase.Idle);
                continue;
            }

            if (!ValidateHold(s))
                HoldChanged(s, "wg-intimacy-hold-lost");

            AnnounceManner(s, now);
            if (TryAutomaticFinish(s, now) || now < s.NextEffect)
                continue;

            s.NextEffect = now + s.Period;
            if (s.Phase == IntimacyPhase.Active && !s.Paused && s.Action is { } action
                && (action.Gain > 0 || Reactions))
            {
                if (!Perform(s, action, now))
                    continue;
            }

            if (s.Phase == IntimacyPhase.Idle)
            {
                s.First.Pleasure.Adjust(-200);
                if (!s.Solo)
                    s.Second.Pleasure.Adjust(-200);
            }

            if (s.Phase == IntimacyPhase.Attached && s.HoldingHands && now >= s.NextCue)
            {
                Cue(s, s.First.Body, s.Second.Body, InteractionEffect.Beat);
                s.NextCue = now + TimeSpan.FromSeconds(3);
            }

            if (s.Phase is IntimacyPhase.Idle or IntimacyPhase.Active or IntimacyPhase.Attached)
                Publish(s);
        }
    }

    private void Gain(Participant who, Participant source, int gain, bool intimate)
    {
        if (Recovering(who.Body))
            return;

        if (intimate)
        {
            var arousal = Comp<GenitalsComponent>(who.Body).Arousal;
            who.Pleasure.Build(gain, arousal, _drinkEffects.Sensitivity(who.Body));
        }

        var scaled = who.GainRemainder + gain * Settings(who.Body).Sensitivity;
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
                || _sessions.TryGetValue(uid, out var session) && session.Phase != IntimacyPhase.Idle)
                continue;

            var rate = anatomy.SourceProfile.Physiology.Normalized().DecayPerMinute;
            if ((second + 1) * rate / 60 != second * rate / 60 && Eligible(uid))
                _arousal.SetArousal((uid, anatomy), (byte) (anatomy.Arousal - 1));
        }
    }

    private void End(Session s, Participant? actor = null)
    {
        if (!s.Solo)
        {
            var first = actor ?? s.First;
            _adminLog.Add(LogType.WGAnatomy, LogImpact.Low,
                $"{first.Player:actor} and {s.Other(first).Player:target} ended a private interaction session");
        }
        _sessions.Remove(s.First.Body);
        _sessions.Remove(s.Second.Body);
        SetPhase(s, IntimacyPhase.Closed);
    }

    private void SetPhase(Session s, IntimacyPhase phase, Participant? actor = null, string? notice = null,
        string? other = null, bool keepStance = false)
    {
        s.First.Paused = s.Second.Paused = false;
        s.PausedAt = null;
        s.First.HeldBack = s.Second.HeldBack = 0;
        s.First.ClimaxAt = s.Second.ClimaxAt = null;
        if (phase == IntimacyPhase.Idle && (s.Phase == IntimacyPhase.Attached
            || s.Phase == IntimacyPhase.Active && notice is null or "wg-intimacy-stopped"
                or "wg-intimacy-timeout" or "wg-intimacy-settled"))
            Cue(s, s.First.Body, s.Second.Body, s.Phase == IntimacyPhase.Attached
                ? InteractionEffect.Untie : InteractionEffect.Stop);
        s.MannerAt = null;
        s.Revision = ++_revision;
        if (s.FirstRevision == 0)
            s.FirstRevision = s.Revision;

        if (phase is IntimacyPhase.Closed or IntimacyPhase.Idle)
        {
            if (s.Phase == IntimacyPhase.Attached)
                notice = other = "wg-intimacy-released";

            Detach(s);
            s.Action = null;
            if (phase == IntimacyPhase.Closed || s.Phase == IntimacyPhase.Active && !keepStance)
            {
                s.Stance = PairPose.Free;
                s.Embrace = false;
            }
            s.Pace = InteractionPace.Steady;
            s.Intensity = InteractionIntensity.Normal;
            s.KnotSeconds = 0;
            s.Face = false;
            s.HoldingHands = false;
            s.First.SkipKnot = s.Second.SkipKnot = false;
            s.Focus = s.PartnerFocus = GenitalSlotFlags.None;
        }

        s.Phase = phase;
        ValidateHold(s);
        if (phase == IntimacyPhase.Attached)
        {
            s.Started = _time.CurTime;
            Cue(s, s.First.Body, s.Second.Body, InteractionEffect.Tie);
            ShareLine(s, s.Finisher == s.First.Body ? s.First : s.Second, "wg-intimacy-knot-chat");
        }
        if (phase == IntimacyPhase.Active)
        {
            s.Started = _time.CurTime;
            s.NextReaction = s.Started + TimeSpan.FromSeconds(Reactions ? 3 : 6);
            s.First.NextReaction = s.Second.NextReaction = s.NextReaction;
            s.First.OpeningReaction = s.Second.OpeningReaction = true;
            s.NextTune = s.Started;
            s.Manner = s.Action!.MannerKey(s.Pace, s.Intensity);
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
            IntimacyPhase.Idle => 600,
            IntimacyPhase.Active => s.Action!.Duration,
            IntimacyPhase.Attached => s.KnotSeconds,
            _ => 0,
        };
        s.Deadline = _time.CurTime + TimeSpan.FromSeconds(duration);
        s.NextEffect = _time.CurTime + s.Period;
        if (phase == IntimacyPhase.Active)
        {
            var description = $"wg-intimacy-describe-{s.Action!.ID}";
            Publish(s, s.Initiator, description, description);
            ShareLine(s, s.Initiator, description);
        }
        else
            Publish(s, actor, notice, other);
    }

    private void Publish(Session s, Participant? actor = null, string? notice = null, string? other = null)
    {
        UpdateDeadline(s, s.First);
        if (!s.Solo)
            UpdateDeadline(s, s.Second);
        Send(s, s.First, s.First == actor ? notice : other, actor == s.Second && !s.Solo);
        if (!s.Solo)
            Send(s, s.Second, s.Second == actor ? notice : other, actor == s.First);
    }

    /// <summary>Send only the viewer's own physiology. Keep the panel out of replay events.</summary>
    private void Send(Session s, Participant who, string? notice, bool fromPartner = false)
    {
        if (who.Player.Status != SessionStatus.InGame)
            return;

        var view = new IntimacyView { Revision = s.Revision, Phase = s.Phase };
        if (s.Phase != IntimacyPhase.Closed)
        {
            view.NoticeFromPartner = fromPartner;
            view.KnotSource = s.Phase == IntimacyPhase.Attached && s.Finisher == who.Body;
            view.Viewer = Identity.Name(who.Body, EntityManager, who.Body);
            view.Partner = Identity.Name(s.Other(who).Body, EntityManager, who.Body);
            view.Solo = s.Solo;
            DescribeControls(s, who, view);
            DescribeSession(s, who, view);
            if (s.Phase == IntimacyPhase.Idle)
                _gear.Describe(who.Body, s.Other(who).Body, view);
            var settings = Settings(who.Body);
            view.PreferredIntensity = settings.PreferredIntensity;
            view.ArousalSensitivity = settings.Sensitivity;
            view.Sensitivity = _drinkEffects.Sensitivity(who.Body);
            view.Pleasure = who.Pleasure.Value;
            view.Released = who.Released;
            who.Released = false;
            if (_cfg.GetCVar(WolfgateCVars.IntimacyPositions))
                DescribePosition(s, who, view);
            view.Arousal = Comp<GenitalsComponent>(who.Body).Arousal;
            view.SecondsLeft = MathF.Round((float) (s.Deadline - (s.PausedAt ?? _time.CurTime)).TotalSeconds, 2);
            view.WaitSeconds = s.Solo ? 0 : Math.Max(0, (int) Math.Ceiling((_contactAfter.GetValueOrDefault(
                (who.Player.UserId, s.Other(who).Player.UserId)) - _time.CurTime).TotalSeconds));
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
                view.Started = s.Started;
                view.Motion = MotionFor(s, who.Body);
                if (!s.Solo)
                {
                    var partner = s.Other(who).Body;
                    view.PartnerMotion = MotionFor(s, partner, partner: true);
                    if (Reactions && !s.Discreet && Preferences(partner).Emotes)
                        view.PartnerMood = view.PartnerMotion.Stage;
                }
            }
            _reproduction.Describe(who.Body, view);
            view.PartnerInitiated = !s.Solo && who != s.Initiator;
            view.Focus = view.PartnerInitiated ? s.PartnerFocus : s.Focus;
            view.PartnerFocus = view.PartnerInitiated ? s.Focus : s.PartnerFocus;
            view.KnotSeconds = s.Phase == IntimacyPhase.Attached
                ? Math.Max(0, (int) Math.Ceiling((s.Deadline - _time.CurTime).TotalSeconds)) : s.KnotSeconds;
            _fluids.Describe(who.Body, view);
            if (Ejaculates(who.Body))
                _fluids.DescribeReserve(who.Body, view);
            if (s.Phase == IntimacyPhase.Idle)
            {
                view.Blocked = Enum.GetValues<IntimacyGroup>().Where(who.Blocks).ToArray();
                view.StartDelay = MathF.Round(Math.Max(0, (float) (s.NextInput - _time.CurTime).TotalSeconds), 2);
                (view.Focus, view.PartnerFocus) = FocusFor(s, who);
            }
            SendChoices(s, who, view);
            if (s.Phase == IntimacyPhase.Active && !s.Paused)
            {
                view.MayClimax = MayClimax(s, who);
                view.CanClimax = CanClimax(s, who);
                view.HoldBackCost = who.ClimaxAt != null && HasEnergy(who.Body, HoldBackCost(who)) ? HoldBackCost(who) : 0;
                if (who.ClimaxAt is { } deadline)
                    view.ClimaxIn = Math.Max(0, MathF.Round((float) (deadline - _time.CurTime).TotalSeconds, 2));
                if (view.MayClimax)
                {
                    view.Finish = who.Finish;
                    view.Planned = Planned(s, who);
                }
                view.Routes = Routes(s, who);
                view.FinishRoutes = FinishRoutes(s, who);
                if (view.MayClimax && Ejaculates(who.Body) && _fluids.Allowed(who.Body))
                {
                    view.FloorUnits = _fluids.FloorUnits(who.Body, spill: false);
                    view.Vessels = Vessels(who.Body);
                }
                view.CanFinishExternal = !s.Solo && view.MayClimax && CanExternal(s, who);
                view.CanFinishFace = view.CanFinishExternal && Accessible(s.Other(who).Body, ContactSite.Mouth);
                view.DepositsFluid = view.MayClimax && Ejaculates(who.Body) && _fluids.CanDeposit(who.Body, who.Body);
                view.CanSelfFace = view.DepositsFluid && Accessible(who.Body, ContactSite.Mouth);
                if ((view.FinishRoutes != ConceptionRoute.None || view.Routes != ConceptionRoute.None) && WantsKnot(s, who))
                    view.KnotSeconds = KnotDuration(who.Body, s.Other(who).Body);
            }
        }

        RaiseNetworkEvent(view, Filter.SinglePlayer(who.Player), recordReplay: false);
    }
}
