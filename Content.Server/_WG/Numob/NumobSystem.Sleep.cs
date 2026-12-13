namespace Content.Server._WG.Numob;

public sealed partial class NumobSystem
{
    /// <summary>
    /// Whether the NPC sleep pass should treat the mob as having a player near. A mob in the middle of something
    /// (a fight, a flight, a walk home, looting) stays awake for its linger after the last player left its range.
    /// </summary>
    public bool KeepAwake(EntityUid uid, bool playerNear)
    {
        if (!Running || !TryComp<MobSensesComponent>(uid, out var senses))
            return playerNear;

        var now = _timing.CurTime;
        if (playerNear)
        {
            senses.PlayerNearAt = now;
            return true;
        }

        return senses.PlayerNearAt > TimeSpan.Zero
            && now - senses.PlayerNearAt <= senses.AwakeLinger
            && IsBusy(uid, senses);
    }

    private bool IsBusy(EntityUid uid, MobSensesComponent senses)
    {
        var now = _timing.CurTime;
        if (senses.Hostile != null
            || now < senses.ThreatUntil
            || now < senses.AlertUntil
            || TryComp<MobLootComponent>(uid, out var loot) && (loot.Body != null || loot.Item != null)
            || TryComp<MobMoraleComponent>(uid, out var morale) && morale.State >= MobMoraleState.Flee)
            return true;

        var xform = Transform(uid);
        return !IsInsideLeash(uid, xform.GridUid, _transform.GetMapCoordinates(uid, xform));
    }
}
