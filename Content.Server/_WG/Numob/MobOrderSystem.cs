using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Systems;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob;

/// <summary>Decides which allies advance, move, wait or give covering fire.</summary>
public sealed partial class MobOrderSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private NumobSystem _ai = default!;
    [Dependency] private MobCoverSystem _cover = default!;
    [Dependency] private MobInventorySystem _inventory = default!;
    [Dependency] private MobSensesSystem _senses = default!;
    [Dependency] private MobSquadSystem _squad = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private NpcFactionSystem _faction = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private const float MovingSpeed = 0.3f;

    private readonly HashSet<Entity<MobOrderComponent>> _nearby = new();

    /// <summary>The mob's current order, cleared once it expires.</summary>
    public MobOrderKind GetOrder(EntityUid uid)
    {
        if (!TryComp<MobOrderComponent>(uid, out var order))
            return MobOrderKind.None;

        var now = _timing.CurTime;
        if (order.Kind != MobOrderKind.None && now >= order.Until)
            order.Kind = MobOrderKind.None;

        return order.Kind;
    }

    /// <summary>Whether the mob holds an advance place or may ask for one now.</summary>
    public bool CanAdvance(EntityUid uid)
    {
        if (!TryComp<MobOrderComponent>(uid, out var order))
            return true;

        var now = _timing.CurTime;
        if (order.Kind != MobOrderKind.None && now < order.Until)
            return order.Kind == MobOrderKind.Advance;

        return now >= order.NextCheck;
    }

    /// <summary>Keeps or grants the mob an advance place while few enough allies are advancing.</summary>
    public bool MayAdvance(EntityUid uid)
    {
        if (!TryComp<MobOrderComponent>(uid, out var order))
            return true;

        var now = _timing.CurTime;
        if (order.Kind != MobOrderKind.None && now < order.Until)
        {
            if (order.Kind != MobOrderKind.Advance)
                return false;

            order.Until = now + order.AdvanceTime;
            return true;
        }

        if (now < order.NextCheck)
            return false;

        order.NextCheck = now + order.Interval;
        if (!_squad.AdvanceAllowed(uid))
        {
            _ai.Record(uid, MobDecisionKind.AdvanceRefused, null, -1f);
            return false;
        }

        var own = _transform.GetMapCoordinates(uid);
        var advancing = 0;
        Gather((uid, order), own);
        foreach (var ally in _nearby)
        {
            if (ally.Comp.Kind == MobOrderKind.Advance && now < ally.Comp.Until)
                advancing++;
        }

        if (advancing >= order.Advancers)
        {
            _ai.Record(uid, MobDecisionKind.AdvanceRefused, own, advancing);
            return false;
        }

        order.Kind = MobOrderKind.Advance;
        order.Until = now + order.AdvanceTime;
        _ai.Record(uid, MobDecisionKind.AdvanceGranted, own, advancing);
        RequestSupport(uid);
        return true;
    }

    /// <summary>Whether the mob may move, which is limited by how many nearby allies are moving.</summary>
    public bool CanMove(EntityUid uid)
    {
        if (!TryComp<MobOrderComponent>(uid, out var order))
            return true;

        var now = _timing.CurTime;
        if (IsMoving((uid, order), now)
            || _senses.IsRushed(uid)
            || TryComp<MobSensesComponent>(uid, out var senses) && now < senses.ThreatUntil)
            return true;

        Gather((uid, order), _transform.GetMapCoordinates(uid));
        var moving = 0;
        foreach (var ally in _nearby)
        {
            if (IsMoving(ally, now))
                moving++;
        }

        return moving < (_nearby.Count + 1 >= order.LargeGroup ? order.LargeMovers : order.Movers);
    }

    /// <summary>Marks the mob as moving for its move time.</summary>
    public void StartMove(EntityUid uid)
    {
        if (!TryComp<MobOrderComponent>(uid, out var order))
            return;

        order.MovingSince = _timing.CurTime;
        order.MovingUntil = order.MovingSince + order.MoveTime;
    }

    /// <summary>Whether the mob is in its move time and either just started or still has speed.</summary>
    private bool IsMoving(Entity<MobOrderComponent> ent, TimeSpan now)
    {
        if (now >= ent.Comp.MovingUntil)
            return false;

        return now - ent.Comp.MovingSince < ent.Comp.MoveGrace
               || TryComp<PhysicsComponent>(ent, out var body)
                   && body.LinearVelocity.LengthSquared() > MovingSpeed * MovingSpeed;
    }

    /// <summary>Whether the mob is holding back for an ally.</summary>
    public bool IsWaiting(EntityUid uid)
    {
        return TryComp<MobOrderComponent>(uid, out var order) && _timing.CurTime < order.WaitingUntil;
    }

    /// <summary>Holds the mob back for a random wait.</summary>
    public void StartWait(EntityUid uid)
    {
        if (!TryComp<MobOrderComponent>(uid, out var order))
            return;

        var wait = _random.NextFloat(order.WaitMin, order.WaitMax);
        order.WaitingUntil = _timing.CurTime + TimeSpan.FromSeconds(wait);
    }

    /// <summary>Ends the mob's wait.</summary>
    public void EndWait(EntityUid uid)
    {
        if (TryComp<MobOrderComponent>(uid, out var order))
            order.WaitingUntil = TimeSpan.Zero;
    }

    /// <summary>Ends the wait of the nearest waiting ally.</summary>
    public void ReleaseWaiter(EntityUid uid)
    {
        if (!TryComp<MobOrderComponent>(uid, out var order))
            return;

        var now = _timing.CurTime;
        var own = _transform.GetMapCoordinates(uid);
        Entity<MobOrderComponent>? nearest = null;
        var nearestDistance = float.MaxValue;
        Gather((uid, order), own);
        foreach (var ally in _nearby)
        {
            if (now >= ally.Comp.WaitingUntil)
                continue;

            var distance = (_transform.GetMapCoordinates(ally).Position - own.Position).Length();
            if (distance >= nearestDistance)
                continue;

            nearestDistance = distance;
            nearest = ally;
        }

        if (nearest != null)
            nearest.Value.Comp.WaitingUntil = TimeSpan.Zero;
    }

    /// <summary>Orders the nearest ally that can fire on the hostile to give covering fire.</summary>
    public void RequestSupport(EntityUid uid)
    {
        var now = _timing.CurTime;
        if (!TryComp<MobOrderComponent>(uid, out var order) || now < order.NextRequest)
            return;

        order.NextRequest = now + order.Interval;
        if (!TryComp<MobSensesComponent>(uid, out var senses) || senses.Hostile == null)
            return;

        var own = _transform.GetMapCoordinates(uid);
        Entity<MobOrderComponent>? best = null;
        var bestDistance = float.MaxValue;
        Gather((uid, order), own);
        foreach (var ally in _nearby)
        {
            if (!CanSuppress(ally, now, out var position))
                continue;

            // Covering fire comes from an ally with ammo to spare, and never from one on its last rounds.
            var ammo = _inventory.GetAmmoState(ally);
            if (ammo >= MobAmmoState.Last)
                continue;

            var distance = (position.Position - own.Position).Length();
            if (ammo == MobAmmoState.Low)
                distance += order.LowAmmoPenalty;

            if (distance >= bestDistance)
                continue;

            bestDistance = distance;
            best = ally;
        }

        if (best == null)
            return;

        Give(best.Value, MobOrderKind.Suppress, order.SupportTime, now);
        _ai.Record(best.Value, MobDecisionKind.OrderSuppress, own);
    }

    /// <summary>Whether a squad mate, or with no squad a nearby ally, is reloading.</summary>
    public bool AllyReloading(EntityUid uid)
    {
        if (!TryComp<MobOrderComponent>(uid, out var order))
            return false;

        var now = _timing.CurTime;
        Gather((uid, order), _transform.GetMapCoordinates(uid));
        foreach (var ally in _nearby)
        {
            if (TryComp<MobInventoryComponent>(ally, out var inventory) && now < inventory.ReloadAt)
                return true;
        }

        return false;
    }

    /// <summary>
    /// Gathers the mob's living squad mates within its squad range, or with no squad the living friendly mobs in range.
    /// </summary>
    private void Gather(Entity<MobOrderComponent> ent, MapCoordinates own)
    {
        _nearby.Clear();
        if (_squad.TryGetGroup(ent, out var group))
        {
            var range = CompOrNull<MobSquadComponent>(ent)?.SquadRange ?? ent.Comp.Range;
            foreach (var member in group.Members)
            {
                if (member == ent.Owner || !TryComp<MobOrderComponent>(member, out var order)
                    || !_mobState.IsAlive(member))
                    continue;

                var at = _transform.GetMapCoordinates(member);
                if (at.MapId == own.MapId && (at.Position - own.Position).Length() <= range)
                    _nearby.Add((member, order));
            }

            return;
        }

        _lookup.GetEntitiesInRange(own, ent.Comp.Range, _nearby);
        _nearby.RemoveWhere(ally => ally.Owner == ent.Owner || !_mobState.IsAlive(ally)
            || !_faction.IsEntityFriendly(ent.Owner, ally.Owner));
    }

    /// <summary>Whether the free ally has a loaded gun and sees the hostile or a clear shot where last seen.</summary>
    private bool CanSuppress(Entity<MobOrderComponent> ally, TimeSpan now, out MapCoordinates position)
    {
        position = MapCoordinates.Nullspace;
        if (ally.Comp.Kind != MobOrderKind.None && now < ally.Comp.Until
            || now < ally.Comp.NextOrder
            || !TryComp<MobSensesComponent>(ally, out var senses)
            || senses.Hostile == null
            || senses.LastSeenPosition.MapId == MapId.Nullspace
            || !_ai.HasGun(ally)
            || _ai.HasEmptyGun(ally))
            return false;

        position = _transform.GetMapCoordinates(ally);
        if (senses.HostileVisible)
            return !TryComp<MobSquadComponent>(ally, out var squad) || squad.SlotTarget == null
                || now >= squad.SlotUntil;

        return _cover.IsExposed(senses.LastSeenPosition, position)
            && !_senses.AllyInFireLine(ally, position, senses.LastSeenPosition);
    }

    private static void Give(Entity<MobOrderComponent> ent, MobOrderKind kind, TimeSpan duration, TimeSpan now)
    {
        ent.Comp.Kind = kind;
        ent.Comp.Until = now + duration;
        ent.Comp.NextOrder = ent.Comp.Until + ent.Comp.Cooldown;
    }

    /// <summary>Orders a mob to give covering fire for a time.</summary>
    public void Suppress(EntityUid uid, TimeSpan duration)
    {
        if (TryComp<MobOrderComponent>(uid, out var order))
            Give((uid, order), MobOrderKind.Suppress, duration, _timing.CurTime);
    }

    /// <summary>Clears the mob's order.</summary>
    public void Clear(EntityUid uid)
    {
        if (TryComp<MobOrderComponent>(uid, out var order))
            order.Kind = MobOrderKind.None;
    }
}
