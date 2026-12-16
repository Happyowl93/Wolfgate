using Content.Server._WG.Underground;
using Content.Server.Store.Systems;
using System.Linq;
using Content.Server._WG.Traders;
using Content.Server._WG.TradeGoods;
using Content.Server._WG.TradeGoods.Systems;
using Content.Server._WG.WolfChem.Narcotics;
using Content.Shared._WG.Contracts;
using Content.Shared._WG.TradeGoods;
using Content.Shared.Database;
using Content.Shared.GameTicking;
using Content.Shared.Interaction;
using Content.Shared.Roles.Jobs;
using Content.Shared.Verbs;
using Robust.Shared.Utility;
using Robust.Shared.Prototypes;

namespace Content.Server._WG.Contracts;

/// <summary>The Fixer's ledger. Signatures belong to characters, including after a crew change.</summary>
public sealed partial class WGContractSystem
{
    [Dependency] private SharedJobSystem _jobs = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private WGNarcoticHeatSystem _heat = default!;
    [Dependency] private WGTradeMarketSystem _market = default!;

    private const string Fixer = "WGContractorHollow";
    private const string Introduction = "WGContractHollowLastOrder";
    private const string HollowBoard = "Hollow";
    private readonly HashSet<WGContractHolder> _contacts = new();
    private readonly Dictionary<WGContractHolder, List<(EntProtoId Item, int? Count)>> _unclaimed = new();

    private void InitializeUnderground()
    {
        SubscribeLocalEvent<WGHollowLedgerComponent, GetVerbsEvent<AlternativeVerb>>(OnCrewSignatures);
        SubscribeLocalEvent<WGHollowContactComponent, TraderActionEvent>(OnContact);
        SubscribeLocalEvent<WGHollowVendorComponent, MapInitEvent>(OnVendorInit, after: [typeof(StoreSystem)]);
        SubscribeLocalEvent<WGTradeSaleEvent>(OnFreightFenced);
    }

    /// <summary>A Vagrant keeps their contacts for this round after visiting or delivering the introduction.</summary>
    public bool KnowsHollow(EntityUid mob) =>
        HolderOf(mob) is { } holder && _contacts.Contains(holder) && IsIndependent(mob);

    /// <summary>The original job on the mind decides eligibility, even with a different ID or a custom title.</summary>
    public bool IsIndependent(EntityUid mob) =>
        _mind.TryGetMind(mob, out var mind, out _) && _jobs.MindTryGetJobId(mind, out var job)
        && job == SharedGameTicker.FallbackOverflowJob;

    private bool PrivateJob(WGContract contract) => _proto.Index(contract.Prototype).Contractor == Fixer;

    private bool AtLedger(EntityUid mob, EntityUid board, EntityUid home) =>
        CompOrNull<WGContractBoardComponent>(board)?.Board == HollowBoard
        && _station.GetOwningStation(board) == home && _mobState.IsAlive(mob)
        && _interaction.InRangeUnobstructed(mob, board, 2.5f, popup: false);

    private bool CanSign(EntityUid mob, WGContractHolder who, WGContract job)
    {
        if (job.Status != WGContractStatus.Active || job.Signatures is not { } signed
            || job.User is not { } lead || signed.Any(h => h.User == who.User)
            || !_crews.CrewMembers(lead).Contains(who.User) || !IsIndependent(mob))
            return false;

        var slots = CrewSlots(who.User);
        return slots.Held < slots.Slots && !ActiveForCrew(who.User).Any(PrivateJob)
            && RookRestriction(who, _proto.Index(job.Prototype)) == null;
    }

    private void OnCrewSignatures(Entity<WGHollowLedgerComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        var mob = args.User;
        if (!args.CanAccess || !args.CanInteract || HolderOf(mob) is not { } who)
            return;

        foreach (var job in _contracts.Values.Where(c => CanSign(mob, who, c)))
        {
            args.Verbs.Add(new AlternativeVerb
            {
                Text = Loc.GetString("wg-hollow-sign", ("id", job.Id), ("title", Title(job))),
                Act = () => Sign(mob, ent, job),
            });
        }
    }

    /// <summary>Sign exactly one live job at the board. A late crew invite alone grants no stake.</summary>
    public bool Sign(EntityUid mob, EntityUid board, WGContract job)
    {
        if (HolderOf(mob) is not { } who || Get(job.Id) != job || !AtLedger(mob, board, job.Home)
            || !CanSign(mob, who, job) || !job.Signatures!.Add(who))
            return false;

        _adminLog.Add(LogType.Action, LogImpact.Low, $"{ToPrettyString(mob):player} signed on to contract #{job.Id}");
        Tell(who, Loc.GetString("wg-hollow-signed", ("title", Title(job))));
        _dirty = true;
        return true;
    }

    /// <summary>Count a sealed NPC shipment once. The chute's cash is an advance against the advertised total.</summary>
    private void OnFreightFenced(WGTradeSaleEvent sale)
    {
        if (!_market.IsSealedOnly(sale.Chute) || !TryComp<WGTradeOriginComponent>(sale.Crate, out var origin)
            || origin.Run == null || HolderOf(sale.Seller) is not { } who)
            return;

        foreach (var job in _contracts.Values)
        {
            if (job.Status != WGContractStatus.Active || job.Signatures?.Contains(who) != true
                || _proto.Index(job.Prototype).Objective is not WGContractFence
                || job.Shipment != null && !job.Shipment.Contains(sale.Crate)
                || !job.Fenced.Add(sale.Crate))
                continue;

            job.Reward = Math.Max(0, job.Reward - Math.Max(0, sale.Amount));
            _dirty = true;
            if (++job.Delivered >= job.Count)
                Complete(job);
            return;
        }
    }

    /// <summary>Complete the legal introduction without heat. A criminal settlement heats only its signatories.</summary>
    private void SettleUnderground(WGContract contract, WGContractHolder member)
    {
        if (contract.Prototype == Introduction)
        {
            if (contract.User == member.User)
                _contacts.Add(member);
            return;
        }

        if (contract.Signatures == null || MobOf(member) is not { } body || TerminatingOrDeleted(body))
            return;

        var heat = _proto.Index(contract.Prototype).Heat;
        _heat.Sold(body, body, Transform(body).GridUid ?? contract.Home, heat,
            "wg-hollow-evidence", ("wg-hollow-heat", "wg-hollow-warrant"));
    }

    /// <summary>Set aside one physical award per completed contract if the holder is unavailable.</summary>
    private void Award(WGContractHolder holder, EntProtoId item, int? count = null)
    {
        if (MobOf(holder) is { } mob && !TerminatingOrDeleted(mob))
        {
            if (count is { } amount)
                GiveCredits(mob, item, amount);
            else
                _hands.PickupOrDrop(mob, SpawnAtPosition(item, Transform(mob).Coordinates));
        }
        else
            _unclaimed.GetOrNew(holder).Add((item, count));
    }
}
