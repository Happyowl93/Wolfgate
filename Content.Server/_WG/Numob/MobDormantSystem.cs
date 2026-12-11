using Content.Shared.Damage;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob;

/// <summary>Wakes a dormant mob that sees a hostile or is hurt, and sends it home to sleep once quiet.</summary>
public sealed partial class MobDormantSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private NumobSystem _ai = default!;
    [Dependency] private MobCommandSystem _commands = default!;
    [Dependency] private MobSensesSystem _senses = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private static readonly TimeSpan DefaultInterval = TimeSpan.FromSeconds(0.5);

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MobDormantComponent, DamageChangedEvent>(OnDamageChanged);
    }

    private void OnDamageChanged(Entity<MobDormantComponent> ent, ref DamageChangedEvent args)
    {
        if (_ai.Running && args.DamageIncreased && args.Origin is { } origin && _ai.Attacker(origin) != ent.Owner)
            StartWake(ent, MobDormantWake.Hurt);
    }

    /// <summary>Whether the mob is dormant, re-checked once per sense interval.</summary>
    public bool IsDormant(EntityUid uid)
    {
        if (!TryComp<MobDormantComponent>(uid, out var dormant))
            return false;

        var now = _timing.CurTime;
        if (now < dormant.NextCheck)
            return dormant.Dormant;

        var senses = _senses.Sense(uid);
        dormant.NextCheck = now + (senses?.SenseInterval ?? DefaultInterval);
        dormant.Dormant = Evaluate((uid, dormant), senses, now);
        return dormant.Dormant;
    }

    /// <summary>Whether the awake mob is heading back to its leash home before going dormant.</summary>
    public bool IsReturning(EntityUid uid)
    {
        return !IsDormant(uid) && TryComp<MobDormantComponent>(uid, out var dormant) && dormant.Returning;
    }

    /// <summary>Gives up the walk home when no path to it is found.</summary>
    public void NoPath(EntityUid uid)
    {
        if (!TryComp<MobDormantComponent>(uid, out var dormant))
            return;

        dormant.Returning = false;
        dormant.ReturnFailed = true;
    }

    private bool IsAwayFromHome(Entity<MobDormantComponent> ent)
    {
        if (!TryComp<MobLeashComponent>(ent, out var leash) || !leash.Home.IsValid(EntityManager))
            return false;

        var own = _transform.GetMapCoordinates(ent);
        var home = _transform.ToMapCoordinates(leash.Home);
        return home.MapId == own.MapId && (home.Position - own.Position).Length() > ent.Comp.HomeRange;
    }

    /// <summary>Steps the dormant state: wakes after the delay, or after a quiet spell walks home and sleeps.</summary>
    private bool Evaluate(Entity<MobDormantComponent> ent, MobSensesComponent? senses, TimeSpan now)
    {
        var dormant = ent.Comp;

        // A command wakes the mob at once and keeps it from going back to sleep while it lasts.
        if (_commands.Kind(ent) is not (MobCommandKind.None or MobCommandKind.StandDown))
        {
            dormant.Awake = true;
            dormant.QuietSince = now;
            dormant.Returning = false;
            dormant.ReturnFailed = false;
            return false;
        }

        if (dormant.Awake)
        {
            if (senses is { Hostile: not null }
                || senses != null && (now < senses.ThreatUntil || now < senses.AlertUntil))
            {
                dormant.QuietSince = now;
                dormant.Returning = false;
                dormant.ReturnFailed = false;
                return false;
            }

            if (dormant.ResetAfter <= TimeSpan.Zero || now - dormant.QuietSince < dormant.ResetAfter)
                return false;

            if (!dormant.ReturnFailed && now - dormant.QuietSince < dormant.ResetAfter * 2 && IsAwayFromHome(ent))
            {
                dormant.Returning = true;
                return false;
            }

            dormant.Returning = false;
            dormant.ReturnFailed = false;
            dormant.Awake = false;
            dormant.WakeAt = TimeSpan.Zero;
            return true;
        }

        if (dormant.WakeAt == TimeSpan.Zero && senses is { Hostile: not null, HostileVisible: true })
            StartWake(ent, MobDormantWake.Seen);

        if (dormant.WakeAt == TimeSpan.Zero || now < dormant.WakeAt)
            return true;

        dormant.Awake = true;
        dormant.QuietSince = now;
        return false;
    }

    /// <summary>Starts the wake delay and logs why.</summary>
    private void StartWake(Entity<MobDormantComponent> ent, MobDormantWake reason)
    {
        if (ent.Comp.Awake || ent.Comp.WakeAt != TimeSpan.Zero)
            return;

        var xform = Transform(ent);
        var position = _transform.GetMapCoordinates(ent, xform);
        // Called for its side effect of setting the leash home before the mob leaves it.
        _ai.IsInsideLeash(ent, xform.GridUid, position);
        ent.Comp.WakeAt = _timing.CurTime + ent.Comp.WakeDelay;
        _ai.Log(ent, MobDecisionKind.Dormant, position, (float) reason);
    }
}
