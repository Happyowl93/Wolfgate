using System.Numerics;
using Content.Shared._WG.MeleeCombat;
using Content.Shared.Weapons.Melee;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._WG.MeleeCombat;

/// <summary>
/// Draws melee under each fighter, as pixel art. Telegraphs: a raised guard as a shield's edge that glints through its
/// parry window, and a heavy blow's full reach from the first frame with a bright edge sweeping out as it winds up, a
/// notch at its commit point, a rim that pulses once too late to feint and its attack mode's mark. Effects: sparks
/// where blows meet guards, the shards of a broken guard, a dodger's afterimages and a released heavy blow's sweep.
/// </summary>
public sealed class WGMeleeOverlay : Overlay
{
    private static readonly ProtoId<ShaderPrototype> TelegraphShader = "WGMeleeTelegraph";

    private readonly IEntityManager _entities;
    private readonly IGameTiming _timing;
    private readonly IPrototypeManager _prototypes;
    private readonly SharedTransformSystem _transform;
    private readonly SpriteSystem _sprite;
    private readonly WGMeleeCombatSystem _combat;
    private readonly WGMeleeEffectsSystem _effects;

    private static readonly Color GuardFill = Color.FromHex("#4fa3ff").WithAlpha(0.18f);
    private static readonly Color GuardRim = Color.FromHex("#7fbfff").WithAlpha(0.85f);
    private static readonly Color ParryRim = Color.FromHex("#d8ecff").WithAlpha(0.95f);
    private static readonly Color WindupFill = Color.FromHex("#ff4040").WithAlpha(0.55f);
    private static readonly Color CommittedFill = Color.FromHex("#c00000").WithAlpha(0.85f);
    private static readonly Color WindupRim = Color.FromHex("#ffd0c8").WithAlpha(0.9f);

    private static readonly Color SparkWhite = Color.FromHex("#ffffff");
    private static readonly Color GuardSpark = Color.FromHex("#9fc4ff");
    private static readonly Color ParrySpark = Color.FromHex("#bfe0ff");
    private static readonly Color DeflectSpark = Color.FromHex("#ffd75e");
    private static readonly Color ClashSpark = Color.FromHex("#ff9a2e");
    private static readonly Color ShardColor = Color.FromHex("#7fbfff");
    private static readonly Color AfterimageTint = Color.FromHex("#a8d0ff");

    /// <summary>Size of a raised guard's arc, in tiles.</summary>
    private const float GuardRadius = 0.75f;

    /// <summary>Narrowest wedge drawn, so a thrusting weapon's single-target heavy still shows.</summary>
    private const float MinWindupArc = 10f;

    /// <summary>Room past a telegraph's reach for its mode mark, in tiles.</summary>
    private const float Margin = 6f / EyeManager.PixelsPerMeter;

    private const float Pixel = 1f / EyeManager.PixelsPerMeter;

    /// <summary>One shader instance per telegraph drawn in a frame, since each carries its own parameters.</summary>
    private readonly List<ShaderInstance> _shaders = new();
    private int _shadersUsed;

    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowEntities;

    public WGMeleeOverlay(IEntityManager entities, IGameTiming timing, IPrototypeManager prototypes)
    {
        _entities = entities;
        _timing = timing;
        _prototypes = prototypes;
        _transform = entities.System<SharedTransformSystem>();
        _sprite = entities.System<SpriteSystem>();
        _combat = entities.System<WGMeleeCombatSystem>();
        _effects = entities.System<WGMeleeEffectsSystem>();
    }

    protected override void DisposeBehavior()
    {
        base.DisposeBehavior();
        foreach (var shader in _shaders)
        {
            shader.Dispose();
        }

        _shaders.Clear();
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (args.MapId == MapId.Nullspace)
            return;

        var handle = args.WorldHandle;
        var bounds = args.WorldAABB.Enlarged(2f);
        _shadersUsed = 0;

        DrawTelegraphs(handle, args.MapId, bounds);
        DrawEffects(handle, args.MapId, bounds, args.Viewport.Eye?.Rotation ?? Angle.Zero);

        handle.UseShader(null);
        handle.Modulate = Color.White;
    }

    #region Telegraphs

    private void DrawTelegraphs(DrawingHandleWorld handle, MapId map, Box2 bounds)
    {
        var now = _timing.CurTime;
        var time = (float) (_timing.RealTime.TotalSeconds % 600d);
        var fighters = _entities.EntityQueryEnumerator<WGMeleeCombatantComponent, TransformComponent>();
        while (fighters.MoveNext(out var uid, out var combatant, out var xform))
        {
            if (!combatant.Guarding && combatant.WindupWeapon == null || xform.MapID != map)
                continue;

            var (position, rotation) = _transform.GetWorldPositionRotation(xform);
            if (!bounds.Contains(position))
                continue;

            var facing = rotation.ToWorldVec();
            if (combatant.Guarding)
            {
                var held = _combat.HeldWeapon(uid);
                var arc = _combat.Stat(uid, held, WGMeleeStat.GuardArc);
                var window = _combat.Stat(uid, held, WGMeleeStat.ParryWindow);
                var parrying = now < combatant.ParryWindowEnd && window > 0f;
                var glint = parrying
                    ? 1f - (float) (combatant.ParryWindowEnd - now).TotalSeconds / window
                    : -1f;

                var shader = NextShader();
                shader.SetParameter("kind", 1f);
                shader.SetParameter("fill_color", GuardFill);
                shader.SetParameter("rim_color", parrying ? ParryRim : GuardRim);
                shader.SetParameter("glint", Math.Clamp(glint, -1f, 1f));
                DrawShape(handle, shader, position, facing, arc, GuardRadius, time);
            }

            if (combatant.WindupWeapon is { } windup)
            {
                // The heavy blow sweeps the weapon's own arc out to its reach, shown in full from the start.
                var melee = _entities.GetComponentOrNull<MeleeWeaponComponent>(windup);
                var arc = MathF.Max((float) (melee?.Angle.Degrees ?? 60.0), MinWindupArc);
                var reach = melee?.Range ?? 1.5f;
                var mode = _combat.CurrentMode(uid, windup);

                var shader = NextShader();
                shader.SetParameter("kind", 0f);
                shader.SetParameter("progress", _combat.WindupShare(combatant));
                shader.SetParameter("commit", _combat.Stat(uid, windup, WGMeleeStat.WindupCommitShare));
                shader.SetParameter("locked", _combat.FeintLocked(uid, combatant, windup) ? 1f : 0f);
                shader.SetParameter("mode", (float) mode.Mark);
                shader.SetParameter("fill_color",
                    _combat.Committed(uid, combatant, windup) ? CommittedFill : WindupFill);
                shader.SetParameter("rim_color", WindupRim);
                shader.SetParameter("mode_color", mode.Color.WithAlpha(0.9f));
                DrawShape(handle, shader, position, facing, arc, reach, time);
            }
        }
    }

    /// <summary>Draws a box around the fighter through the telegraph shader, which works out the shape inside.</summary>
    private void DrawShape(DrawingHandleWorld handle, ShaderInstance shader, Vector2 center, Vector2 facing,
        float arcDegrees, float radius, float time)
    {
        var extent = radius + Margin;
        shader.SetParameter("extent", extent);
        shader.SetParameter("facing", facing);
        shader.SetParameter("half_arc", MathHelper.DegreesToRadians(arcDegrees) / 2f);
        shader.SetParameter("radius", radius);
        shader.SetParameter("time", time);
        handle.UseShader(shader);
        handle.DrawRect(Box2.CenteredAround(center, new Vector2(extent * 2f)), Color.White);
        handle.UseShader(null);
    }

    private ShaderInstance NextShader()
    {
        if (_shadersUsed == _shaders.Count)
            _shaders.Add(_prototypes.Index(TelegraphShader).InstanceUnique());

        var shader = _shaders[_shadersUsed++];
        shader.SetParameter("glint", -1f);
        shader.SetParameter("locked", 0f);
        shader.SetParameter("mode", -1f);
        shader.SetParameter("progress", 0f);
        shader.SetParameter("commit", 0f);
        return shader;
    }

    #endregion

    #region Effects

    private void DrawEffects(DrawingHandleWorld handle, MapId map, Box2 bounds, Angle eyeRotation)
    {
        var now = _timing.RealTime;
        var time = (float) (now.TotalSeconds % 600d);
        foreach (var effect in _effects.Active)
        {
            if (effect.Map != map || !bounds.Contains(effect.Origin))
                continue;

            var t = Math.Clamp((float) (now - effect.Start).TotalSeconds / effect.Duration, 0f, 1f);
            switch (effect.Effect)
            {
                case WGMeleeEffect.Guarded:
                    DrawSparks(handle, effect, t, 5, 5f, MathF.PI * 0.8f, SparkWhite, GuardSpark);
                    break;
                case WGMeleeEffect.Parried:
                    DrawSparks(handle, effect, t, 8, 9f, MathF.PI, SparkWhite, ParrySpark);
                    DrawStar(handle, effect.Origin, t, 5, SparkWhite);
                    break;
                case WGMeleeEffect.Deflected:
                    DrawSparks(handle, effect, t, 7, 8f, MathF.PI * 0.9f, SparkWhite, DeflectSpark);
                    DrawSkid(handle, effect, t, DeflectSpark);
                    break;
                case WGMeleeEffect.Clashed:
                    DrawSparks(handle, effect, t, 12, 12f, MathF.Tau, SparkWhite, ClashSpark);
                    DrawStar(handle, effect.Origin, t, 7, SparkWhite);
                    break;
                case WGMeleeEffect.GuardBroken:
                    DrawShards(handle, effect, t);
                    break;
                case WGMeleeEffect.Dodged:
                    DrawAfterimages(handle, effect, t, eyeRotation);
                    break;
                case WGMeleeEffect.HeavyReleased:
                    DrawSweep(handle, effect, t, time);
                    break;
            }
        }
    }

    /// <summary>Rays of sparks thrown back from where a blow met the guard, thinning as they fly.</summary>
    private void DrawSparks(DrawingHandleWorld handle, WGMeleeEffectInstance effect, float t, int rays, float lengthPx,
        float spread, Color head, Color tail)
    {
        var fade = t < 0.6f ? 1f : 1f - (t - 0.6f) / 0.4f;
        var reach = 1f - (1f - t) * (1f - t);
        var heading = MathF.Atan2(effect.Direction.Y, effect.Direction.X);
        for (var i = 0; i < rays; i++)
        {
            var angle = heading + (Noise(effect.Seed, i) - 0.5f) * spread;
            var length = lengthPx * (0.55f + 0.45f * Noise(effect.Seed, i + 50)) * reach;
            var direction = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
            for (var step = length * 0.45f; step <= length; step += 1f)
            {
                var color = step > length - 1.5f ? head : tail;
                DrawPixel(handle, effect.Origin, direction * step, color.WithAlpha(fade));
            }
        }
    }

    /// <summary>A four-pointed glint at the contact point, shrinking away.</summary>
    private void DrawStar(DrawingHandleWorld handle, Vector2 origin, float t, int armPx, Color color)
    {
        var arm = (int) MathF.Round(armPx * (1f - t));
        var faded = color.WithAlpha(1f - t * 0.5f);
        DrawPixel(handle, origin, Vector2.Zero, faded);
        for (var i = 1; i <= arm; i++)
        {
            DrawPixel(handle, origin, new Vector2(i, 0), faded);
            DrawPixel(handle, origin, new Vector2(-i, 0), faded);
            DrawPixel(handle, origin, new Vector2(0, i), faded);
            DrawPixel(handle, origin, new Vector2(0, -i), faded);
            if (i <= arm / 2)
            {
                DrawPixel(handle, origin, new Vector2(i, i), faded);
                DrawPixel(handle, origin, new Vector2(-i, i), faded);
                DrawPixel(handle, origin, new Vector2(i, -i), faded);
                DrawPixel(handle, origin, new Vector2(-i, -i), faded);
            }
        }
    }

    /// <summary>Streaks running back toward the attacker, the blade skidding off a deflection.</summary>
    private void DrawSkid(DrawingHandleWorld handle, WGMeleeEffectInstance effect, float t, Color color)
    {
        var across = new Vector2(-effect.Direction.Y, effect.Direction.X);
        var fade = 1f - t;
        for (var line = -1; line <= 1; line++)
        {
            var start = 2f + 6f * t;
            var length = 4f + 2f * Noise(effect.Seed, line + 10);
            for (var step = start; step <= start + length; step += 1f)
            {
                DrawPixel(handle, effect.Origin, effect.Direction * step + across * (line * 2f),
                    color.WithAlpha(fade * (step - start) / length));
            }
        }
    }

    /// <summary>The guard's edge breaking into shards that scatter outward.</summary>
    private void DrawShards(DrawingHandleWorld handle, WGMeleeEffectInstance effect, float t)
    {
        const int shards = 9;
        var heading = MathF.Atan2(effect.Direction.Y, effect.Direction.X);
        var fade = 1f - t * t;
        for (var i = 0; i < shards; i++)
        {
            var along = (i / (float) (shards - 1) - 0.5f) * MathF.PI * 0.7f;
            var angle = heading + along + (Noise(effect.Seed, i) - 0.5f) * 0.3f;
            var direction = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
            var distance = GuardRadius * EyeManager.PixelsPerMeter + 10f * (1f - (1f - t) * (1f - t)) *
                (0.6f + 0.8f * Noise(effect.Seed, i + 20));
            var at = direction * distance;
            var color = ShardColor.WithAlpha(fade);
            DrawPixel(handle, effect.Origin, at, color);
            DrawPixel(handle, effect.Origin, at + new Vector2(1, 0), color);
            if (Noise(effect.Seed, i + 40) > 0.4f)
                DrawPixel(handle, effect.Origin, at + new Vector2(0, 1), color.WithAlpha(fade * 0.7f));
        }
    }

    /// <summary>Fading copies of the dodger's sprite where it was along the dash.</summary>
    private void DrawAfterimages(DrawingHandleWorld handle, WGMeleeEffectInstance effect, float t, Angle eyeRotation)
    {
        if (!_entities.TryGetComponent<SpriteComponent>(effect.Subject, out var sprite) || effect.Trail.Count < 2)
            return;

        var rotation = _transform.GetWorldRotation(effect.Subject);
        // The newest point is where the body stands now; it needs no ghost.
        var ghosts = effect.Trail.Count - 1;
        for (var i = 0; i < ghosts; i++)
        {
            var alpha = 0.45f * (i + 1) / ghosts * (1f - t);
            handle.Modulate = AfterimageTint.WithAlpha(alpha);
            _sprite.RenderSprite((effect.Subject, sprite), handle, eyeRotation, rotation, effect.Trail[i]);
        }

        handle.Modulate = Color.White;
    }

    /// <summary>The crescent a released heavy blow sweeps across its arc, in its attack mode's colour.</summary>
    private void DrawSweep(DrawingHandleWorld handle, WGMeleeEffectInstance effect, float t, float time)
    {
        if (effect.Weapon is not { } weapon || !_entities.EntityExists(weapon))
            return;

        var melee = _entities.GetComponentOrNull<MeleeWeaponComponent>(weapon);
        var arc = MathF.Max((float) (melee?.Angle.Degrees ?? 60.0), MinWindupArc);
        var reach = melee?.Range ?? 1.5f;
        var mode = _combat.CurrentMode(effect.Subject, weapon);

        var shader = NextShader();
        shader.SetParameter("kind", 2f);
        shader.SetParameter("progress", t);
        shader.SetParameter("mode_color", mode.Mark == WGMeleeModeMark.None ? SparkWhite : mode.Color);
        DrawShape(handle, shader, effect.Origin, effect.Direction, arc, reach, time);
    }

    /// <summary>One sprite pixel, <paramref name="offsetPx"/> pixels from <paramref name="origin"/>.</summary>
    private static void DrawPixel(DrawingHandleWorld handle, Vector2 origin, Vector2 offsetPx, Color color)
    {
        var x = MathF.Round(offsetPx.X);
        var y = MathF.Round(offsetPx.Y);
        var corner = origin + new Vector2(x, y) * Pixel;
        handle.DrawRect(new Box2(corner, corner + new Vector2(Pixel)), color);
    }

    /// <summary>A repeatable 0..1 number for an effect's <paramref name="seed"/> and part.</summary>
    private static float Noise(int seed, int part)
    {
        var hash = unchecked((uint) (seed * 73856093) ^ (uint) (part * 19349663));
        hash ^= hash >> 13;
        hash = unchecked(hash * 0x5bd1e995);
        hash ^= hash >> 15;
        return (hash & 0xFFFF) / 65535f;
    }

    #endregion
}
