using System.Threading;
using System.Threading.Tasks;
using Content.Server._WG.BodyRig;

namespace Content.Server.Database;

public partial interface IServerDbManager
{
    /// <summary>A player's library of custom bodies, oldest first.</summary>
    Task<List<WolfgateBodyRigEntry>> GetBodyRigsAsync(Guid userId, CancellationToken cancel = default);

    /// <summary>
    /// Adds a body to a player's library, or changes their entry with this id. A new body is stored under its
    /// hash; a null one keeps the entry's own.
    /// </summary>
    /// <param name="limit">Most entries the library may hold; adding past it fails.</param>
    /// <param name="dailyLimit">Most new entries the player may store bodies for in a day, 0 for no limit.</param>
    /// <param name="slot">The character slot a new entry is offered to, or null for every character.</param>
    /// <param name="part">Whether it is a part, not a whole body.</param>
    /// <param name="worn">Bodies worn in the round, kept when earlier versions of the player's are dropped.</param>
    Task<BodyRigSaveResult> SaveBodyRigAsync(
        Guid userId,
        int id,
        string name,
        string? hash,
        byte[]? data,
        int limit,
        int dailyLimit = 0,
        int? slot = null,
        bool part = false,
        IReadOnlyCollection<string>? worn = null,
        CancellationToken cancel = default);

    /// <summary>
    /// Offers an entry to one character slot, or to every character with null. A slot no character holds shares
    /// it instead.
    /// </summary>
    Task<bool> SetBodyRigSlotAsync(Guid userId, int id, int? slot, CancellationToken cancel = default);

    /// <summary>Removes an entry from a player's library. The body stays, as saved characters may wear it.</summary>
    Task<bool> DeleteBodyRigAsync(Guid userId, int id, CancellationToken cancel = default);

    /// <summary>
    /// Shares an entry with every player on the server, or stops sharing it. Returns its body's hash, or null when
    /// there is none or it is blocked.
    /// </summary>
    Task<string?> SetBodyRigPublishedAsync(Guid userId, int id, bool published, CancellationToken cancel = default);

    /// <summary>What players share, newest first: bodies or parts whose name or author has a text in it.</summary>
    Task<List<BodyRigSharedRow>> GetSharedBodyRigsAsync(bool part, string search, int skip, int take, CancellationToken cancel = default);

    /// <summary>The encoded body stored under a hash, or null when there is none or it is blocked.</summary>
    Task<byte[]?> GetBodyRigDataAsync(string hash, CancellationToken cancel = default);

    /// <summary>Blocks or unblocks a body. Returns who first saved it, or null when none has this hash.</summary>
    Task<Guid?> SetBodyRigBlockedAsync(string hash, bool blocked, CancellationToken cancel = default);

    /// <summary>
    /// Notes bodies nothing uses (no library holds one and no saved character wears it) and deletes those noted at
    /// least <paramref name="keep"/> ago. Blocked bodies are left alone. Bodies in a round aren't looked at, so this
    /// is for when there are none.
    /// </summary>
    Task<(int Found, int Deleted)> PurgeUnusedBodyRigsAsync(TimeSpan keep, CancellationToken cancel = default);
}

public sealed partial class ServerDbManager
{
    public Task<List<WolfgateBodyRigEntry>> GetBodyRigsAsync(Guid userId, CancellationToken cancel = default)
    {
        DbReadOpsMetric.Inc();
        return RunDbCommand(() => _db.GetBodyRigsAsync(userId, cancel));
    }

    public Task<BodyRigSaveResult> SaveBodyRigAsync(
        Guid userId,
        int id,
        string name,
        string? hash,
        byte[]? data,
        int limit,
        int dailyLimit = 0,
        int? slot = null,
        bool part = false,
        IReadOnlyCollection<string>? worn = null,
        CancellationToken cancel = default)
    {
        DbWriteOpsMetric.Inc();
        return RunDbCommand(() => _db.SaveBodyRigAsync(userId, id, name, hash, data, limit, dailyLimit, slot, part, worn, cancel));
    }

    public Task<bool> SetBodyRigSlotAsync(Guid userId, int id, int? slot, CancellationToken cancel = default)
    {
        DbWriteOpsMetric.Inc();
        return RunDbCommand(() => _db.SetBodyRigSlotAsync(userId, id, slot, cancel));
    }

    public Task<bool> DeleteBodyRigAsync(Guid userId, int id, CancellationToken cancel = default)
    {
        DbWriteOpsMetric.Inc();
        return RunDbCommand(() => _db.DeleteBodyRigAsync(userId, id, cancel));
    }

    public Task<string?> SetBodyRigPublishedAsync(Guid userId, int id, bool published, CancellationToken cancel = default)
    {
        DbWriteOpsMetric.Inc();
        return RunDbCommand(() => _db.SetBodyRigPublishedAsync(userId, id, published, cancel));
    }

    public Task<List<BodyRigSharedRow>> GetSharedBodyRigsAsync(bool part, string search, int skip, int take, CancellationToken cancel = default)
    {
        DbReadOpsMetric.Inc();
        return RunDbCommand(() => _db.GetSharedBodyRigsAsync(part, search, skip, take, cancel));
    }

    public Task<byte[]?> GetBodyRigDataAsync(string hash, CancellationToken cancel = default)
    {
        DbReadOpsMetric.Inc();
        return RunDbCommand(() => _db.GetBodyRigDataAsync(hash, cancel));
    }

    public Task<Guid?> SetBodyRigBlockedAsync(string hash, bool blocked, CancellationToken cancel = default)
    {
        DbWriteOpsMetric.Inc();
        return RunDbCommand(() => _db.SetBodyRigBlockedAsync(hash, blocked, cancel));
    }

    public Task<(int Found, int Deleted)> PurgeUnusedBodyRigsAsync(TimeSpan keep, CancellationToken cancel = default)
    {
        DbWriteOpsMetric.Inc();
        return RunDbCommand(() => _db.PurgeUnusedBodyRigsAsync(keep, cancel));
    }
}
