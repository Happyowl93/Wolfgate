using Robust.Shared.Timing;

namespace Content.Server._WG.Numob;

/// <summary>
/// The one claim, reject and retry store for mobs. A thing one mob's plan is going for is claimed; a thing a mob could
/// not take or use is left alone for a while, by that mob or by every mob; and a search or node that found nothing is
/// held back for a while per mob. Errand nodes, item searches, <c>MobOperator</c> retries and crew chores (seats, puddles, outfits) read and write it.
/// </summary>
public sealed class MobErrandSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;

    private static readonly TimeSpan PruneGap = TimeSpan.FromSeconds(5);

    private readonly Dictionary<EntityUid, (EntityUid Mob, TimeSpan Until)> _claims = new();
    private readonly Dictionary<EntityUid, TimeSpan> _rejected = new();
    private readonly Dictionary<(EntityUid Mob, EntityUid Target, string Kind), TimeSpan> _rejectedFor = new();
    private readonly Dictionary<(EntityUid Mob, object Key), TimeSpan> _holds = new();
    private readonly List<EntityUid> _stale = new();
    private readonly List<(EntityUid, EntityUid, string)> _staleFor = new();
    private readonly List<(EntityUid, object)> _staleHolds = new();
    private TimeSpan _nextPrune;

    /// <summary>
    /// Whether the mob may go for the target: nobody else has claimed it and neither every mob nor this one is
    /// leaving it alone.
    /// </summary>
    public bool Free(EntityUid mob, EntityUid target)
    {
        return !Rejected(mob, target) && !ClaimedByOther(mob, target);
    }

    /// <summary>Whether another mob's claim on the target still stands.</summary>
    public bool ClaimedByOther(EntityUid mob, EntityUid target)
    {
        return _claims.TryGetValue(target, out var claim) && claim.Mob != mob && _timing.CurTime < claim.Until;
    }

    /// <summary>Claims the target for the mob, unless another mob's claim on it still stands.</summary>
    public void Claim(EntityUid mob, EntityUid target, TimeSpan time)
    {
        if (ClaimedByOther(mob, target))
            return;

        _claims[target] = (mob, _timing.CurTime + time);
    }

    /// <summary>Drops the mob's claim on the target.</summary>
    public void Release(EntityUid mob, EntityUid target)
    {
        if (_claims.TryGetValue(target, out var claim) && claim.Mob == mob)
            _claims.Remove(target);
    }

    /// <summary>Has every mob leave the target alone for a while.</summary>
    public void Reject(EntityUid target, TimeSpan time)
    {
        if (time > TimeSpan.Zero)
            _rejected[target] = _timing.CurTime + time;
    }

    /// <summary>
    /// Has one mob leave the target alone for a while. A <paramref name="kind"/> keeps a separate list that only
    /// callers naming it read; <see cref="Free"/> reads the default one.
    /// </summary>
    public void Reject(EntityUid mob, EntityUid target, TimeSpan time, string kind = "")
    {
        if (time > TimeSpan.Zero)
            _rejectedFor[(mob, target, kind)] = _timing.CurTime + time;
    }

    /// <summary>Whether every mob, or this one in the default list, is leaving the target alone.</summary>
    public bool Rejected(EntityUid mob, EntityUid target)
    {
        var now = _timing.CurTime;
        return _rejected.TryGetValue(target, out var until) && now < until || RejectedFor(mob, target);
    }

    /// <summary>Whether this mob is leaving the target alone, in the default list or the named one.</summary>
    public bool RejectedFor(EntityUid mob, EntityUid target, string kind = "")
    {
        return _rejectedFor.TryGetValue((mob, target, kind), out var until) && _timing.CurTime < until;
    }

    /// <summary>
    /// Whether the mob may try the keyed search or node again. The key is compared as a dictionary key: a node passes
    /// an object of its own, an item search its whitelist.
    /// </summary>
    public bool MayRetry(EntityUid mob, object key)
    {
        return _holds.Count == 0 || !_holds.TryGetValue((mob, key), out var until) || _timing.CurTime >= until;
    }

    /// <summary>Holds the mob's keyed search or node back for a while, after it found nothing or its plan failed.</summary>
    public void HoldRetry(EntityUid mob, object key, TimeSpan wait)
    {
        if (wait > TimeSpan.Zero)
            _holds[(mob, key)] = _timing.CurTime + wait;
    }

    /// <summary>Lets the mob try the keyed search or node again at once.</summary>
    public void ClearRetry(EntityUid mob, object key)
    {
        _holds.Remove((mob, key));
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = _timing.CurTime;
        if (now < _nextPrune)
            return;

        _nextPrune = now + PruneGap;
        _stale.Clear();
        foreach (var (target, claim) in _claims)
        {
            if (now >= claim.Until || TerminatingOrDeleted(target) || TerminatingOrDeleted(claim.Mob))
                _stale.Add(target);
        }

        foreach (var target in _stale)
        {
            _claims.Remove(target);
        }

        _stale.Clear();
        foreach (var (target, until) in _rejected)
        {
            if (now >= until || TerminatingOrDeleted(target))
                _stale.Add(target);
        }

        foreach (var target in _stale)
        {
            _rejected.Remove(target);
        }

        _staleFor.Clear();
        foreach (var (key, until) in _rejectedFor)
        {
            if (now >= until || TerminatingOrDeleted(key.Mob) || TerminatingOrDeleted(key.Target))
                _staleFor.Add(key);
        }

        foreach (var key in _staleFor)
        {
            _rejectedFor.Remove(key);
        }

        _staleHolds.Clear();
        foreach (var (key, until) in _holds)
        {
            if (now >= until || TerminatingOrDeleted(key.Mob))
                _staleHolds.Add(key);
        }

        foreach (var key in _staleHolds)
        {
            _holds.Remove(key);
        }
    }
}
