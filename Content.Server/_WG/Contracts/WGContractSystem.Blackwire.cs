using System.Linq;
using Content.Server.Power.EntitySystems;
using Content.Server._WG.Underground;
using Content.Shared._Mono.CCVar;
using Content.Shared._Mono.Traits.Physical;
using Content.Shared._NF.Bank.Components;
using Content.Shared._WG.Contracts;
using Content.Shared._WG.Traders;
using Content.Shared.Database;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.Interaction.Events;
using Content.Shared.PDA;
using Content.Shared.Preferences;
using Content.Shared.Verbs;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Network;

namespace Content.Server._WG.Contracts;

/// <summary>One transferable token against a reserve on the PDA owner's character account.</summary>
public sealed partial class WGContractSystem
{
    [Dependency] private SharedDoAfterSystem _doAfter = default!;

    private const string WireRecovery = "WGContractBlackwire";
    private readonly Dictionary<EntityUid, Wire> _wires = new();
    private readonly HashSet<NetUserId> _skimmed = new();

    private sealed class Wire(EntityUid token, WGContractHolder owner, int slot, bool persistent,
        int amount, HashSet<NetUserId> excluded, TimeSpan now)
    {
        public readonly EntityUid Token = token;
        public readonly WGContractHolder Owner = owner;
        public readonly int Slot = slot;
        public readonly bool Persistent = persistent;
        public readonly int Amount = amount;
        public readonly int Fee = (int) (amount * 15L / 100);
        public readonly HashSet<NetUserId> Excluded = excluded;
        public readonly TimeSpan Ready = now + TimeSpan.FromMinutes(2);
        public readonly TimeSpan Expires = now + TimeSpan.FromMinutes(15);
        public TimeSpan? Reversal;
        public TimeSpan NextPing = now;
        public MapCoordinates? Ping;
        public WGContract? Job;
        public bool Saving;
    }

    private void InitializeBlackwire()
    {
        SubscribeLocalEvent<WGBlackwireSkimmerComponent, UseInHandEvent>(OnSkimmerUsed);
        SubscribeLocalEvent<WGBlackwireSkimmerComponent, DoAfterAttemptEvent<WGSkimDoAfterEvent>>(CheckHeldPda);
        SubscribeLocalEvent<WGBlackwireSkimmerComponent, WGSkimDoAfterEvent>(OnSkim);
        SubscribeLocalEvent<WGBlackwireTokenComponent, WGLaunderDoAfterEvent>(OnLaunder);
        SubscribeLocalEvent<WGBlackwireTokenComponent, ExaminedEvent>(OnTokenExamined);
        SubscribeLocalEvent<BankATMComponent, GetVerbsEvent<AlternativeVerb>>(OnReversalVerb);
    }

    /// <summary>Only the part in each successive band is exposed. Whole credits round down.</summary>
    internal static int Skimmable(int balance)
    {
        if (balance <= 100_000)
            return 0;

        return (int) ((Math.Min(balance, 1_000_000) - 100_000) / 10
            + Math.Clamp(balance - 1_000_000, 0, 4_000_000) * 15L / 100
            + Math.Max(0, balance - 5_000_000) / 5);
    }

    private bool Account(EntityUid body, WGContractHolder who, out int slot, out int balance, out bool persistent)
    {
        slot = balance = 0;
        persistent = false;
        if (!_cfg.GetCVar(MonoCVars.DepositEnabled) || !_mobState.IsAlive(body)
            || HasComp<IronmanComponent>(body) || !HasComp<BankAccountComponent>(body)
            || !_players.TryGetSessionById(who.User, out var session) || session.AttachedEntity != body
            || session.Status != SessionStatus.InGame || _bank.ViperPaymentPending(who.User)
            || !_prefs.TryGetCachedPreferences(who.User, out var prefs)
            || prefs.SelectedCharacter is not HumanoidCharacterProfile profile || profile.Name != who.Character)
            return false;

        slot = prefs.SelectedCharacterIndex;
        balance = profile.BankBalance;
        persistent = session.Channel.AuthType.HasStaticUserId();
        return true;
    }

    private bool ReadPda(EntityUid user, EntityUid pda, out WGContractHolder victim, out int slot,
        out int amount, out bool persistent)
    {
        victim = default;
        slot = amount = 0;
        persistent = false;
        if (!_hands.IsHolding(user, pda) || !_mobState.IsAlive(user) || !IsIndependent(user)
            || HolderOf(user) is not { } thief || !Account(user, thief, out _, out _, out var thiefPersistent)
            || !TryComp<PdaComponent>(pda, out var device) || device.PdaOwner is not { } owner
            || TerminatingOrDeleted(owner) || HolderOf(owner) is not { } who
            || !TryComp<IdCardOwnerComponent>(device.ContainedId, out var card) || card.UserId != who.User
            || _skimmed.Contains(who.User) || _crews.CrewMembers(thief.User).Contains(who.User)
            || !Account(owner, who, out slot, out var balance, out persistent) || thiefPersistent != persistent)
            return false;

        victim = who;
        amount = Skimmable(balance - _bank.ViperHold(who.User, slot));
        return amount > 0;
    }

    private void OnSkimmerUsed(Entity<WGBlackwireSkimmerComponent> ent, ref UseInHandEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;
        var mob = args.User;
        var pda = _hands.EnumerateHeld(mob).FirstOrDefault(uid => HasComp<PdaComponent>(uid));
        if (!pda.Valid || !ReadPda(mob, pda, out _, out _, out _, out _))
        {
            _popup.PopupEntity(Loc.GetString("wg-wire-denied"), mob, mob);
            return;
        }

        _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, mob, 30f, new WGSkimDoAfterEvent(), ent, pda, ent)
        {
            NeedHand = true,
            BreakOnMove = true,
            BreakOnDamage = true,
            AttemptFrequency = AttemptFrequency.EveryTick,
        });
    }

    private void CheckHeldPda(Entity<WGBlackwireSkimmerComponent> ent, ref DoAfterAttemptEvent<WGSkimDoAfterEvent> args)
    {
        if (args.DoAfter.Args.Target is not { } pda || !_hands.IsHolding(args.DoAfter.Args.User, pda))
            args.Cancel();
    }

    private void OnSkim(Entity<WGBlackwireSkimmerComponent> ent, ref WGSkimDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || TerminatingOrDeleted(ent.Owner))
            return;

        args.Handled = true;
        var mob = args.User;
        if (args.Target is not { } pda || !_hands.IsHolding(mob, ent.Owner) || HolderOf(mob) is not { } thief
            || !ReadPda(mob, pda, out var victim, out var slot, out var amount, out var persistent))
        {
            _popup.PopupEntity(Loc.GetString("wg-wire-denied"), mob, mob);
            return;
        }

        var token = SpawnAtPosition("WGBlackwireToken", Transform(mob).Coordinates);
        var excluded = _crews.CrewMembers(thief.User).Concat(_crews.CrewMembers(victim.User)).ToHashSet();
        var wire = new Wire(token, victim, slot, persistent, amount, excluded, _timing.CurTime);
        _wires.Add(token, wire);
        _skimmed.Add(victim.User);
        _bank.ChangeViperHold(victim.User, slot, amount);
        // Free the active hand before deferred deletion.
        _hands.TryDrop(mob, ent.Owner, checkActionBlocker: false, doDropInteraction: false);
        QueueDel(ent.Owner);
        _hands.PickupOrDrop(mob, token);
        TrackWire(wire, _timing.CurTime);
        _heat.Sold(mob, mob, Transform(mob).GridUid ?? mob, 1_000_000,
            "wg-wire-fraud", ("wg-hollow-heat", "wg-wire-warrant"), Math.Max(25000, amount));
        Tell(victim, Loc.GetString("wg-wire-alert", ("amount", amount)));
        Tell(thief, Loc.GetString("wg-wire-taken", ("amount", amount), ("net", amount - wire.Fee)));
        _adminLog.Add(LogType.Action, LogImpact.High,
            $"Blackwire {ToPrettyString(token)} reserved {amount} from {victim.User} slot {slot} for {ToPrettyString(mob):player}");
    }

    private bool Live(Wire wire) => !wire.Saving && !TerminatingOrDeleted(wire.Token)
        && _timing.CurTime < wire.Expires && (wire.Reversal == null || _timing.CurTime < wire.Reversal);

    private void OnReversalVerb(Entity<BankATMComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract || HolderOf(user) is not { } who
            || !_skimmed.Contains(who.User) || !_wires.Values.Any(w => Current(w.Owner) == who && Live(w) && w.Reversal == null))
            return;

        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("wg-wire-reverse"),
            Act = () => RequestReversal(ent.Owner, user),
        });
    }

    internal void RequestReversal(EntityUid atm, EntityUid user)
    {
        if (!HasComp<BankATMComponent>(atm) || !this.IsPowered(atm, EntityManager)
            || !_interaction.InRangeUnobstructed(user, atm, 2f, popup: false) || HolderOf(user) is not { } who
            || _wires.Values.FirstOrDefault(w => Current(w.Owner) == who && Live(w) && w.Reversal == null) is not { } wire)
            return;

        wire.Reversal = _timing.CurTime + TimeSpan.FromMinutes(5);
        Tell(who, Loc.GetString("wg-wire-reversing"));
    }

    private void OnTokenExamined(Entity<WGBlackwireTokenComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange || !_wires.TryGetValue(ent.Owner, out var wire))
            return;

        var now = _timing.CurTime;
        args.PushMarkup(Loc.GetString("wg-wire-examine", ("net", wire.Amount - wire.Fee),
            ("wait", Math.Max(0, (int) Math.Ceiling((wire.Ready - now).TotalSeconds))),
            ("left", Math.Max(0, (int) Math.Ceiling((wire.Expires - now).TotalSeconds)))));
    }
}
