using System.Linq;
using Content.Server._WG.WolfChem.Neuroware;
using Content.Server.Popups;
using Content.Shared._Common.Consent;
using Content.Shared._WG.CCVar;
using Content.Shared._WG.Genitals.Components;
using Content.Shared._WG.Genitals.Systems;
using Content.Shared._WG.Intimacy;
using Content.Shared._WG.MeridianTraits.Hemophage;
using Content.Shared.ActionBlocker;
using Content.Shared.Alert;
using Content.Shared.GameTicking;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction.Events;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._WG.Intimacy;

/// <summary>A private serving, tablet or standalone neuroware cartridge.</summary>
[RegisterComponent]
public sealed partial class WGPrivateDoseComponent : Component
{
    [DataField] public Aphrodisiac Effect;
    [DataField] public bool Synthetic;
}

/// <summary>Aphrodisiacs in the blood, tablets and cartridges. The Aphrodisiacs consent toggle is the only gate.</summary>
public sealed partial class InteractionDrinkSystem : EntitySystem
{
    [Dependency] private IGameTiming _time = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private GenitalConsentSystem _consent = default!;
    [Dependency] private SharedArousalSystem _arousal = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private ActionBlockerSystem _blocker = default!;
    [Dependency] private AlertsSystem _alerts = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private PopupSystem _popup = default!;
    private IntimacySystem _sessions = default!;

    private static readonly ProtoId<ConsentTogglePrototype> DrinkConsent = "WGAphrodisiacs";
    private static readonly ProtoId<AlertPrototype> RoseAlert = "WGRoseglow";
    private static readonly ProtoId<AlertPrototype> SunAlert = "WGSunbright";

    /// <summary>Outlasts the metabolism tick that renews it, so a dose in the blood never flickers.</summary>
    private static readonly TimeSpan Linger = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan TabletTime = TimeSpan.FromMinutes(1);

    private readonly Dictionary<EntityUid, Dose> _doses = new();
    private TimeSpan _nextCheck;

    private struct Strength()
    {
        public int Tier = -1;
        public TimeSpan Until;
    }

    private sealed class Dose(ICommonSession player)
    {
        public readonly ICommonSession Player = player;
        public Strength Rose = new();
        public Strength Sun = new();
        public TimeSpan NextGain;
        public TimeSpan NextLine;
        public string? LastLine;
    }

    public override void Initialize()
    {
        base.Initialize();
        _sessions = EntityManager.System<IntimacySystem>();
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => _doses.Clear());
        SubscribeLocalEvent<GenitalsComponent, WGDrankEvent>(OnDrank);
        SubscribeLocalEvent<GenitalsComponent, WGAphrodisiacMetabolizedEvent>(OnMetabolized);
        SubscribeLocalEvent<WGPrivateDoseComponent, UseInHandEvent>(OnUse);
        SubscribeLocalEvent<WGPrivateDoseComponent, MapInitEvent>((uid, _, _) =>
        {
            if (!WolfgateCVars.AllowsAphrodisiacs(_cfg))
                QueueDel(uid);
        });
        Subs.CVar(_cfg, WolfgateCVars.AphrodisiacsEnabled, OnFlag);
        Subs.CVar(_cfg, WolfgateCVars.IntimacyEnabled, OnFlag);
        Subs.CVar(_cfg, WolfgateCVars.AnatomyEnabled, OnFlag);
        Subs.CVar(_cfg, WolfgateCVars.NsfwEnabled, OnFlag);
    }

    private void OnFlag(bool enabled)
    {
        if (enabled)
            return;

        foreach (var (uid, dose) in _doses.ToArray())
            Stop(uid, dose);
        var items = AllEntityQuery<WGPrivateDoseComponent>();
        while (items.MoveNext(out var item, out _))
            QueueDel(item);
        EntityManager.System<IntimacyFluidSystem>().ClearWorldFluid("WGRoseglow", "WGSunbright",
            "WGRoseglowExtract", "WGSunbrightExtract");
    }

    /// <summary>Without the server switches and the player's own opt-in a dose does nothing at all.</summary>
    private bool Affects(EntityUid uid, ICommonSession player) => WolfgateCVars.AllowsAphrodisiacs(_cfg)
        && player.Status == SessionStatus.InGame && player.AttachedEntity == uid
        && _sessions.OptedIn(uid) && _consent.HasStrictConsent(uid, DrinkConsent) && _arousal.CanBeAroused((uid, null));

    private void OnDrank(Entity<GenitalsComponent> body, ref WGDrankEvent args)
    {
        if (!args.Forced && WolfgateCVars.AllowsUrination(_cfg))
            EntityManager.System<BladderSystem>().Drink(body.Owner, args.Drunk.Volume.Float());
    }

    /// <summary>The strength follows the units left in the blood, however they got there.</summary>
    private void OnMetabolized(Entity<GenitalsComponent> body, ref WGAphrodisiacMetabolizedEvent args)
    {
        var blood = args.Blood;
        float Units(string id) => blood.GetTotalPrototypeQuantity(id).Float();
        Apply(body.Owner, Units("WGRoseglow") + 2 * Units("WGRoseglowExtract"),
            Units("WGSunbright") + 2 * Units("WGSunbrightExtract"), Linger);
    }

    private void OnUse(Entity<WGPrivateDoseComponent> ent, ref UseInHandEvent args)
    {
        if (args.Handled || ent.Comp.Effect == Aphrodisiac.None || !_hands.IsHolding(args.User, ent)
            || EntityManager.IsQueuedForDeletion(ent))
            return;

        args.Handled = true;
        if (ent.Comp.Synthetic && !EntityManager.System<WGNeurowareSystem>().RunsPrograms(args.User))
        {
            _popup.PopupEntity(Loc.GetString("wg-intimacy-dose-host"), args.User, args.User);
            return;
        }

        var units = ent.Comp.Synthetic ? 8 : 4;
        if (Apply(args.User, ent.Comp.Effect == Aphrodisiac.Roseglow ? units : 0,
                ent.Comp.Effect == Aphrodisiac.Sunbright ? units : 0, TabletTime))
            QueueDel(ent);
        else
            _popup.PopupEntity(Loc.GetString("wg-intimacy-dose-nothing"), args.User, args.User);
    }

    private bool Apply(EntityUid uid, float rose, float sun, TimeSpan time)
    {
        var profile = _proto.Index(AphrodisiacView.Profile);
        var roseTier = profile.TierAt(rose);
        var sunTier = profile.TierAt(sun);
        if (roseTier < 0 && sunTier < 0 || !TryComp<ActorComponent>(uid, out var actor)
            || !Affects(uid, actor.PlayerSession))
            return false;

        var now = _time.CurTime;
        if (!_doses.TryGetValue(uid, out var dose) || dose.Player != actor.PlayerSession)
        {
            dose = new Dose(actor.PlayerSession) { NextGain = now + TimeSpan.FromSeconds(5) };
            _doses[uid] = dose;
        }

        var before = (dose.Rose.Tier, dose.Sun.Tier);
        Raise(ref dose.Rose, roseTier, now + time);
        Raise(ref dose.Sun, sunTier, now + time);
        if (before == (dose.Rose.Tier, dose.Sun.Tier))
            return true;

        string? line = null;
        if (before.Item1 < 0 && dose.Rose.Tier >= 0)
        {
            _alerts.ShowAlert(uid, RoseAlert);
            line = "wg-intimacy-dose-start-Roseglow";
        }
        if (before.Item2 < 0 && dose.Sun.Tier >= 0)
        {
            _alerts.ShowAlert(uid, SunAlert);
            line = line == null ? "wg-intimacy-dose-start-Sunbright" : "wg-intimacy-dose-start-both";
        }
        if (line != null)
            dose.NextLine = now + TimeSpan.FromSeconds(_random.Next(15, 25));
        Send(dose, line);
        return true;
    }

    /// <summary>A weak trace in the blood never cuts a stronger tablet short.</summary>
    private void Raise(ref Strength current, int tier, TimeSpan until)
    {
        if (tier < 0 || tier < current.Tier && current.Until > until)
            return;

        current.Tier = tier;
        if (until > current.Until)
            current.Until = until;
    }

    private void Send(Dose dose, string? line = null)
    {
        if (dose.Player.Status == SessionStatus.InGame)
            RaiseNetworkEvent(new AphrodisiacView(dose.Rose.Tier, dose.Sun.Tier, line),
                Filter.SinglePlayer(dose.Player), recordReplay: false);
    }

    private void Stop(EntityUid uid, Dose dose, string? line = null)
    {
        _doses.Remove(uid);
        dose.Rose.Tier = dose.Sun.Tier = -1;
        _alerts.ClearAlert(uid, RoseAlert);
        _alerts.ClearAlert(uid, SunAlert);
        Send(dose, line);
    }

    /// <summary>Boost only the owner's own interactions. Preserve zero sensitivity and the profile cap.</summary>
    internal int Sensitivity(EntityUid uid)
    {
        var value = _sessions.Settings(uid).Sensitivity;
        if (_doses.TryGetValue(uid, out var dose) && dose.Sun.Tier >= 0 && Affects(uid, dose.Player))
            return Math.Min(200, value * (100 + AphrodisiacView.Bonus(dose.Sun.Tier)) / 100);
        return value;
    }

    /// <summary>End on loss of consent, control or eligibility. Recovery skips pulses without banking them.</summary>
    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = _time.CurTime;
        if (_doses.Count == 0 || now < _nextCheck)
            return;

        _nextCheck = now + TimeSpan.FromSeconds(0.2);
        foreach (var (uid, dose) in _doses.ToArray())
        {
            if (!Affects(uid, dose.Player))
            {
                Stop(uid, dose);
                continue;
            }

            var rose = dose.Rose.Tier >= 0 && now >= dose.Rose.Until;
            var sun = dose.Sun.Tier >= 0 && now >= dose.Sun.Until;
            if (rose)
            {
                dose.Rose.Tier = -1;
                _alerts.ClearAlert(uid, RoseAlert);
            }
            if (sun)
            {
                dose.Sun.Tier = -1;
                _alerts.ClearAlert(uid, SunAlert);
            }
            if (dose.Rose.Tier < 0 && dose.Sun.Tier < 0)
            {
                Stop(uid, dose, "wg-intimacy-dose-end");
                continue;
            }
            if (rose || sun)
                Send(dose);

            var awake = _blocker.CanConsciouslyPerformAction(uid);
            if (now >= dose.NextGain)
            {
                dose.NextGain = now + TimeSpan.FromSeconds(10);
                if (awake && dose.Rose.Tier >= 0 && !_sessions.Recovering(uid))
                    _arousal.TryAdjustArousal((uid, null), AphrodisiacView.Gain(dose.Rose.Tier), DrinkConsent);
            }
            if (now < dose.NextLine)
                continue;
            dose.NextLine = now + TimeSpan.FromSeconds(_random.Next(20, 36));
            if (awake)
                Send(dose, Line(dose));
        }
    }

    /// <summary>One of three lines for the current drug and strength, never the same twice in a row.</summary>
    private string Line(Dose dose)
    {
        var rose = dose.Rose.Tier >= 0 && (dose.Sun.Tier < 0 || _random.Prob(0.5f));
        var key = $"wg-intimacy-dose-{(rose ? Aphrodisiac.Roseglow : Aphrodisiac.Sunbright)}-{(rose ? dose.Rose.Tier : dose.Sun.Tier)}";
        var lines = Enumerable.Range(1, 3).Select(i => $"{key}-{i}").Where(l => l != dose.LastLine).ToArray();
        return dose.LastLine = _random.Pick(lines);
    }
}
