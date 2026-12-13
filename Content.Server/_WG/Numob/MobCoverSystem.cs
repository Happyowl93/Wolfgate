using Content.Shared.GameTicking;
using Content.Shared.Damage.Components;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Components;
using Content.Shared.Physics;
using Robust.Shared.Map;
using Robust.Shared.Random;
using Robust.Shared.Timing;
using System.Numerics;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Systems;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;

namespace Content.Server._WG.Numob;

/// <summary>Line-of-fire checks, cover claims, ally spacing and danger spots for mobs taking cover.</summary>
public sealed partial class MobCoverSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private MobBarkSystem _bark = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private SharedGunSystem _gun = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private NpcFactionSystem _faction = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private const CollisionGroup BulletMask = CollisionGroup.Impassable | CollisionGroup.BulletImpassable;
    private const CollisionGroup BeamMask = CollisionGroup.Opaque;
    private const int SweepAt = 64;
    private const int BlockSize = 3;

    private readonly Dictionary<(EntityUid Grid, Vector2i Tile), (EntityUid Owner, TimeSpan Until)> _claims = new();
    private readonly List<(EntityUid Grid, Vector2i Tile)> _expired = new();
    private readonly Dictionary<(EntityUid Grid, Vector2i Block), (float Count, TimeSpan At)> _danger = new();
    private readonly HashSet<Entity<MobCoverComponent>> _allies = new();
    private readonly HashSet<Entity<MobSensesComponent>> _shooters = new();
    private EntityQuery<MobStateComponent> _mobQuery;
    private EntityQuery<RequireProjectileTargetComponent> _passQuery;
    private SharedInteractionSystem.Ignored _ignored = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);

        _mobQuery = GetEntityQuery<MobStateComponent>();
        _passQuery = GetEntityQuery<RequireProjectileTargetComponent>();
        _ignored = uid => _mobQuery.HasComp(uid) || _passQuery.TryComp(uid, out var pass) && pass.Active;
    }

    /// <summary>
    /// Whether the entity holds a gun that fires beams, which pass glass and stop only at opaque walls.
    /// </summary>
    public bool FiresBeams(EntityUid? uid)
    {
        return uid is { } shooter
            && _gun.TryGetGun(shooter, out var gun)
            && HasComp<HitscanBatteryAmmoProviderComponent>(gun);
    }

    /// <summary>
    /// True when the threat has a clear line of fire to the position, past mobs and low objects. With
    /// <paramref name="beams"/> only opaque walls stop the line, as they stop a laser.
    /// </summary>
    public bool IsExposed(MapCoordinates threat, MapCoordinates position, bool beams = false)
    {
        if (threat.MapId != position.MapId)
            return false;

        var range = (position.Position - threat.Position).Length() + 0.1f;
        if (range > SharedInteractionSystem.MaxRaycastRange)
            return false;

        return _interaction.InRangeUnobstructed(threat, position, range, beams ? BeamMask : BulletMask, _ignored);
    }

    /// <summary>True when the position and the points a margin to each side are out of the threat's fire.</summary>
    public bool IsHidden(MapCoordinates threat, MapCoordinates position, float margin, bool beams = false)
    {
        if (IsExposed(threat, position, beams))
            return false;

        var delta = position.Position - threat.Position;
        var length = delta.Length();
        if (margin <= 0f || length < 0.01f)
            return true;

        var side = new Vector2(-delta.Y, delta.X) / length * margin;
        return !IsExposed(threat, new MapCoordinates(position.Position + side, position.MapId), beams)
            && !IsExposed(threat, new MapCoordinates(position.Position - side, position.MapId), beams);
    }

    /// <summary>True while the mob ducks from an armed hostile, rerolled on a new gun or aim pause.</summary>
    public bool WantsCover(Entity<MobCoverComponent> ent, MobSensesComponent senses)
    {
        var cover = ent.Comp;
        if (!cover.WhenThreatHasGun || senses.Hostile == null || senses.Guns == 0)
        {
            cover.GunSeenOn = null;
            return false;
        }

        var now = _timing.CurTime;
        var pause = CompOrNull<MobAimComponent>(ent)?.PauseUntil ?? TimeSpan.Zero;
        var first = cover.GunSeenOn != senses.Hostile;
        if (first || cover.LastPause != pause)
        {
            if (first)
                _bark.TryBark(ent, MobBarkKind.Gun, target: senses.Hostile);

            cover.GunSeenOn = senses.Hostile;
            cover.LastPause = pause;
            var chance = senses.Allies + 1 >= cover.PushRatio * senses.Hostiles
                ? cover.DuckChance * cover.PushDuckScale
                : cover.DuckChance;
            cover.DuckUntil = first || _random.Prob(chance)
                ? now + TimeSpan.FromSeconds(_random.NextFloat(cover.DuckMin, cover.DuckMax))
                : now;
        }

        return now < cover.DuckUntil;
    }

    /// <summary>Fills the list with positions of living allies and other mobs' claimed tiles in range.</summary>
    public void GetAvoid(EntityUid owner, EntityUid grid, MapCoordinates own, float range, List<Vector2> into)
    {
        into.Clear();
        _allies.Clear();
        _lookup.GetEntitiesInRange(own, range, _allies);
        foreach (var ally in _allies)
        {
            if (ally.Owner != owner && _mobState.IsAlive(ally) && _faction.IsEntityFriendly(owner, ally.Owner))
                into.Add(_transform.ToCoordinates(grid, _transform.GetMapCoordinates(ally)).Position);
        }

        var now = _timing.CurTime;
        var ownLocal = _transform.ToCoordinates(grid, own).Position;
        foreach (var (key, claim) in _claims)
        {
            if (key.Grid != grid || claim.Owner == owner || now >= claim.Until)
                continue;

            var centre = new Vector2(key.Tile.X + 0.5f, key.Tile.Y + 0.5f);
            if ((centre - ownLocal).Length() <= range)
                into.Add(centre);
        }
    }

    /// <summary>Fills the list with grid positions of living allies within range that see a hostile.</summary>
    public void GetShooters(EntityUid owner, EntityUid grid, MapCoordinates own, float range, List<Vector2> into)
    {
        into.Clear();
        _shooters.Clear();
        _lookup.GetEntitiesInRange(own, range, _shooters);
        foreach (var ally in _shooters)
        {
            if (ally.Owner != owner
                && ally.Comp.HostileVisible
                && _mobState.IsAlive(ally)
                && _faction.IsEntityFriendly(owner, ally.Owner))
                into.Add(_transform.ToCoordinates(grid, _transform.GetMapCoordinates(ally)).Position);
        }
    }

    /// <summary>Adds a death to the 3x3 tile block where a mob fell, dropping the oldest block if full.</summary>
    public void RecordDeath(EntityUid fallen)
    {
        var xform = Transform(fallen);
        if (xform.GridUid is not { } grid)
            return;

        var now = _timing.CurTime;
        var local = _transform.ToCoordinates(grid, _transform.GetMapCoordinates(fallen, xform)).Position;
        var key = (grid, Block(new Vector2i((int) MathF.Floor(local.X), (int) MathF.Floor(local.Y))));
        if (_danger.Count >= SweepAt && !_danger.ContainsKey(key))
        {
            var oldest = key;
            var oldestAt = TimeSpan.MaxValue;
            foreach (var (entry, danger) in _danger)
            {
                if (danger.At < oldestAt)
                    (oldest, oldestAt) = (entry, danger.At);
            }

            _danger.Remove(oldest);
        }

        _danger[key] = (_danger.GetValueOrDefault(key).Count + 1f, now);
    }

    /// <summary>Deaths in the tile's block, fading to zero over the memory time since the last one.</summary>
    public float GetDanger(EntityUid grid, Vector2i tile, TimeSpan memory)
    {
        if (_danger.Count == 0 || !_danger.TryGetValue((grid, Block(tile)), out var danger))
            return 0f;

        var left = 1f - (float) ((_timing.CurTime - danger.At) / memory);
        return left <= 0f ? 0f : danger.Count * left;
    }

    /// <summary>Adds a path cost to every tile of each block where a mob died lately, fading with time.</summary>
    public void AddDeathCosts(Dictionary<(EntityUid Grid, Vector2i Tile), float> into, float perDeath, float cap,
        TimeSpan memory)
    {
        var now = _timing.CurTime;
        foreach (var ((grid, block), danger) in _danger)
        {
            var left = 1f - (float) ((now - danger.At) / memory);
            if (left <= 0f)
                continue;

            var cost = MathF.Min(cap, perDeath * danger.Count * left);
            for (var x = 0; x < BlockSize; x++)
            {
                for (var y = 0; y < BlockSize; y++)
                {
                    var key = (grid, new Vector2i(block.X * BlockSize + x, block.Y * BlockSize + y));
                    into[key] = into.GetValueOrDefault(key) + cost;
                }
            }
        }
    }

    private static Vector2i Block(Vector2i tile)
    {
        return new Vector2i((int) MathF.Floor(tile.X / (float) BlockSize),
            (int) MathF.Floor(tile.Y / (float) BlockSize));
    }

    /// <summary>True when another mob holds an unexpired claim on the tile.</summary>
    public bool IsClaimed(EntityUid grid, Vector2i tile, EntityUid asker)
    {
        return _claims.TryGetValue((grid, tile), out var claim)
            && claim.Owner != asker
            && _timing.CurTime < claim.Until;
    }

    /// <summary>Claims the tile for the mob for the given time.</summary>
    public void Claim(EntityUid grid, Vector2i tile, EntityUid owner, TimeSpan duration)
    {
        var now = _timing.CurTime;
        if (_claims.Count >= SweepAt)
        {
            _expired.Clear();
            foreach (var (key, claim) in _claims)
            {
                if (now >= claim.Until)
                    _expired.Add(key);
            }

            foreach (var key in _expired)
            {
                _claims.Remove(key);
            }
        }

        _claims[(grid, tile)] = (owner, now + duration);
    }

    private void OnRoundRestart(RoundRestartCleanupEvent args)
    {
        _claims.Clear();
        _danger.Clear();
    }
}
