using System.Linq;
using Content.Server._WG.Underground;
using Content.Shared._WG.Contracts;
using Content.Shared.Store.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._WG.Contracts;

/// <summary>Rook uses a separate progression from public contractors.</summary>
public sealed partial class WGContractSystem
{
    private static readonly int[] RookThresholds = { 0, 3, 8, 16, 28 };
    private static readonly TimeSpan RepeatDelay = TimeSpan.FromMinutes(20);
    private readonly Dictionary<(WGContractHolder, ProtoId<WGContractPrototype>), TimeSpan> _repeats = new();
    private readonly Dictionary<WGContractHolder, TimeSpan> _privateOffers = new();

    /// <summary>Tier one stays available below zero so a character can work off a loss.</summary>
    public static int RookTier(int points) => Math.Max(1, RookThresholds.Count(n => points >= n));

    /// <summary>Rank and next unlock shown in the ledger and on the holder's PDA.</summary>
    private WGContractStandingView RookStanding(WGContractorPrototype contractor, int points, bool present)
    {
        var tier = RookTier(points);
        var rank = points < 0 ? 0 : tier;
        return new WGContractStandingView(Loc.GetString(contractor.Name), Loc.GetString(contractor.Description),
            contractor.Color, Loc.GetString($"wg-hollow-rank-{rank}"), points,
            rank < RookThresholds.Length ? RookThresholds[rank] : null, present);
    }

    /// <summary>Shared by takers, co-signers and personal offers.</summary>
    private string? RookRestriction(WGContractHolder who, WGContractPrototype template)
    {
        if (RookTier(Standing(who, Fixer)) < template.Tier)
            return Loc.GetString("wg-hollow-locked", ("points", RookThresholds[template.Tier - 1]));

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
                >= 70 => RookThresholds[4],
                >= 40 => RookThresholds[3],
                >= 25 => RookThresholds[2],
                _ => RookThresholds[1],
            };
            listing.Conditions ??= new();
            listing.Conditions.Add(new WGHollowStandingCondition { Points = points });
        }
    }

    /// <summary>Availability of the night window's restricted stock, checked again at purchase.</summary>
    public bool RookCustomer(EntityUid mob, int required) =>
        IsIndependent(mob) && HolderOf(mob) is { } who && Standing(who, Fixer) >= required;
}
