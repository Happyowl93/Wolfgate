using System.Threading;
using System.Threading.Tasks;
using Content.Server._WG.FactionLock;

namespace Content.Server.Database;

public partial interface IServerDbManager
{
    /// <summary>Locked faction ids by character slot for a player.</summary>
    Task<Dictionary<int, string>> GetCharacterFactionLocksAsync(Guid userId, CancellationToken cancel = default);

    /// <summary>Every character slot for a player with its profile id, name and optional faction lock.</summary>
    Task<List<WGStoredCharacterFaction>> GetCharacterFactionLockDetailsAsync(Guid userId, CancellationToken cancel = default);

    /// <summary>Persists a character's faction lock.</summary>
    Task SetCharacterFactionLockAsync(int profileId, string faction, DateTime lockedAt, CancellationToken cancel = default);

    /// <summary>Removes a character's faction lock if present.</summary>
    Task ClearCharacterFactionLockAsync(int profileId, CancellationToken cancel = default);
}

public sealed partial class ServerDbManager
{
    public Task<Dictionary<int, string>> GetCharacterFactionLocksAsync(Guid userId, CancellationToken cancel = default)
    {
        DbReadOpsMetric.Inc();
        return RunDbCommand(() => _db.GetCharacterFactionLocksAsync(userId, cancel));
    }

    public Task<List<WGStoredCharacterFaction>> GetCharacterFactionLockDetailsAsync(Guid userId, CancellationToken cancel = default)
    {
        DbReadOpsMetric.Inc();
        return RunDbCommand(() => _db.GetCharacterFactionLockDetailsAsync(userId, cancel));
    }

    public Task SetCharacterFactionLockAsync(int profileId, string faction, DateTime lockedAt, CancellationToken cancel = default)
    {
        DbWriteOpsMetric.Inc();
        return RunDbCommand(() => _db.SetCharacterFactionLockAsync(profileId, faction, lockedAt, cancel));
    }

    public Task ClearCharacterFactionLockAsync(int profileId, CancellationToken cancel = default)
    {
        DbWriteOpsMetric.Inc();
        return RunDbCommand(() => _db.ClearCharacterFactionLockAsync(profileId, cancel));
    }
}
