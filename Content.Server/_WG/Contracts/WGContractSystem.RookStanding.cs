using Content.Server._WG.Underground;
using Content.Shared._WG.Contracts;
using Content.Shared.Store.Components;

namespace Content.Server._WG.Contracts;

/// <summary>Rook's stock and repeat limits for private work.</summary>
public sealed partial class WGContractSystem
{
    private static readonly TimeSpan RepeatDelay = TimeSpan.FromMinutes(20);
    private readonly Dictionary<(WGContractHolder, string), TimeSpan> _repeats = new();
    private readonly Dictionary<WGContractHolder, TimeSpan> _privateOffers = new();

    /// <summary>Private offers and the first restricted stock open with tier three.</summary>
    private int PrivateOfferStanding => Rank(RankForTier(3)).From;

    /// <summary>Rook sells the travelling case with the second band of stock.</summary>
    private int CaseStanding => Rank(RankForTier(4)).From;

    /// <summary>Rook uses the shared thresholds and a local name for each non-negative rank.</summary>
    private string RankLabel(string client, int index)
    {
        var rank = Rank(index);
        if (client != Fixer || rank.From < 0)
            return Loc.GetString(rank.Name);

        if (rank.FirstLook && index > FirstLookRank())
            return Loc.GetString("wg-hollow-partner");
        return Loc.GetString(rank.FirstLook ? "wg-hollow-inner" : rank.Tier switch
        {
            5 => "wg-hollow-operator",
            4 => "wg-hollow-trusted",
            3 => "wg-hollow-associate",
            _ => "wg-hollow-outsider",
        });
    }

    /// <summary>A signer must wait before taking the same job again.</summary>
    private string? RepeatRestriction(WGContractHolder who, WGContractPrototype template)
    {
        var remaining = _repeats.GetValueOrDefault((who, template.ID)) - _timing.CurTime;
        return remaining > TimeSpan.Zero
            ? Loc.GetString("wg-hollow-repeat", ("minutes", (int) Math.Ceiling(remaining.TotalMinutes)))
            : null;
    }

    /// <summary>Gate only this machine's cloned listings, preserving the original prices and conditions.</summary>
    private void OnVendorInit(Entity<WGHollowVendorComponent> ent, ref MapInitEvent args)
    {
        var store = Comp<StoreComponent>(ent);
        foreach (var listing in store.FullListingsCatalog)
        {
            if (!listing.Categories.Overlaps(store.Categories)
                || !listing.OriginalCost.TryGetValue("Telecrystal", out var price) || price < 15)
                continue;

            var points = price.Int() switch
            {
                >= 70 => Rank(FirstLookRank()).From,
                >= 40 => Rank(RankForTier(5)).From,
                >= 25 => CaseStanding,
                _ => PrivateOfferStanding,
            };
            listing.Conditions ??= new();
            listing.Conditions.Add(new WGHollowStandingCondition { Points = points, Rotates = price >= 25 });
        }
    }

    /// <summary>Rotate one third of the rare stock out every half hour, consistently for all customers.</summary>
    public static bool InStock(string id, TimeSpan time)
    {
        var group = 0;
        foreach (var ch in id)
            group = (group * 31 + ch) % 3;

        return group != (int) (time.TotalMinutes / 30) % 3;
    }

    /// <summary>Check again on purchase even when a store was left open.</summary>
    public bool InStock(string id) => InStock(id, _timing.CurTime);

    /// <summary>Availability of the night window's restricted stock, checked again at purchase.</summary>
    public bool RookCustomer(EntityUid mob, int required) =>
        IsIndependent(mob) && HolderOf(mob) is { } who && Standing(who, Fixer) >= required;
}
