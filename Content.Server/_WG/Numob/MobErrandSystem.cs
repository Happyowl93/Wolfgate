using System.Numerics;
using Content.Shared.GameTicking;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob;

/// <summary>What a mob claims a thing for, so a reader can tell care from a passing errand.</summary>
public enum MobClaimPurpose : byte
{
    /// <summary>An errand with no named purpose: a find, a pickup, a haunt spot.</summary>
    None,

    /// <summary>A patient a medic treats or takes to a bed.</summary>
    Treatment,

    /// <summary>A seat a mob sits in or walks to.</summary>
    Sitting,

    /// <summary>A work post or desk a worker serves.</summary>
    Workplace,

    /// <summary>An appliance, ingredient or dish a cook works with.</summary>
    Cooking,

    /// <summary>Cargo, loot or fuel a worker carries.</summary>
    Transport,

    /// <summary>A thing a mob stands at or occupies, such as a console.</summary>
    Occupancy,

    /// <summary>A patrol point a guard stands at.</summary>
    Patrol,

    /// <summary>A pest or target a hunter goes after.</summary>
    Hunt,
}

/// <summary>Raised on a mob whose claim another mob's higher-priority claim took over, so its plan can be dropped.</summary>
[ByRefEvent]
public readonly record struct MobClaimBumpedEvent(EntityUid Target, MobClaimPurpose Purpose, EntityUid By);

/// <summary>
/// The one claim, reject and retry store for mobs. A thing or a grid tile one mob's plan is going for is claimed, with
/// a purpose, a priority a higher claim may take it over at and the assignment revision it was made for; a thing a mob
/// could not take or use is left alone for a while, by that mob or by every mob; and a search or node that found
/// nothing is held back for a while per mob. A claim stops counting once its owner is dead, critical, gone or played.
/// Errand nodes, item searches, cover points, <c>MobOperator</c> retries, jobs and crew chores read and write it.
/// </summary>
public sealed class MobErrandSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private MobStateSystem _mobState = default!;

    private static readonly TimeSpan PruneGap = TimeSpan.FromSeconds(5);

    private readonly Dictionary<EntityUid, ClaimEntry> _claims = new();
    private readonly Dictionary<(EntityUid Grid, Vector2i Tile), (EntityUid Mob, TimeSpan Until)> _tiles = new();
    private readonly Dictionary<EntityUid, TimeSpan> _rejected = new();
    private readonly Dictionary<(EntityUid Mob, EntityUid Target, string Kind), TimeSpan> _rejectedFor = new();
    private readonly Dictionary<(EntityUid Mob, object Key), TimeSpan> _holds = new();
    private readonly List<EntityUid> _stale = new();
    private readonly List<(EntityUid, EntityUid, string)> _staleFor = new();
    private readonly List<(EntityUid, object)> _staleHolds = new();
    private readonly List<(EntityUid, Vector2i)> _staleTiles = new();
    private TimeSpan _nextPrune;

    /// <summary>One mob's claim on a thing.</summary>
    private readonly record struct ClaimEntry(EntityUid Mob, TimeSpan Until, MobClaimPurpose Purpose, int Priority, int Revision);

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
    }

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
        return _claims.TryGetValue(target, out var claim) && claim.Mob != mob && Live(claim);
    }

    /// <summary>Whether another mob's claim on the target stands that a claim at <paramref name="priority"/> could not take over.</summary>
    public bool ClaimedByOther(EntityUid mob, EntityUid target, int priority)
    {
        return _claims.TryGetValue(target, out var claim) && claim.Mob != mob && Live(claim) && claim.Priority >= priority;
    }

    /// <summary>Claims the target for the mob, unless another mob's claim on it still stands.</summary>
    public bool TryClaim(EntityUid mob, EntityUid target, TimeSpan? time = null)
    {
        return TryClaim(mob, target, MobClaimPurpose.None, 0, time);
    }

    /// <summary>
    /// Claims the target for the mob for a purpose. Another mob's live claim at a lower priority is taken over, and its
    /// owner gets <see cref="MobClaimBumpedEvent"/>; one at the same or a higher priority refuses the claim. The
    /// <paramref name="revision"/> is the assignment the claim serves, so a release for an older one leaves it.
    /// </summary>
    public bool TryClaim(EntityUid mob, EntityUid target, MobClaimPurpose purpose, int priority = 0, TimeSpan? time = null,
        int revision = 0)
    {
        if (TerminatingOrDeleted(target))
            return false;

        EntityUid? bumped = null;
        if (_claims.TryGetValue(target, out var old) && old.Mob != mob && Live(old))
        {
            if (old.Priority >= priority)
                return false;

            bumped = old.Mob;
        }

        _claims[target] = new ClaimEntry(mob, time == null ? TimeSpan.MaxValue : _timing.CurTime + time.Value, purpose,
            priority, revision);

        if (bumped is { } other)
        {
            var ev = new MobClaimBumpedEvent(target, old.Purpose, mob);
            RaiseLocalEvent(other, ref ev);
        }

        return true;
    }

    /// <summary>Reserve an available target for a fixed time.</summary>
    public void Claim(EntityUid mob, EntityUid target, TimeSpan time) => TryClaim(mob, target, time);

    /// <summary>Claims the target for the mob until it is released, unless another mob's claim on it still stands.</summary>
    public void ClaimUntilReleased(EntityUid mob, EntityUid target)
    {
        TryClaim(mob, target);
    }

    /// <summary>The mob whose claim on the target still stands, if any.</summary>
    public EntityUid? Claimant(EntityUid target)
    {
        return _claims.TryGetValue(target, out var claim) && Live(claim) ? claim.Mob : null;
    }

    /// <summary>The mob whose claim on the target for this purpose still stands, if any.</summary>
    public EntityUid? Claimant(EntityUid target, MobClaimPurpose purpose)
    {
        return _claims.TryGetValue(target, out var claim) && claim.Purpose == purpose && Live(claim) ? claim.Mob : null;
    }

    /// <summary>The purpose and priority of the claim on the target that still stands. False with none.</summary>
    public bool TryGetClaim(EntityUid target, out EntityUid mob, out MobClaimPurpose purpose, out int priority)
    {
        if (_claims.TryGetValue(target, out var claim) && Live(claim))
        {
            mob = claim.Mob;
            purpose = claim.Purpose;
            priority = claim.Priority;
            return true;
        }

        mob = EntityUid.Invalid;
        purpose = MobClaimPurpose.None;
        priority = 0;
        return false;
    }

    /// <summary>Drops the mob's claim on the target.</summary>
    public void Release(EntityUid mob, EntityUid target)
    {
        if (_claims.TryGetValue(target, out var claim) && claim.Mob == mob)
            _claims.Remove(target);
    }

    /// <summary>Drops the mob's claim on the target only if it was made for that assignment revision.</summary>
    public void Release(EntityUid mob, EntityUid target, int revision)
    {
        if (_claims.TryGetValue(target, out var claim) && claim.Mob == mob && claim.Revision == revision)
            _claims.Remove(target);
    }

    /// <summary>Drops every claim the mob holds for the purpose; with <see cref="MobClaimPurpose.None"/> and all, every one.</summary>
    public void ReleaseAll(EntityUid mob, MobClaimPurpose purpose, bool all = false)
    {
        _stale.Clear();
        foreach (var (target, claim) in _claims)
        {
            if (claim.Mob == mob && (all || claim.Purpose == purpose))
                _stale.Add(target);
        }

        foreach (var target in _stale)
        {
            _claims.Remove(target);
        }
    }

    /// <summary>Adds the targets the mob holds a live claim on for the purpose.</summary>
    public void ClaimsOf(EntityUid mob, MobClaimPurpose purpose, List<EntityUid> into)
    {
        foreach (var (target, claim) in _claims)
        {
            if (claim.Mob == mob && claim.Purpose == purpose && Live(claim))
                into.Add(target);
        }
    }

    /// <summary>Adds the targets other mobs hold a live claim on for the purpose.</summary>
    public void OthersClaims(EntityUid mob, MobClaimPurpose purpose, HashSet<EntityUid> into)
    {
        foreach (var (target, claim) in _claims)
        {
            if (claim.Mob != mob && claim.Purpose == purpose && Live(claim))
                into.Add(target);
        }
    }

    /// <summary>Whether a claim still counts: not run out, and its owner is still here, conscious and nobody's puppet.</summary>
    private bool Live(ClaimEntry claim)
    {
        return _timing.CurTime < claim.Until && OwnerFit(claim.Mob);
    }

    /// <summary>Whether a mob can still hold a claim: here, not dead or critical, and not taken over by a player.</summary>
    private bool OwnerFit(EntityUid mob)
    {
        return !TerminatingOrDeleted(mob) && !_mobState.IsIncapacitated(mob) && !HasComp<ActorComponent>(mob);
    }

    /// <summary>Whether another mob's claim on the grid tile still stands.</summary>
    public bool TileClaimedByOther(EntityUid mob, EntityUid grid, Vector2i tile)
    {
        return _tiles.TryGetValue((grid, tile), out var claim) && claim.Mob != mob && _timing.CurTime < claim.Until
               && OwnerFit(claim.Mob);
    }

    /// <summary>Claims the grid tile for the mob, unless another mob's claim on it still stands.</summary>
    public bool TryClaimTile(EntityUid mob, EntityUid grid, Vector2i tile, TimeSpan time)
    {
        if (TileClaimedByOther(mob, grid, tile))
            return false;

        _tiles[(grid, tile)] = (mob, _timing.CurTime + time);
        return true;
    }

    /// <summary>Adds the centres of the grid's tiles other mobs claim within range of the local position.</summary>
    public void AddOtherTileClaims(EntityUid mob, EntityUid grid, Vector2 local, float range, List<Vector2> into)
    {
        var now = _timing.CurTime;
        foreach (var (key, claim) in _tiles)
        {
            if (key.Grid != grid || claim.Mob == mob || now >= claim.Until)
                continue;

            var centre = new Vector2(key.Tile.X + 0.5f, key.Tile.Y + 0.5f);
            if ((centre - local).Length() <= range)
                into.Add(centre);
        }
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
            // A claim whose owner died, went critical or was taken over by a player is released here.
            if (!Live(claim) || TerminatingOrDeleted(target))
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

        _staleTiles.Clear();
        foreach (var (key, claim) in _tiles)
        {
            if (now >= claim.Until || TerminatingOrDeleted(key.Grid) || !OwnerFit(claim.Mob))
                _staleTiles.Add(key);
        }

        foreach (var key in _staleTiles)
        {
            _tiles.Remove(key);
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

    private void OnRoundRestart(RoundRestartCleanupEvent args)
    {
        _claims.Clear();
        _tiles.Clear();
        _rejected.Clear();
        _rejectedFor.Clear();
        _holds.Clear();
    }
}
