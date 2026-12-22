using System.Linq;
using Content.Shared._Common.Consent;
using Content.Shared._WG.CCVar;
using Content.Shared._WG.Genitals.Components;
using Content.Shared._WG.Genitals.Systems;
using Content.Shared.GameTicking;
using Robust.Shared.Configuration;
using Robust.Shared.Timing;
using Content.Shared._WG.Intimacy;
using Content.Shared._WG.MeridianTraits.Hemophage;
using Robust.Shared.Enums;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Server._WG.Intimacy;

/// <summary>Handle voluntary sips, private drink decisions and cancellable timed effects.</summary>
public sealed partial class InteractionDrinkSystem : EntitySystem
{
    [Dependency] private IGameTiming _time = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private GenitalConsentSystem _consent = default!;
    [Dependency] private SharedArousalSystem _arousal = default!;
    private IntimacySystem _sessions = default!;

    private static readonly ProtoId<ConsentTogglePrototype> DrinkConsent = "WGAphrodisiacs";
    private readonly Dictionary<EntityUid, DrinkOffer> _drinks = new();
    private readonly Dictionary<EntityUid, TimeSpan> _nextOffer = new();
    private int _drinkToken;
    private TimeSpan _drinkCheck;

    private sealed class DrinkOffer(ICommonSession player, int token, Aphrodisiac choices, TimeSpan deadline)
    {
        public readonly ICommonSession Player = player;
        public readonly int Token = token;
        public Aphrodisiac Choices = choices;
        public TimeSpan Deadline = deadline;
        public bool Active;
        public TimeSpan NextGain;
    }

    public override void Initialize()
    {
        base.Initialize();
        _sessions = EntityManager.System<IntimacySystem>();
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ =>
        {
            _drinks.Clear();
            _nextOffer.Clear();
        });
        SubscribeLocalEvent<GenitalsComponent, WGDrankEvent>(OnDrank);
        SubscribeNetworkEvent<AphrodisiacReply>(OnDrinkReply);
        Subs.CVar(_cfg, WolfgateCVars.AphrodisiacsEnabled, OnDrinkFlag);
        Subs.CVar(_cfg, WolfgateCVars.IntimacyEnabled, OnDrinkFlag);
        Subs.CVar(_cfg, WolfgateCVars.AnatomyEnabled, OnDrinkFlag);
        Subs.CVar(_cfg, WolfgateCVars.NsfwEnabled, OnDrinkFlag);
    }

    private void OnDrinkFlag(bool enabled)
    {
        if (enabled)
            return;

        foreach (var (uid, offer) in _drinks.ToArray())
            StopDrink(uid, offer);
        _nextOffer.Clear();
    }

    private bool CanUseDrink(EntityUid uid, ICommonSession player)
    {
        return WolfgateCVars.AllowsAphrodisiacs(_cfg) && player.Status == SessionStatus.InGame
            && player.AttachedEntity == uid && _sessions.Eligible(uid) && _consent.HasStrictConsent(uid, DrinkConsent)
            && _arousal.CanBeAroused((uid, null)) && TryComp<ActorComponent>(uid, out var actor)
            && actor.PlayerSession == player;
    }

    /// <summary>Inspect the actual voluntary sip. Further sips cannot renew an offer or stack a dose.</summary>
    private void OnDrank(Entity<GenitalsComponent> body, ref WGDrankEvent args)
    {
        var uid = body.Owner;
        if (args.Forced || !_cfg.GetCVar(WolfgateCVars.AphrodisiacsEnabled) || _drinks.ContainsKey(uid)
            || _nextOffer.GetValueOrDefault(uid) > _time.CurTime)
            return;

        var choices = Aphrodisiac.None;
        if (args.Drunk.GetTotalPrototypeQuantity("WGRoseglow") >= 1)
            choices |= Aphrodisiac.Roseglow;
        if (args.Drunk.GetTotalPrototypeQuantity("WGSunbright") >= 1)
            choices |= Aphrodisiac.Sunbright;
        if (choices == Aphrodisiac.None || !TryComp<ActorComponent>(uid, out var actor)
            || !CanUseDrink(uid, actor.PlayerSession))
            return;

        var offer = new DrinkOffer(actor.PlayerSession, ++_drinkToken, choices, _time.CurTime + TimeSpan.FromSeconds(20));
        _drinks.Add(uid, offer);
        SendDrink(offer);
    }

    private void OnDrinkReply(AphrodisiacReply reply, EntitySessionEventArgs args)
    {
        var player = args.SenderSession;
        if (player.AttachedEntity is not { } uid || !_drinks.TryGetValue(uid, out var offer)
            || offer.Player != player || offer.Token != reply.Token)
            return;

        if (reply.Choice == Aphrodisiac.None || !CanUseDrink(uid, player) || _time.CurTime >= offer.Deadline)
        {
            StopDrink(uid, offer);
            return;
        }

        if (offer.Active || reply.Choice is not (Aphrodisiac.Roseglow or Aphrodisiac.Sunbright)
            || (offer.Choices & reply.Choice) == 0)
            return;

        offer.Active = true;
        offer.Choices = reply.Choice;
        offer.Deadline = _time.CurTime + TimeSpan.FromMinutes(1);
        offer.NextGain = _time.CurTime + TimeSpan.FromSeconds(5);
        SendDrink(offer);
    }

    private void SendDrink(DrinkOffer offer)
    {
        if (offer.Player.Status == SessionStatus.InGame)
            RaiseNetworkEvent(new AphrodisiacView(offer.Token, offer.Choices, offer.Active, offer.Deadline),
                Filter.SinglePlayer(offer.Player), recordReplay: false);
    }

    internal void Interrupt(EntityUid body)
    {
        if (_drinks.TryGetValue(body, out var drink))
            StopDrink(body, drink);
    }

    private void StopDrink(EntityUid uid, DrinkOffer offer)
    {
        _drinks.Remove(uid);
        _nextOffer[uid] = _time.CurTime + TimeSpan.FromSeconds(10);
        offer.Choices = Aphrodisiac.None;
        SendDrink(offer);
    }

    /// <summary>Boost only the owner's accepted interactions. Preserve zero sensitivity and the profile cap.</summary>
    internal int Sensitivity(EntityUid uid)
    {
        var value = _sessions.Settings(uid).Sensitivity;
        if (_drinks.TryGetValue(uid, out var drink) && drink.Active && drink.Choices == Aphrodisiac.Sunbright
            && _time.CurTime < drink.Deadline && CanUseDrink(uid, drink.Player))
            return Math.Min(200, value * 3 / 2);
        return value;
    }

    /// <summary>End on loss of consent, control or eligibility. Recovery skips pulses without banking them.</summary>
    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = _time.CurTime;
        if (_drinks.Count == 0 || now < _drinkCheck)
            return;

        _drinkCheck = now + TimeSpan.FromSeconds(0.2);
        foreach (var (uid, drink) in _drinks.ToArray())
        {
            if (now >= drink.Deadline || !CanUseDrink(uid, drink.Player))
            {
                StopDrink(uid, drink);
                continue;
            }

            if (!drink.Active || drink.Choices != Aphrodisiac.Roseglow || now < drink.NextGain)
                continue;

            drink.NextGain += TimeSpan.FromSeconds(10);
            if (!_sessions.Recovering(uid))
                _arousal.TryAdjustArousal((uid, null), 4, DrinkConsent);
        }
    }
}
