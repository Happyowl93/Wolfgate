using System.Numerics;
using Content.Client._WG.Genitals;
using Content.Shared._WG.CCVar;
using Content.Shared._WG.Intimacy;
using Robust.Client.Graphics;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Enums;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Client._WG.Intimacy;

public sealed partial class IntimacySystem
{
    [Dependency] private IOverlayManager _overlays = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private ClientGenitalConsentSystem _consent = default!;
    private InteractionOverlay _effects = default!;
    private TimeSpan _nextSound;

    /// <summary>Local playback avoids broadcasting private sounds through the normal PVS.</summary>
    private void OnCue(InteractionCue cue)
    {
        if (!WolfgateCVars.AllowsAnatomy(_cfg) || !_cfg.GetCVar(WolfgateCVars.IntimacyEnabled)
            || !_consent.ViewerHasMaster() || !_consent.ViewerIsAdult()
            || !TryGetEntity(cue.From, out var from) || !TryGetEntity(cue.To, out var to))
            return;

        if (cue.Effect is InteractionEffect.Pour or InteractionEffect.Spill or InteractionEffect.Release
            && !_consent.CanNameFluids())
            return;

        _effects.Add(from.Value, to.Value, cue.Effect);
        if (_timing.CurTime < _nextSound && cue.Effect is InteractionEffect.Start or InteractionEffect.Beat)
            return;

        _nextSound = _timing.CurTime + TimeSpan.FromSeconds(0.7);
        var (sound, volume) = cue.Effect switch
        {
            InteractionEffect.Start => ("rustle1", -10f),
            InteractionEffect.Beat => ("rustle3", -16f),
            InteractionEffect.Pour => ("Fluids/slosh", -8f),
            InteractionEffect.Spill => ("Fluids/splat", -9f),
            InteractionEffect.Release => ("Fluids/glug", -11f),
            _ => ("pop", -10f),
        };
        var pitch = 0.96f + 0.06f * MathF.Sin((float) _timing.CurTime.TotalSeconds * 3);
        _audio.PlayGlobal(new SoundPathSpecifier($"/Audio/Effects/{sound}.ogg"), Filter.Local(), false,
            AudioParams.Default.WithVolume(volume).WithPitchScale(pitch));
    }
}

/// <summary>Render brief world-space pulses and gravity-driven drops under the sight mask.</summary>
internal sealed partial class InteractionOverlay : Overlay
{
    [Dependency] private IEntityManager _entities = default!;
    [Dependency] private IGameTiming _time = default!;
    private readonly SharedTransformSystem _transform;
    private readonly Func<NetEntity?> _selected;
    private readonly Queue<(EntityUid From, EntityUid To, InteractionEffect Effect, TimeSpan Born)> _cues = new();
    private static readonly Color Rose = Color.FromHex("#FF769F");
    private static readonly Color Pearl = Color.FromHex("#FFFAE3");

    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowFOV;

    public InteractionOverlay(Func<NetEntity?> selected)
    {
        _selected = selected;
        IoCManager.InjectDependencies(this);
        _transform = _entities.System<SharedTransformSystem>();
    }

    /// <summary>Discard effects on round reset or feature shutdown.</summary>
    public void Clear() => _cues.Clear();

    /// <summary>Bound work even in a crowd.</summary>
    public void Add(EntityUid from, EntityUid to, InteractionEffect effect)
    {
        if (_cues.Count >= 48)
            _cues.Dequeue();
        _cues.Enqueue((from, to, effect, _time.CurTime));
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var now = _time.CurTime;
        while (_cues.TryPeek(out var head) && (now - head.Born).TotalSeconds >= 1.4)
            _cues.Dequeue();

        var up = (-(args.Viewport.Eye?.Rotation ?? Angle.Zero)).RotateVec(Vector2.UnitY);
        var right = new Vector2(up.Y, -up.X);
        var handle = args.WorldHandle;
        if (_selected() is { } net && _entities.TryGetEntity(net, out var item)
            && _entities.TryGetComponent<TransformComponent>(item.Value, out var xf) && xf.MapID == args.MapId)
        {
            var position = _transform.GetWorldPosition(xf);
            var markerRadius = 0.28f + 0.04f * MathF.Sin((float) now.TotalSeconds * 5);
            handle.DrawCircle(position, markerRadius, Color.FromHex("#7DD8BF"), false);
        }

        foreach (var (from, to, effect, born) in _cues)
        {
            if (!_entities.TryGetComponent<TransformComponent>(from, out var a) || a.MapID != args.MapId
                || !_entities.TryGetComponent<TransformComponent>(to, out var b) || b.MapID != args.MapId)
                continue;

            var start = _transform.GetWorldPosition(a);
            var end = _transform.GetWorldPosition(b);
            if (Vector2.DistanceSquared(start, end) > 4f)
                continue;

            var age = (float) (now - born).TotalSeconds;
            if (effect is InteractionEffect.Start or InteractionEffect.Beat or InteractionEffect.Finish)
            {
                var t = age / 0.85f;
                if (t >= 1f)
                    continue;

                var center = (start + end) / 2 + up * (0.32f + 0.36f * t);
                var radius = (effect == InteractionEffect.Beat ? 0.18f : 0.32f) * MathF.Sqrt(t);
                var tint = Rose.WithAlpha(1 - t);
                handle.DrawCircle(center, radius, tint, false);
                for (var i = 0; i < 6; i++)
                {
                    var angle = i * MathF.Tau / 6 + t;
                    var offset = new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * radius;
                    handle.DrawCircle(center + offset, 0.045f * (1 - t), tint);
                }
                continue;
            }

            var pour = effect == InteractionEffect.Pour;
            var height = pour ? 0.95f : 0.22f;
            start += up * 0.03f;
            end -= up * (effect == InteractionEffect.Spill ? 0.48f : 0.28f);
            for (var i = 0; i < 24; i++)
            {
                var t = (age - i * 0.028f) / 0.46f;
                if (t is < 0 or > 1.5f)
                    continue;

                var drift = MathF.Sin(i * 2.4f);
                var flight = Math.Min(1, t);
                var arc = flight * (1 - flight);
                var point = Vector2.Lerp(start, end, flight) + up * (height * arc)
                    + right * ((from == to ? 0.9f : 0.14f) * arc + 0.04f * drift * flight);
                var splash = Math.Max(0, t - 1);
                point += right * (drift * splash * 0.55f) + up * (splash * (0.5f - 1.6f * splash));
                var radius = (0.046f + 0.011f * drift) * (1 - 2 * splash);
                handle.DrawCircle(point, radius + 0.012f, Color.Gray.WithAlpha(0.48f * (1 - 2 * splash)));
                handle.DrawCircle(point, radius, Pearl.WithAlpha(1 - 2 * splash));
            }
        }
    }
}
