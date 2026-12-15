using Robust.Shared.Timing;

namespace Content.Server._WG.Numob;

public sealed partial class NumobSystem
{
    private bool _lowPower;
    private int _lowPowerBudget;
    private int _thinks;
    private GameTick _thinksTick;

    /// <summary>
    /// Whether the NPC sleep pass should treat the mob as having a player near. A mob in the middle of something
    /// (a fight, a flight, a walk home, looting) stays awake for its linger after the last player left its range.
    /// In low power no mob sleeps: one with no player near and nothing going on goes into low energy, where it
    /// thinks less often (<see cref="Thinks"/>).
    /// </summary>
    public bool KeepAwake(EntityUid uid, bool playerNear)
    {
        if (!Running || !TryComp<MobSensesComponent>(uid, out var senses))
            return playerNear;

        var now = _timing.CurTime;
        if (playerNear)
        {
            senses.PlayerNearAt = now;
            senses.LowEnergy = false;
            return true;
        }

        // Asleep off a grid it would drift on for ever, so it stays awake until it is back inside its leash.
        var xform = Transform(uid);
        var adrift = xform.GridUid == null && !IsInsideLeash(uid, null, _transform.GetMapCoordinates(uid, xform));
        var lingering = senses.PlayerNearAt > TimeSpan.Zero && now - senses.PlayerNearAt <= senses.AwakeLinger;
        if (adrift || IsBusy(uid, senses) && (_lowPower || lingering))
        {
            senses.LowEnergy = false;
            return true;
        }

        if (!_lowPower)
        {
            senses.LowEnergy = false;
            return false;
        }

        if (!senses.LowEnergy)
        {
            senses.LowEnergy = true;
            senses.LastThink = now;
            // Spread over the interval by entity id, so mobs that went quiet together do not think on one tick.
            senses.NextThink = now + senses.LowEnergyThink * ((uid.Id & 15) / 16f);
        }

        return true;
    }

    /// <summary>
    /// Whether the mob thinks this tick, and how much time the think covers. A mob not in low energy thinks every
    /// tick. One in low energy thinks once per <see cref="MobSensesComponent.LowEnergyThink"/> and is given the time
    /// since its last think, so its waits and cooldowns keep real time. At most the low power budget of such thinks
    /// start in one tick, and the rest wait for a later one. A hostile, an alert, a hit or a forced replan ends low
    /// energy at once. The answer is the same for every caller within a tick.
    /// </summary>
    public bool Thinks(EntityUid uid, float frameTime, out float elapsed)
    {
        elapsed = frameTime;
        if (!_sensesQuery.TryComp(uid, out var senses) || !senses.LowEnergy)
            return true;

        var tick = _timing.CurTick;
        if (senses.ThinkTick == tick)
        {
            elapsed = senses.ThinkElapsed;
            return senses.ThinkGranted;
        }

        var now = _timing.CurTime;
        senses.ThinkTick = tick;
        senses.ThinkElapsed = frameTime;
        senses.ThinkGranted = true;
        if (!_lowPower || senses.Rethink || senses.Hostile != null || now < senses.ThreatUntil
            || now < senses.AlertUntil)
        {
            senses.LowEnergy = false;
            return true;
        }

        if (_thinksTick != tick)
        {
            _thinksTick = tick;
            _thinks = 0;
        }

        if (now < senses.NextThink || _thinks >= _lowPowerBudget)
        {
            senses.ThinkGranted = false;
            return false;
        }

        _thinks++;
        elapsed = senses.ThinkElapsed = MathF.Max(frameTime, (float) (now - senses.LastThink).TotalSeconds);
        senses.LastThink = now;
        senses.NextThink = now + senses.LowEnergyThink;
        return true;
    }

    private bool IsBusy(EntityUid uid, MobSensesComponent senses)
    {
        var now = _timing.CurTime;
        if (senses.Hostile != null
            || now < senses.ThreatUntil
            || now < senses.AlertUntil
            || now < senses.TenseUntil
            || TryComp<MobLootComponent>(uid, out var loot) && (loot.Body != null || loot.Item != null)
            || TryComp<MobAidComponent>(uid, out var aid) && (aid.Patient != null || aid.Seeking != null)
            || TryComp<MobMoraleComponent>(uid, out var morale) && morale.State >= MobMoraleState.Flee
            || TryComp<MobWaryComponent>(uid, out var wary) && wary.State >= MobWaryState.Hold)
            return true;

        var xform = Transform(uid);
        return !IsInsideLeash(uid, xform.GridUid, _transform.GetMapCoordinates(uid, xform));
    }
}
