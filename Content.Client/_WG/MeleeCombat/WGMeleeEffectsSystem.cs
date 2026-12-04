using System.Numerics;
using Content.Shared._WG.MeleeCombat;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Client._WG.MeleeCombat;

/// <summary>One melee effect being drawn: where it happened, which way, and since when.</summary>
public sealed class WGMeleeEffectInstance
{
    public WGMeleeEffect Effect;
    public MapId Map;

    /// <summary>Where the blow met the guard, or where the dodge or swing began.</summary>
    public Vector2 Origin;

    /// <summary>For sparks, from the defender toward the attacker; for a dodge or a swing, its heading.</summary>
    public Vector2 Direction;

    /// <summary>Real time it began; effects run on real time, so a predicted one starts with the frame it shows in.</summary>
    public TimeSpan Start;
    public float Duration;

    /// <summary>The dodger, for its afterimage, or the swinger.</summary>
    public EntityUid Subject;

    public EntityUid? Weapon;

    /// <summary>Varies sparks and shards between effects.</summary>
    public int Seed;

    /// <summary>A dodger's recent positions, oldest first.</summary>
    public readonly List<Vector2> Trail = new();
}

/// <summary>
/// Collects the melee effects to draw, from the server for other fighters and from prediction for the local one:
/// sparks where blows meet guards, shards of a broken guard, a dodger's afterimage and a heavy blow's sweep.
/// </summary>
public sealed partial class WGMeleeEffectsSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    /// <summary>Distance from the defender's centre to where a blow meets the guard, in tiles.</summary>
    private const float ContactReach = 0.35f;

    /// <summary>Seconds between afterimages along a dodge.</summary>
    private const float TrailInterval = 0.04f;

    private readonly List<WGMeleeEffectInstance> _active = new();
    private float _trailAccumulator;
    private int _seed;

    public IReadOnlyList<WGMeleeEffectInstance> Active => _active;

    public override void Initialize()
    {
        base.Initialize();
        // From the server for others' effects, raised locally for the ones this client predicts.
        SubscribeAllEvent<WGMeleeEffectEvent>(OnEffect);
    }

    private void OnEffect(WGMeleeEffectEvent ev)
    {
        if (!TryGetEntity(ev.Subject, out var subject) || !TryComp<TransformComponent>(subject, out var xform))
            return;

        var position = _transform.GetWorldPosition(xform);
        var instance = new WGMeleeEffectInstance
        {
            Effect = ev.Effect,
            Map = xform.MapID,
            Origin = position,
            Direction = ev.Direction,
            Start = _timing.RealTime,
            Duration = DurationOf(ev.Effect),
            Subject = subject.Value,
            Weapon = GetEntity(ev.Weapon),
            Seed = ++_seed,
        };

        // Sparks fly where the blow met the guard, between the two bodies.
        if (TryGetEntity(ev.Other, out var other) && TryComp<TransformComponent>(other, out var otherXform) &&
            otherXform.MapID == xform.MapID)
        {
            var toward = _transform.GetWorldPosition(otherXform) - position;
            if (toward.LengthSquared() > 1e-4f && ev.Effect != WGMeleeEffect.GuardBroken)
            {
                instance.Direction = Vector2.Normalize(toward);
                instance.Origin = position + instance.Direction * ContactReach;
            }
        }

        if (ev.Effect == WGMeleeEffect.Dodged)
            instance.Trail.Add(position);

        _active.Add(instance);
    }

    private static float DurationOf(WGMeleeEffect effect)
    {
        return effect switch
        {
            WGMeleeEffect.Guarded => 0.2f,
            WGMeleeEffect.Parried => 0.35f,
            WGMeleeEffect.Deflected => 0.35f,
            WGMeleeEffect.Clashed => 0.45f,
            WGMeleeEffect.GuardBroken => 0.5f,
            WGMeleeEffect.Dodged => 0.4f,
            WGMeleeEffect.HeavyReleased => 0.25f,
            _ => 0.3f,
        };
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        var now = _timing.RealTime;
        _active.RemoveAll(e => (now - e.Start).TotalSeconds > e.Duration || !Exists(e.Subject));

        _trailAccumulator += frameTime;
        if (_trailAccumulator < TrailInterval)
            return;

        _trailAccumulator = 0f;
        foreach (var effect in _active)
        {
            // The afterimages follow the dash while it lasts, then fade where they were left.
            if (effect.Effect != WGMeleeEffect.Dodged || (now - effect.Start).TotalSeconds > effect.Duration * 0.6f)
                continue;

            effect.Trail.Add(_transform.GetWorldPosition(effect.Subject));
        }
    }
}
