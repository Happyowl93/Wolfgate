using System.Numerics;
using Content.Server.NPC.HTN;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;

namespace Content.Server._WG.Numob;

/// <summary>The sense pass: what each mob knows, sees and picks as its hostile.</summary>
public sealed partial class MobSensesSystem
{
    /// <summary>
    /// Makes a hostile known at a point someone else saw it, as placed there at <paramref name="seenAt"/>. The mob's
    /// own sighting this pass, or a newer placing, wins; a point the mob can see empty is dropped as any other.
    /// </summary>
    public void Recall(Entity<MobSensesComponent> ent, EntityUid hostile, EntityCoordinates at, TimeSpan seenAt, TimeSpan now,
        bool held = false)
    {
        var entry = Find(ent.Comp.Known, hostile);
        if (entry == null)
        {
            entry = new MobKnownHostile { Uid = hostile, Weapon = GetWeapon(hostile), NoticedAt = now, Held = held };
            ent.Comp.Known.Add(entry);
        }
        else
        {
            entry.Held = held;
            if (entry.Visible || entry.PositionAt >= seenAt)
                return;
        }

        entry.Position = at;
        entry.PositionAt = seenAt;
        if (entry.KnownUntil < now + ent.Comp.ThreatMemory)
            entry.KnownUntil = now + ent.Comp.ThreatMemory;
    }

    /// <summary>
    /// Holds the unseen hostiles enough of the mob's group already go after (<see cref="MobSquadComponent.Hunters"/>),
    /// so the rest watch for them instead of all setting out. A hostile that hurt the mob, or its own target, is never held.
    /// </summary>
    private void HoldHunted(EntityUid uid, List<MobKnownHostile> known, EntityUid? own)
    {
        if (known.Count == 0
            || !TryComp<MobSquadComponent>(uid, out var squad)
            || squad.Hunters <= 0
            || !_groups.TryGetKey(uid, out var key))
            return;

        var members = _groups.Members(key);
        foreach (var entry in known)
        {
            if (entry.Held || entry.Visible || entry.Damage > 0f || entry.Uid == own)
                continue;

            var hunters = 0;
            foreach (var member in members)
            {
                if (member != uid && CompOrNull<MobSensesComponent>(member)?.Hostile == entry.Uid && _mobState.IsAlive(member))
                    hunters++;
            }

            entry.Held = hunters >= squad.Hunters;
        }
    }

    /// <summary>
    /// Keeps a hostile in the mob's memory until at least the given time, for a module whose own grudge outlasts numob's
    /// memory of it: one it already knows stays where it was last placed, one it doesn't is placed where it stands now.
    /// </summary>
    public void KeepKnown(Entity<MobSensesComponent> ent, EntityUid hostile, TimeSpan until)
    {
        var now = _timing.CurTime;
        if (Find(ent.Comp.Known, hostile) is not { } entry)
        {
            Recall(ent, hostile, Transform(hostile).Coordinates, now, now);
            entry = Find(ent.Comp.Known, hostile);
        }

        if (entry != null && entry.KnownUntil < until)
            entry.KnownUntil = until;
    }

    /// <summary>
    /// Senses now: updates the mob's known hostiles, its hostile and allies, barks, alerts allies and schedules the
    /// next pass at its sense interval, or its contact interval while it has a hostile, an alert or is braced.
    /// </summary>
    public void Refresh(EntityUid uid, MobSensesComponent senses)
    {
        var now = _timing.CurTime;
        var interval = senses.Hostile != null || now < senses.AlertUntil || now < senses.BracedUntil
            ? senses.ContactSenseInterval
            : senses.SenseInterval;
        senses.NextSense = now + interval * _random.NextFloat(0.9f, 1.1f);
        _firstSeen.Clear();

        var own = _transform.GetMapCoordinates(uid);
        var vision = Vision(uid);
        var previous = senses.Hostile;
        var threat = now < senses.ThreatUntil ? senses.Threat : null;
        var known = senses.Known;

        var inverse = _transform.GetInvWorldMatrix(Transform(uid).ParentUid);
        var facing = _transform.GetWorldRotation(uid).ToWorldVec();
        var step = senses.LastSense == TimeSpan.Zero ? 0.5f : MathF.Min(1f, (float) (now - senses.LastSense).TotalSeconds);
        _noticed.Clear();
        var ownLocal = Vector2.Transform(own.Position, inverse);

        foreach (var entry in known)
        {
            entry.Visible = false;
            entry.Near = false;
        }

        _hostiles.Clear();
        _held.Clear();
        _faction.GetNearbyHostiles(uid, vision, _hostiles);
        var candidates = new MobSenseHostilesEvent(_hostiles, known, _held);
        RaiseLocalEvent(uid, ref candidates);
        foreach (var entry in known)
        {
            entry.Held = _held.Contains(entry.Uid);
        }

        foreach (var hostile in _hostiles)
        {
            if (!IsFighting(hostile))
                continue;

            var position = _transform.GetMapCoordinates(hostile);
            if (position.MapId != own.MapId)
                continue;

            var distance = (position.Position - own.Position).Length();
            if (distance > vision)
                continue;

            var visible = CanSee(own, position) && !IsStealthed(hostile, senses.StealthThreshold);
            var entry = Find(known, hostile);
            if (entry == null)
            {
                if (!visible || !Notice(uid, senses, hostile, own, position, distance, vision, facing, step, now))
                    continue;

                entry = new MobKnownHostile { Uid = hostile, NoticedAt = now, Held = _held.Contains(hostile) };
                known.Add(entry);
            }

            entry.Near = true;
            var anchored = visible || now - entry.PositionAt <= senses.Intuition ? _ai.Anchor(position) : entry.Position;
            entry.Position = anchored;

            if (!visible)
                continue;

            entry.Visible = true;
            entry.PositionAt = now;
            entry.Weapon = GetWeapon(hostile);
            if (entry.LastSeen == TimeSpan.Zero)
                _firstSeen.Add(hostile);

            entry.LastSeen = now;
            entry.SeenPosition = anchored;
            entry.Velocity = TryComp<PhysicsComponent>(hostile, out var moving)
                ? _ai.AnchorDirection(anchored, moving.LinearVelocity)
                : Vector2.Zero;
            entry.KnownUntil = now + senses.HostileMemory;

            var local = Vector2.Transform(position.Position, inverse);
            var toSelf = ownLocal - local;
            var sampled = (float) (now - entry.RushSampleAt).TotalSeconds;
            if (sampled > 0f
                && sampled <= senses.SenseInterval.TotalSeconds * 3
                && distance <= senses.RushRange
                && toSelf.Length() > 0.01f
                && Vector2.Dot(local - entry.RushSample, Vector2.Normalize(toSelf)) / sampled >= senses.RushSpeed)
            {
                if (now >= senses.RushedUntil)
                    _bark.TryBark(uid, MobBarkKind.Rushed);

                senses.RushedUntil = now + senses.RushHold;
            }

            entry.RushSample = local;
            entry.RushSampleAt = now;
        }

        var sensed = new MobSensedHostilesEvent(known, now);
        RaiseLocalEvent(uid, ref sensed);

        Forget(senses, step);
        var first = senses.LastSense == TimeSpan.Zero;
        var elapsed = (float) (now - senses.LastSense).TotalSeconds;
        senses.LastSense = now;
        MapCoordinates? lost = null;
        for (var i = known.Count - 1; i >= 0; i--)
        {
            var entry = known[i];
            var position = _ai.ToMap(entry.Position);
            entry.Distance = position.MapId == own.MapId ? (position.Position - own.Position).Length() : float.MaxValue;
            var alive = IsFighting(entry.Uid);
            var gone = entry.Uid != threat
                && (now >= entry.KnownUntil
                    || position.MapId != own.MapId
                    || !entry.Visible
                    && now - entry.PositionAt > senses.Intuition
                    && entry.Distance <= vision
                    && CanSee(own, position));

            if (!alive || gone)
            {
                if (alive && entry.Uid == previous && position.MapId == own.MapId)
                {
                    lost = position;
                    var velocity = _ai.ToWorldDirection(entry.SeenPosition, entry.Velocity);
                    senses.LostPosition = entry.Position;
                    senses.LostHeading = velocity.LengthSquared() > 0.25f
                        ? _ai.AnchorDirection(entry.Position, Vector2.Normalize(velocity))
                        : Vector2.Zero;
                    senses.LostAt = now;
                }

                known.RemoveAt(i);
                continue;
            }

            entry.Damage = MathF.Max(0f, entry.Damage - senses.DamageDecay * elapsed);
        }

        if (lost != null)
            _ai.Log(uid, MobDecisionKind.Lost, lost);

        if (lost != null)
            SetAlert(senses, lost.Value, now, now < senses.LoudUntil ? MobAlertKind.Loud : MobAlertKind.Quiet, true);

        if (previous != null && senses.GuardTime > TimeSpan.Zero)
            senses.GuardUntil = now + senses.GuardTime;

        senses.NearestAlly = null;
        senses.Hostiles = known.Count;
        senses.Guns = 0;
        var calm = known.Count == 0 && threat == null;
        if (calm && !first && now >= senses.AlertUntil)
        {
            ClearHostile(senses, vision);
            return;
        }

        senses.Allies = 0;
        var nearest = senses.AllyRange;
        _crowd.Clear();
        _nearby.Clear();
        _lookup.GetEntitiesInRange(own, senses.AllyRange, _nearby);
        foreach (var ally in _nearby)
        {
            if (ally.Owner == uid || !_mobState.IsAlive(ally) || !_ai.IsAlly(uid, ally.Owner))
                continue;

            senses.Allies++;
            if (TryComp<MobSensesComponent>(ally, out var allySenses) && allySenses.Hostile is { } theirs)
                _crowd[theirs] = _crowd.GetValueOrDefault(theirs) + 1;

            var distance = (_transform.GetMapCoordinates(ally).Position - own.Position).Length();
            if (distance > nearest)
                continue;

            nearest = distance;
            senses.NearestAlly = ally;
        }

        if (calm)
        {
            ClearHostile(senses, vision);
            return;
        }

        HoldHunted(uid, known, previous);
        var hard = TryComp<MobLeashComponent>(uid, out var leash) && leash.Hard;
        MobKnownHostile? best = null;
        var aim = known.Count > 1 && GetWeapon(uid) == MobThreatWeapon.Gun ? CompOrNull<MobAimComponent>(uid) : null;
        var stuck = aim != null
            && aim.BlockedAt != TimeSpan.Zero
            && (now - aim.BlockedAt).TotalSeconds <= aim.FireLineMoveAfter
            && (now - aim.BlockedSince).TotalSeconds >= aim.FireLineMoveAfter;
        foreach (var entry in known)
        {
            entry.Score = float.MinValue;
            var position = _ai.ToMap(entry.Position);
            if (position.MapId != own.MapId)
                continue;

            if (hard && !_ai.IsInsideLeash(uid, Transform(entry.Uid).GridUid, position))
                continue;

            if (entry.Weapon == MobThreatWeapon.Gun)
                senses.Guns++;

            if (entry.Held)
                continue;

            entry.Score = 1f - entry.Distance / MathF.Max(vision, 0.01f)
                + (entry.Visible ? senses.VisibleWeight : 0f)
                + senses.DamageWeight * MathF.Min(1f, entry.Damage / senses.DamageScale)
                - senses.CrowdWeight * _crowd.GetValueOrDefault(entry.Uid)
                + (entry.Uid == previous ? senses.StickWeight : 0f);

            if (aim != null && (entry.Uid == previous ? stuck : entry.Visible && AllyInFireLine(uid,
                    own,
                    position,
                    aim.FireLineRange,
                    aim.FireLineSpread,
                    aim.FireLineBody,
                    aim.FireLineLead,
                    aim.FireLineContact,
                    0f,
                    aim.FireLineMelee)))
                entry.Score -= senses.BlockedWeight;

            if (best == null || entry.Score > best.Score)
                best = entry;
        }

        known.Sort(static (a, b) => b.Score.CompareTo(a.Score));

        if (best == null)
        {
            ClearHostile(senses, vision);
            return;
        }

        if (best.Visible)
        {
            if (previous == null || senses.LostCalled)
                _bark.TryBark(uid, MobBarkKind.Contact);

            if (previous == null)
                senses.CalloutAt = now + TimeSpan.FromSeconds(_random.NextFloat(senses.CalloutDelayMin, senses.CalloutDelayMax));

            senses.LostCalled = false;
        }
        else if (!senses.LostCalled && best.Uid == previous && now - best.LastSeen > senses.LostGap)
        {
            senses.LostCalled = true;
            _bark.TryBark(uid, MobBarkKind.Lost);
        }

        UpdateVisibilityRethink(senses, best, previous, now);
        senses.Hostile = best.Uid;
        senses.HostilePosition = best.Position;
        senses.HostileDistance = best.Distance;
        senses.HostileVisible = best.Visible;
        senses.HostileWeapon = best.Weapon;
        if (best.LastSeen > TimeSpan.Zero)
        {
            senses.LastSeen = best.LastSeen;
            senses.LastSeenPosition = best.SeenPosition;
        }

        if (best.Uid != previous
            && TryComp<HTNComponent>(uid, out var htn)
            && htn.Blackboard.ContainsKey(TargetKey))
            htn.Blackboard.SetValue(TargetKey, best.Uid);

        if (best.Visible && now >= senses.CalloutAt)
            AlertAllies((uid, senses), _ai.ToMap(best.Position), null, now, best.Uid);

        if (senses.NoPath != null && (senses.NoPath != best.Uid || now - senses.NoPathAt > senses.NoPathMemory))
            senses.NoPath = null;
    }

    /// <summary>
    /// Asks for a replan when the hostile changes, or when it is first seen at all, at once. A flip of whether the same
    /// hostile is visible must hold for <see cref="MobSensesComponent.VisibilityHold"/> first, so one flickering in a
    /// doorway doesn't replan the mob every pass.
    /// </summary>
    private void UpdateVisibilityRethink(MobSensesComponent senses, MobKnownHostile best, EntityUid? previous, TimeSpan now)
    {
        if (best.Uid != previous || best.Visible && _firstSeen.Contains(best.Uid))
        {
            senses.Rethink = true;
            return;
        }

        if (best.Visible == senses.PlannedVisible)
        {
            senses.VisibilityChangedAt = TimeSpan.Zero;
            return;
        }

        if (senses.VisibilityChangedAt == TimeSpan.Zero)
            senses.VisibilityChangedAt = now;

        if (now - senses.VisibilityChangedAt >= senses.VisibilityHold)
            senses.Rethink = true;
    }
}
