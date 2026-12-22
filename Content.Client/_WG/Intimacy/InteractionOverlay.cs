using System.Numerics;
using Content.Client._WG.Genitals;
using Content.Shared._WG.CCVar;
using Content.Shared._WG.Intimacy;
using Robust.Client.Graphics;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Enums;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Client._WG.Intimacy;

public sealed partial class IntimacySystem
{
    [Dependency] private IOverlayManager _overlays = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private ClientGenitalConsentSystem _consent = default!;
    private InteractionOverlay _effects = default!;
    private TimeSpan _nextSound;
    [Dependency] private IRobustRandom _random = default!;

    private void OnResidue(InteractionResidue residue)
    {
        if (_consent.CanNameFluids() && TryGetEntity(residue.Body, out var body))
            _effects.Mark(body.Value, residue);
    }

    private void Play(string sound, float volume, float pitch)
    {
        _audio.PlayGlobal(new SoundPathSpecifier($"/Audio/{sound}.ogg"), Filter.Local(), false,
            AudioParams.Default.WithVolume(volume).WithPitchScale(pitch));
    }

    private const string Bank = "_WG/Intimacy/";
    private readonly Dictionary<string, int> _lastTake = new();

    /// <summary>Pick another take without repeating the previous sample from the same bank.</summary>
    private string Take(string bank, int count)
    {
        var index = _random.Next(1, count + 1);
        if (_lastTake.TryGetValue(bank, out var previous) && index == previous)
            index = index % count + 1;
        _lastTake[bank] = index;
        return $"{Bank}{bank}{index}";
    }

    private string Contact(bool inner, InteractionIntensity intensity)
    {
        var prefix = inner ? "inner_" : "outer_";
        return intensity switch
        {
            InteractionIntensity.Gentle => Take(prefix + "gentle", 3),
            InteractionIntensity.Strong when _random.Next(3) == 0 => Take(prefix + "brutal", inner ? 3 : 2),
            InteractionIntensity.Strong => Take(prefix + "rough", 3),
            _ => Take(prefix + "firm", 3),
        };
    }

    private string Beat(InteractionCue cue) => cue.Sound switch
    {
        InteractionSound.Kiss => Take("saliva", 3),
        InteractionSound.Oral => Take("oral", 7),
        InteractionSound.Manual => Bank + "fap",
        InteractionSound.Pulse => Bank + "fingering",
        InteractionSound.Inner => Contact(true, cue.Intensity),
        InteractionSound.Outer => Contact(false, cue.Intensity),
        _ => cue.Style switch
        {
            InteractionStyle.Buzz => "Machines/buzz-two",
            InteractionStyle.Chime => $"Effects/Footsteps/bells{_random.Next(1, 6)}",
            InteractionStyle.Massage => "Items/Toys/toy_rustle",
            _ => $"Effects/rustle{_random.Next(1, 6)}",
        },
    };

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

        _effects.Add(from.Value, to.Value, cue);
        if (_timing.CurTime < _nextSound && cue.Effect is InteractionEffect.Start or InteractionEffect.Beat)
            return;

        _nextSound = _timing.CurTime + TimeSpan.FromSeconds(0.7);
        var sound = cue.Effect switch
        {
            InteractionEffect.Start when cue.Sound == InteractionSound.Inner => Take("insert", 2),
            InteractionEffect.Start when cue.Sound == InteractionSound.Outer => Bank + "segso",
            InteractionEffect.Start when cue.Sound == InteractionSound.Kiss => Take("saliva", 3),
            InteractionEffect.Start => $"Effects/rustle{_random.Next(1, 6)}",
            InteractionEffect.Beat => Beat(cue),
            InteractionEffect.Pour when cue.Sound == InteractionSound.OralFinish => Take("mouthend", 2),
            InteractionEffect.Pour when cue.Sound == InteractionSound.InternalFinish => Bank + "endin",
            InteractionEffect.Pour => Bank + "endout",
            InteractionEffect.Spill => "Effects/Fluids/splat",
            InteractionEffect.Release => "Effects/Fluids/glug",
            InteractionEffect.Tie => Take("inner_knotfuck", 4),
            InteractionEffect.Untie => Bank + "pop",
            InteractionEffect.Stop => "Effects/rustle5",
            _ => Bank + "end",
        };
        var volume = cue.Intensity switch
        {
            InteractionIntensity.Gentle => -19f,
            InteractionIntensity.Strong => -10f,
            _ => -14f,
        };
        var pitch = _random.Next(91, 109) / 100f;
        Play(sound, volume, pitch);
        if (cue.Voice != 0)
        {
            var voice = cue.Species switch
            {
                SpeciesReaction.Feline => "Nyanotrasen/Voice/Felinid/cat_purr1",
                SpeciesReaction.Canine => "_FarHorizons/Voice/Proto/Vulpkanin/yip",
                SpeciesReaction.Moth => "Voice/Moth/moth_chitter",
                SpeciesReaction.Reptile => "Animals/snake_hiss",
                SpeciesReaction.Avian => "_DV/Voice/Harpy/chirp1",
                SpeciesReaction.Slime => "Voice/Slime/slime_squish",
                SpeciesReaction.Synthetic => "Machines/quickbeep",
                SpeciesReaction.Insect => "Voice/Arachnid/arachnid_chitter",
                _ when cue.Sound == InteractionSound.Oral => cue.Voice == 2 ? Take("girlmouth", 2) : Take("guymouth", 5),
                _ => cue.Voice == 2 ? "Voice/Human/female_sigh" : "Voice/Human/male_sigh",
            };
            Play(voice, volume - 3, pitch);
        }
        if (cue.Bell && cue.Style != InteractionStyle.Chime)
            Play($"Effects/Footsteps/bells{_random.Next(1, 6)}", volume - 4, pitch);

        if (cue.Water)
            Play("Effects/Fluids/watersplash", volume - 8, pitch);
        if (cue.Surface == InteractionSurface.Table)
            Play(Take("table", 4), volume - 6, pitch);
        else if (cue.Surface == InteractionSurface.Bed)
            Play(Take("bed_squeak", 3), volume - 6, pitch);
        else if (cue.Surface == InteractionSurface.Seat)
            Play("Items/Toys/toy_rustle", volume - 6, pitch);

        if (cue.Effect != InteractionEffect.Beat || cue.Intensity == InteractionIntensity.Gentle)
            return;
        if (cue.Sound == InteractionSound.Inner)
            Play(Take("inner_plap_layer", 4), volume - 7, pitch);
        else if (cue.Sound == InteractionSound.Outer)
            Play(cue.Intensity == InteractionIntensity.Strong
                ? Take("thicc", 4) : Take("outer_wetness", 3), volume - 7, pitch);
    }
}

/// <summary>Render brief world-space pulses and gravity-driven drops under the sight mask.</summary>
public sealed partial class InteractionOverlay : Overlay
{
    [Dependency] private IEntityManager _entities = default!;
    [Dependency] private IGameTiming _time = default!;
    private readonly SharedTransformSystem _transform;
    private readonly Func<NetEntity?> _selected;
    private readonly Queue<(EntityUid From, EntityUid To, InteractionCue Cue, TimeSpan Born)> _cues = new();
    private static readonly Color Rose = Color.FromHex("#FF769F");
    private static readonly Color Pearl = Color.FromHex("#FFFAE3");
    private static readonly Color ClearFluid = Color.FromHex("#B3E3FF");
    private readonly Dictionary<EntityUid, (InteractionResidue Mark, TimeSpan Until)> _marks = new();
    private readonly List<EntityUid> _expired = new();

    /// <summary>Renew only while the server is still authorizing this viewer.</summary>
    public void Mark(EntityUid body, InteractionResidue residue) =>
        _marks[body] = (residue, _time.CurTime + TimeSpan.FromSeconds(1.3));

    /// <summary>Short-lived cues authorized for this viewport.</summary>
    public IEnumerable<(EntityUid From, EntityUid To, InteractionCue Cue, TimeSpan Born)> Cues => _cues;

    /// <summary>Whether a residue hint is fresh enough to render.</summary>
    public bool HasResidue(EntityUid uid) => _marks.TryGetValue(uid, out var entry) && entry.Until > _time.CurTime;

    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowFOV;

    public InteractionOverlay(Func<NetEntity?> selected)
    {
        _selected = selected;
        IoCManager.InjectDependencies(this);
        _transform = _entities.System<SharedTransformSystem>();
    }

    /// <summary>Discard effects on round reset or feature shutdown.</summary>
    public void Clear()
    {
        _cues.Clear();
        _marks.Clear();
    }

    /// <summary>Bound work even in a crowd.</summary>
    public void Add(EntityUid from, EntityUid to, InteractionCue cue)
    {
        if (_cues.Count >= 48)
            _cues.Dequeue();
        _cues.Enqueue((from, to, cue, _time.CurTime));
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var now = _time.CurTime;
        while (_cues.TryPeek(out var head) && (now - head.Born).TotalSeconds >= 2.2)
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

        _expired.Clear();
        foreach (var (uid, entry) in _marks)
        {
            if (now >= entry.Until || !_entities.TryGetComponent<TransformComponent>(uid, out var body))
            {
                _expired.Add(uid);
                continue;
            }
            if (body.MapID != args.MapId)
                continue;
            var mark = entry.Mark;
            var center = _transform.GetWorldPosition(body);
            var tint = (mark.Clear ? ClearFluid : Pearl).WithAlpha(mark.Dry ? 0.46f : 0.9f);
            for (var i = 0; i < 5; i++)
            {
                var point = center + right * ((i - 2) * 0.046f) - up * (0.025f * (i % 3));
                if (mark.Skin)
                    handle.DrawCircle(point - up * 0.04f, 0.035f, tint);
                if (mark.Face)
                    handle.DrawCircle(point + up * 0.26f, 0.032f, tint);
            }
        }
        foreach (var uid in _expired)
            _marks.Remove(uid);
        foreach (var (from, to, cue, born) in _cues)
        {
            var effect = cue.Effect;
            if (!_entities.TryGetComponent<TransformComponent>(from, out var a) || a.MapID != args.MapId
                || !_entities.TryGetComponent<TransformComponent>(to, out var b) || b.MapID != args.MapId)
                continue;

            var start = _transform.GetWorldPosition(a);
            var end = _transform.GetWorldPosition(b);
            if (Vector2.DistanceSquared(start, end) > 4f)
                continue;

            var age = (float) (now - born).TotalSeconds;
            if (effect is not (InteractionEffect.Pour or InteractionEffect.Release or InteractionEffect.Spill))
            {
                var t = age / 0.85f;
                if (t >= 1f)
                    continue;

                if (cue.Water)
                {
                    var feet = (start + end) * 0.5f - up * 0.3f;
                    var foam = Color.FromHex("#B2EAFF").WithAlpha(0.72f * (1 - t));
                    handle.DrawCircle(feet, 0.09f + t * 0.55f, foam, false);
                    for (var drop = -2; drop <= 2; drop++)
                    {
                        var flight = feet + right * (drop * 0.19f * t)
                            + up * (t * (1f - t) * (1.45f - 0.29f * Math.Abs(drop)));
                        handle.DrawCircle(flight, 0.022f * (1 - t), foam);
                    }
                }
                var center = (start + end) / 2 + up * (0.32f + 0.36f * t);
                var radius = (effect == InteractionEffect.Beat ? 0.18f : 0.32f) * MathF.Sqrt(t);
                var tint = (effect is InteractionEffect.Tie or InteractionEffect.Untie
                    ? Color.FromHex("#D1AEFF") : Rose).WithAlpha(1 - t);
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
            end += up * (cue.Face ? 0.26f : effect == InteractionEffect.Spill ? -0.48f : -0.16f);
            for (var burst = 0; burst < (pour ? cue.Bursts : 1); burst++)
            {
                for (var i = 0; i < 24; i++)
                {
                    var t = (age - burst * 0.46f - i * 0.015f) / 0.46f;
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
                    handle.DrawCircle(point, radius, (cue.Clear ? ClearFluid : Pearl).WithAlpha(1 - 2 * splash));
                }
            }
        }
    }
}
