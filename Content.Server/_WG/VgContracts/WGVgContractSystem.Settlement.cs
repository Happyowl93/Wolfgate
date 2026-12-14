using System.Linq;
using Content.Server._WG.Contracts;
using Content.Server._WG.RoundSetup;
using Content.Server._WG.ShiftEnd;
using Content.Shared._WG.VgContracts;
using Content.Shared.Database;
using Robust.Shared.Enums;

namespace Content.Server._WG.VgContracts;

/// <summary>Signing reserves, crew pay and expiry of private contracts.</summary>
public sealed partial class WGVgContractSystem
{
    [Dependency] private WGRoundSetupSystem _crews = default!;
    [Dependency] private WGShiftEndSystem _shift = default!;

    private static readonly TimeSpan OfferLifetime = TimeSpan.FromMinutes(45);
    private static readonly TimeSpan WorkLifetime = TimeSpan.FromHours(4);

    private bool Eligible(WGContractHolder person) =>
        _players.TryGetSessionById(person.User, out var session) && session.Status == SessionStatus.InGame
        && _newbie.TryGetTagged(session, out var tagged) && !tagged;

    private static int SigningCost(WGVgContract contract, int price) =>
        contract.PayMode == WGVgPayMode.Secured ? price : WGVgContractRules.Before(price, contract.PayMode);

    /// <summary>A hold leaves the balance intact, including when a client disconnects or a round ends.</summary>
    private void Hold(WGVgContract contract, int amount)
    {
        if (contract.PayMode != WGVgPayMode.Secured || contract.Reserved == amount)
            return;

        _bank.ChangeViperHold(contract.Client.User, contract.Client.Character, amount - contract.Reserved);
        contract.Reserved = amount;
    }

    private void ReleaseShare(WGVgContract contract, WGVgTarget target)
    {
        if (contract.Reserved > 0)
            Hold(contract, Math.Max(0, contract.Reserved - WGVgContractRules.Share(contract.Price, contract.Targets.IndexOf(target), contract.Targets.Count)));
    }

    /// <summary>Freeze crew membership when signing. A client or concealed target cannot share the proceeds.</summary>
    private List<WGContractHolder> Signers(WGVgContract contract, WGContractHolder signer)
    {
        var crew = new List<WGContractHolder> { signer };
        foreach (var (_, body) in _crews.CrewInRound(signer.User))
        {
            if (IsViper(body) && _holders.HolderOf(body) is { } member && !crew.Contains(member)
                && member != contract.Client && !Hidden(contract, member))
                crew.Add(member);
        }

        return crew;
    }

    /// <summary>Collect once, then split earned pay between available signatories. Advances stay with the signer for refunds.</summary>
    private bool Disburse(WGVgContract contract, int amount)
    {
        if (Receiver(contract) is not { } lead)
            return false;

        var held = contract.Reserved;
        if (contract.PayMode == WGVgPayMode.Secured && held < amount)
            return false;
        Hold(contract, held - amount);
        if (!Transfer(contract.Client, lead, amount))
        {
            Hold(contract, held);
            return false;
        }

        var mates = contract.Crew.Where(m => m != lead && CanReceive(m)).ToList();
        for (var i = 0; i < mates.Count; i++)
        {
            var share = WGVgContractRules.Share(amount, i + 1, mates.Count + 1);
            if (!Transfer(lead, mates[i], share))
                _adminLog.Add(LogType.Action, LogImpact.High,
                    $"Viper contract #{contract.Id}: {lead.Character} retained {mates[i].Character}'s share of {share}");
        }

        return true;
    }

    /// <summary>Settle confirmed debts during emergency shutdown and release unearned balances.</summary>
    internal void ExpireContracts(bool ending = false)
    {
        foreach (var contract in _contracts.Values.Where(c => c.Live).ToList())
        {
            if (ending && contract.Due > 0 && Body(contract.Client) is { } client)
                Pay(client, contract.Id);

            if (!contract.Live || contract.Status == WGVgContractStatus.Owed
                || !ending && contract.Expires > _timing.CurTime)
                continue;

            if (ending && contract.Status is (WGVgContractStatus.Active or WGVgContractStatus.Disputed or WGVgContractStatus.Awaiting) && contract.Signer is { } signer)
            {
                var refund = contract.Targets.Count == 0 ? contract.Before : contract.Targets
                    .Select((t, i) => t.State == WGVgTargetState.Done ? 0
                        : WGVgContractRules.Share(contract.Before, i, contract.Targets.Count)).Sum();
                if (refund > 0 && Transfer(signer, contract.Client, refund))
                {
                    contract.Paid -= refund;
                    _take -= refund;
                }
                else if (refund > 0)
                {
                    _adminLog.Add(LogType.Action, LogImpact.High, $"Viper contract #{contract.Id}: could not refund {refund} at shift end");
                }
            }

            Hold(contract, contract.Due);
            if (contract.Due > 0)
                contract.Status = WGVgContractStatus.Owed;
            else
                Close(contract, WGVgCloseReason.Expired);
            Notify(contract.Client, Loc.GetString("wg-vg-contracts-notify-expired", ("id", contract.Id)));
            PushAll();
        }
    }

    /// <summary>Only the client may accept or release an unverified share.</summary>
    public string? Review(EntityUid mob, int id, int index, bool accept)
    {
        if (!TryLive(id, out var contract) || contract.Client != _holders.HolderOf(mob)
            || contract.Status != WGVgContractStatus.Active || index < 0 || index >= contract.Targets.Count
            || contract.Targets[index] is not { State: WGVgTargetState.Review } target)
            return NoContract;

        _adminLog.Add(LogType.Action, LogImpact.Medium,
            $"{ToPrettyString(mob):player} reviewed {target.Name} on Viper contract #{id}, accepted: {accept}");
        target.State = WGVgTargetState.Pending;
        if (accept)
            TargetDone(contract, target);
        else
            TargetGone(contract, target);
        return null;
    }
}
