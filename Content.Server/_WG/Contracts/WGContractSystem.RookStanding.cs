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
            listing.Conditions.Add(new WGHollowStandingCondition { Points = points });
        }
    }

    /// <summary>Availability of the night window's restricted stock, checked again at purchase.</summary>
    public bool RookCustomer(EntityUid mob, int required) =>
        IsIndependent(mob) && HolderOf(mob) is { } who && Standing(who, Fixer) >= required;
}
