using Robust.Shared.Timing;

namespace Content.Server._WG.Numob;

/// <summary>
/// Keeps mobs off each other's errands. A thing one mob's plan is going for is claimed, and a thing a mob could not
/// take or use is left alone for a while by every mob. The find, pick up and use nodes under
/// <c>HTN/PrimitiveTasks/Operators/Errands</c> read and write it.
/// </summary>
public sealed class MobErrandSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;

    private static readonly TimeSpan PruneGap = TimeSpan.FromSeconds(5);

    private readonly Dictionary<EntityUid, (EntityUid Mob, TimeSpan Until)> _claims = new();
    private readonly Dictionary<EntityUid, TimeSpan> _rejected = new();
    private readonly Dictionary<(EntityUid Mob, string Search), TimeSpan> _searches = new();
    private readonly List<EntityUid> _stale = new();
    private readonly List<(EntityUid, string)> _staleSearches = new();
    private TimeSpan _nextPrune;

    /// <summary>Whether the mob may go for the target: nobody else has claimed it and it is not being left alone.</summary>
    public bool Free(EntityUid mob, EntityUid target)
    {
        var now = _timing.CurTime;
        if (_rejected.TryGetValue(target, out var until) && now < until)
            return false;

        return !_claims.TryGetValue(target, out var claim) || claim.Mob == mob || now >= claim.Until;
    }

    /// <summary>Claims the target for the mob, unless another mob's claim on it still stands.</summary>
    public void Claim(EntityUid mob, EntityUid target, TimeSpan time)
    {
        var now = _timing.CurTime;
        if (_claims.TryGetValue(target, out var claim) && claim.Mob != mob && now < claim.Until)
            return;

        _claims[target] = (mob, now + time);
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

    /// <summary>Whether the mob may run the named search again, after one that found nothing.</summary>
    public bool MaySearch(EntityUid mob, string search)
    {
        return !_searches.TryGetValue((mob, search), out var until) || _timing.CurTime >= until;
    }

    /// <summary>Holds the mob's named search back for a while, after it found nothing.</summary>
    public void SearchFailed(EntityUid mob, string search, TimeSpan wait)
    {
        if (wait > TimeSpan.Zero)
            _searches[(mob, search)] = _timing.CurTime + wait;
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

        _staleSearches.Clear();
        foreach (var (search, until) in _searches)
        {
            if (now >= until)
                _staleSearches.Add(search);
        }

        foreach (var search in _staleSearches)
        {
            _searches.Remove(search);
        }
    }
}
