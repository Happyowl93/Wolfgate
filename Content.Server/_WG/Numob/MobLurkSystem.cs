using Content.Shared.Damage;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Systems;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob;

/// <summary>Decides whether a mob lurks out of a hostile's sight, and when it commits to the fight.</summary>
public sealed partial class MobLurkSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private NumobSystem _ai = default!;
    [Dependency] private MobSensesSystem _senses = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private NpcFactionSystem _faction = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private static readonly TimeSpan DefaultInterval = TimeSpan.FromSeconds(0.5);

    private readonly HashSet<Entity<MobLurkComponent>> _nearby = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MobLurkComponent, DamageChangedEvent>(OnDamageChanged);
    }

    private void OnDamageChanged(Entity<MobLurkComponent> ent, ref DamageChangedEvent args)
    {
        if (_ai.Enabled && args.DamageIncreased && args.Origin is { } origin && _ai.Attacker(origin) != ent.Owner)
            ent.Comp.HurtUntil = _timing.CurTime + ent.Comp.Patience;
    }

    /// <summary>Whether the mob lurks, re-checked once per sense interval.</summary>
    public bool ShouldLurk(EntityUid uid)
    {
        if (!TryComp<MobLurkComponent>(uid, out var lurk))
            return false;

        var now = _timing.CurTime;
        if (now < lurk.NextCheck)
            return lurk.Lurking;

        var senses = _senses.Sense(uid);
        lurk.NextCheck = now + (senses?.SenseInterval ?? DefaultInterval);
        lurk.Lurking = Evaluate((uid, lurk), senses, now);
        return lurk.Lurking;
    }

    /// <summary>Gets the position the mob lurks from, when it lurks.</summary>
    public bool TryGetTarget(EntityUid uid, out MapCoordinates target)
    {
        target = MapCoordinates.Nullspace;
        if (!ShouldLurk(uid) || !TryComp<MobLurkComponent>(uid, out var lurk))
            return false;

        target = lurk.Target;
        return true;
    }

    /// <summary>Ends the lurk when no hiding point can be reached.</summary>
    public void NoPath(EntityUid uid)
    {
        if (TryComp<MobLurkComponent>(uid, out var lurk) && lurk.Lurking)
            Commit((uid, lurk), MobLurkCommit.NoPath);
    }

    /// <summary>Decides whether the mob keeps lurking, and commits it when a limit is hit.</summary>
    private bool Evaluate(Entity<MobLurkComponent> ent, MobSensesComponent? senses, TimeSpan now)
    {
        var lurk = ent.Comp;
        MapCoordinates target;
        if (senses is { Hostile: not null })
        {
            target = senses.HostilePosition;
        }
        else if (!_senses.TryGetAlert(ent, out target, out var kind) || kind != MobAlertKind.Contact)
        {
            if (!lurk.Lurking)
            {
                if (kind == MobAlertKind.Quiet && (!lurk.Committed || now - lurk.Since >= lurk.Patience))
                {
                    lurk.Aware = false;
                    lurk.Committed = false;
                }

                return false;
            }

            if (now - lurk.Since >= lurk.Patience)
            {
                _senses.Alert(ent, lurk.Target);
                return Commit(ent, MobLurkCommit.Time);
            }

            target = lurk.Target;
        }

        if (lurk.Committed)
            return false;

        var own = _transform.GetMapCoordinates(ent);
        if (target.MapId != own.MapId)
            return false;

        var distance = (target.Position - own.Position).Length();
        if (!lurk.Aware && distance > lurk.Notice)
            return false;

        if (!lurk.Aware)
        {
            lurk.Aware = true;
            lurk.Since = now;
        }

        if (now < lurk.HurtUntil)
            return Commit(ent, MobLurkCommit.Hurt);

        if ((senses?.Allies ?? 0) > lurk.MaxAllies)
            return Commit(ent, MobLurkCommit.Allies);

        if (now - lurk.Since >= lurk.Patience)
            return Commit(ent, MobLurkCommit.Time);

        if (distance <= lurk.Range && (!lurk.LetPass || senses == null || SecondIsClose(senses, own, lurk.Range)))
            return Commit(ent, MobLurkCommit.Close);

        _nearby.Clear();
        _lookup.GetEntitiesInRange(target, lurk.Range, _nearby);
        foreach (var other in _nearby)
        {
            if (other.Owner != ent.Owner && _mobState.IsAlive(other)
                && _faction.IsEntityFriendly(ent.Owner, other.Owner))
                return Commit(ent, MobLurkCommit.Allies);
        }

        lurk.Target = target;
        return true;
    }

    /// <summary>True with one hostile known, or once two of them are within range.</summary>
    private static bool SecondIsClose(MobSensesComponent senses, MapCoordinates own, float range)
    {
        if (senses.Known.Count < 2)
            return true;

        var close = 0;
        foreach (var known in senses.Known)
        {
            if (known.Position.MapId == own.MapId && (known.Position.Position - own.Position).Length() <= range)
                close++;
        }

        return close >= 2;
    }

    /// <summary>Stops lurking and commits to the fight. Always returns false.</summary>
    private bool Commit(Entity<MobLurkComponent> ent, MobLurkCommit reason)
    {
        ent.Comp.Committed = true;
        ent.Comp.Since = _timing.CurTime;
        ent.Comp.Lurking = false;
        _ai.Record(ent, MobDecisionKind.Lurk, _transform.GetMapCoordinates(ent), (float) reason);
        return false;
    }
}
