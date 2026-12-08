using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._WG.FactionLock;
using Microsoft.EntityFrameworkCore;

namespace Content.Server.Database;

// Per-character faction locks persisted across rounds.
public abstract partial class ServerDbBase
{
    public async Task<Dictionary<int, string>> GetCharacterFactionLocksAsync(Guid userId, CancellationToken cancel = default)
    {
        await using var db = await GetDb(cancel);
        return await db.DbContext.WolfgateCharacterFaction.AsNoTracking()
            .Where(f => f.Profile.Preference.UserId == userId)
            .ToDictionaryAsync(f => f.Profile.Slot, f => f.Faction, cancel);
    }

    public async Task<List<WGStoredCharacterFaction>> GetCharacterFactionLockDetailsAsync(Guid userId, CancellationToken cancel = default)
    {
        await using var db = await GetDb(cancel);
        var ctx = db.DbContext;
        var profiles = await ctx.Profile.AsNoTracking()
            .Where(p => p.Preference.UserId == userId)
            .OrderBy(p => p.Slot)
            .Select(p => new { p.Slot, p.Id, p.CharacterName })
            .ToListAsync(cancel);
        var locks = await ctx.WolfgateCharacterFaction.AsNoTracking()
            .Where(f => f.Profile.Preference.UserId == userId)
            .ToDictionaryAsync(f => f.ProfileId, f => f.Faction, cancel);
        return profiles
            .Select(p => new WGStoredCharacterFaction(p.Slot, p.Id, p.CharacterName, locks.GetValueOrDefault(p.Id)))
            .ToList();
    }

    public async Task SetCharacterFactionLockAsync(int profileId, string faction, DateTime lockedAt, CancellationToken cancel = default)
    {
        await using var db = await GetDb(cancel);
        var ctx = db.DbContext;
        var existing = await ctx.WolfgateCharacterFaction.SingleOrDefaultAsync(f => f.ProfileId == profileId, cancel);
        if (existing == null)
        {
            ctx.WolfgateCharacterFaction.Add(new WolfgateCharacterFaction
            {
                ProfileId = profileId,
                Faction = faction,
                LockedAt = lockedAt,
            });
        }
        else
        {
            existing.Faction = faction;
            existing.LockedAt = lockedAt;
        }
        await ctx.SaveChangesAsync(cancel);
    }

    public async Task ClearCharacterFactionLockAsync(int profileId, CancellationToken cancel = default)
    {
        await using var db = await GetDb(cancel);
        var ctx = db.DbContext;
        var existing = await ctx.WolfgateCharacterFaction.SingleOrDefaultAsync(f => f.ProfileId == profileId, cancel);
        if (existing == null)
            return;
        ctx.WolfgateCharacterFaction.Remove(existing);
        await ctx.SaveChangesAsync(cancel);
    }
}
