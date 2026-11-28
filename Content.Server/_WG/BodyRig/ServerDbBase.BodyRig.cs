using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._WG.BodyRig;
using Microsoft.EntityFrameworkCore;

namespace Content.Server.Database;

// Custom bodies and each player's library of them.
public abstract partial class ServerDbBase
{
    private const int BodyRigPurgeBatch = 200;

    public async Task<List<WolfgateBodyRigEntry>> GetBodyRigsAsync(Guid userId, CancellationToken cancel = default)
    {
        await using var db = await GetDb(cancel);

        return await db.DbContext.WolfgateBodyRigEntry
            .Where(e => e.PlayerUserId == userId)
            .OrderBy(e => e.Id)
            .ToListAsync(cancel);
    }

    public async Task<BodyRigSaveResult> SaveBodyRigAsync(
        Guid userId,
        int id,
        string name,
        string? hash,
        byte[]? data,
        int limit,
        int dailyLimit = 0,
        int? slot = null,
        CancellationToken cancel = default)
    {
        await using var db = await GetDb(cancel);
        var ctx = db.DbContext;

        WolfgateBodyRigEntry? entry = null;
        if (id != 0)
        {
            entry = await ctx.WolfgateBodyRigEntry.SingleOrDefaultAsync(e => e.Id == id && e.PlayerUserId == userId, cancel);
            if (entry == null)
                return BodyRigSaveResult.Fail("wg-body-rig-error-missing");
        }
        else if (hash == null || data == null)
        {
            return BodyRigSaveResult.Fail("wg-body-rig-error-invalid");
        }
        else if (await ctx.WolfgateBodyRigEntry.CountAsync(e => e.PlayerUserId == userId, cancel) >= limit)
        {
            return BodyRigSaveResult.Fail("wg-body-rig-error-full");
        }

        if (hash != null && data != null)
        {
            var blocked = await ctx.WolfgateBodyRig
                .Where(b => b.Hash == hash)
                .Select(b => (bool?) b.Blocked)
                .SingleOrDefaultAsync(cancel);

            if (blocked == true)
                return BodyRigSaveResult.Fail("wg-body-rig-error-blocked");

            if (blocked == null)
            {
                if (dailyLimit > 0)
                {
                    var since = DateTime.UtcNow - TimeSpan.FromDays(1);
                    var today = await ctx.WolfgateBodyRig.CountAsync(b => b.UploaderUserId == userId && b.UploadedAt > since, cancel);
                    if (today >= dailyLimit)
                        return BodyRigSaveResult.Fail("wg-body-rig-error-daily");
                }

                ctx.WolfgateBodyRig.Add(new WolfgateBodyRig
                {
                    Hash = hash,
                    Data = data,
                    UploaderUserId = userId,
                    UploadedAt = DateTime.UtcNow,
                });
            }
        }

        if (entry == null)
        {
            entry = new WolfgateBodyRigEntry { PlayerUserId = userId, Slot = await LiveSlot(ctx, userId, slot, cancel) };
            ctx.WolfgateBodyRigEntry.Add(entry);
        }

        if (hash != null)
            entry.BodyHash = hash;

        entry.Name = name;
        entry.UpdatedAt = DateTime.UtcNow;
        await ctx.SaveChangesAsync(cancel);

        return new BodyRigSaveResult(entry, null);
    }

    public async Task<bool> DeleteBodyRigAsync(Guid userId, int id, CancellationToken cancel = default)
    {
        await using var db = await GetDb(cancel);

        var entry = await db.DbContext.WolfgateBodyRigEntry
            .SingleOrDefaultAsync(e => e.Id == id && e.PlayerUserId == userId, cancel);

        if (entry == null)
            return false;

        db.DbContext.WolfgateBodyRigEntry.Remove(entry);
        await db.DbContext.SaveChangesAsync(cancel);
        return true;
    }

    public async Task<bool> SetBodyRigSlotAsync(Guid userId, int id, int? slot, CancellationToken cancel = default)
    {
        await using var db = await GetDb(cancel);

        var entry = await db.DbContext.WolfgateBodyRigEntry
            .SingleOrDefaultAsync(e => e.Id == id && e.PlayerUserId == userId, cancel);

        if (entry == null)
            return false;

        entry.Slot = await LiveSlot(db.DbContext, userId, slot, cancel);
        await db.DbContext.SaveChangesAsync(cancel);
        return true;
    }

    /// <summary>Offers a deleted character's bodies to every character. Saved with the deletion.</summary>
    private static async Task ReleaseBodyRigSlot(ServerDbContext db, Guid userId, int slot)
    {
        var entries = await db.WolfgateBodyRigEntry
            .Where(e => e.PlayerUserId == userId && e.Slot == slot)
            .ToListAsync();

        foreach (var entry in entries)
        {
            entry.Slot = null;
        }
    }

    public async Task<byte[]?> GetBodyRigDataAsync(string hash, CancellationToken cancel = default)
    {
        await using var db = await GetDb(cancel);

        return await db.DbContext.WolfgateBodyRig
            .Where(b => b.Hash == hash && !b.Blocked)
            .Select(b => b.Data)
            .SingleOrDefaultAsync(cancel);
    }

    public async Task<Guid?> SetBodyRigBlockedAsync(string hash, bool blocked, CancellationToken cancel = default)
    {
        await using var db = await GetDb(cancel);

        var body = await db.DbContext.WolfgateBodyRig.SingleOrDefaultAsync(b => b.Hash == hash, cancel);
        if (body == null)
            return null;

        body.Blocked = blocked;
        await db.DbContext.SaveChangesAsync(cancel);
        return body.UploaderUserId;
    }

    public async Task<(int Found, int Deleted)> PurgeUnusedBodyRigsAsync(TimeSpan keep, CancellationToken cancel = default)
    {
        await using var db = await GetDb(cancel);
        var ctx = db.DbContext;
        var now = DateTime.UtcNow;

        // A body a library holds or a saved character wears is in use, whatever an earlier look found.
        await ctx.WolfgateBodyRig
            .Where(b => b.UnusedSince != null
                        && (ctx.WolfgateBodyRigEntry.Any(e => e.BodyHash == b.Hash) || ctx.Profile.Any(p => p.BodyRig == b.Hash)))
            .ExecuteUpdateAsync(setters => setters.SetProperty(b => b.UnusedSince, (DateTime?) null), cancel);

        var loose = await ctx.WolfgateBodyRig
            .Where(b => !b.Blocked
                        && !ctx.WolfgateBodyRigEntry.Any(e => e.BodyHash == b.Hash)
                        && !ctx.Profile.Any(p => p.BodyRig == b.Hash))
            .Select(b => new { b.Hash, b.UnusedSince })
            .ToListAsync(cancel);

        var found = loose.Where(b => b.UnusedSince == null).Select(b => b.Hash).ToList();
        var old = loose.Where(b => b.UnusedSince is { } since && since <= now - keep).Select(b => b.Hash).ToList();

        foreach (var batch in found.Chunk(BodyRigPurgeBatch))
        {
            await ctx.WolfgateBodyRig
                .Where(b => batch.Contains(b.Hash))
                .ExecuteUpdateAsync(setters => setters.SetProperty(b => b.UnusedSince, (DateTime?) now), cancel);
        }

        var deleted = 0;
        foreach (var batch in old.Chunk(BodyRigPurgeBatch))
        {
            deleted += await ctx.WolfgateBodyRig
                .Where(b => batch.Contains(b.Hash)
                            && !b.Blocked
                            && !ctx.WolfgateBodyRigEntry.Any(e => e.BodyHash == b.Hash)
                            && !ctx.Profile.Any(p => p.BodyRig == b.Hash))
                .ExecuteDeleteAsync(cancel);
        }

        return (found.Count, deleted);
    }
}
