using System.Numerics;
using Content.Shared._WG.MeleeCombat;
using Content.Shared.CombatMode;
using Content.Shared.Weapons.Melee;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._WG.MeleeCombat;

/// <summary>
/// Above-entity melee visuals: impact sparks, parry and clash stars, deflection skids, guard-break shards, feint
/// dissolves, mode-specific heavy sweeps, commit glints, riposte sparkles and winded breath puffs.
/// </summary>
public sealed class WGMeleeImpactOverlay : Overlay
{
    private static readonly ProtoId<ShaderPrototype> TelegraphShader = "WGMeleeTelegraph";

    private readonly IEntityManager _entities;
    private readonly IGameTiming _timing;
    private readonly IPrototypeManager _prototypes;
    private readonly SharedCombatModeSystem _combatMode;
    private readonly SharedTransformSystem _transform;
    private readonly WGMeleeCombatSystem _combat;
    private readonly WGMeleeEffectsSystem _effects;

    private static readonly Color SparkWhite = Color.FromHex("#ffffff");
    private static readonly Color GuardSpark = Color.FromHex("#9fc4ff");
    private static readonly Color ParrySpark = Color.FromHex("#bfe0ff");
    private static readonly Color DeflectSpark = Color.FromHex("#ffd75e");
    private static readonly Color ClashSpark = Color.FromHex("#ff9a2e");
    private static readonly Color ShardColor = Color.FromHex("#7fbfff");
    private static readonly Color FeintWhiff = Color.FromHex("#e0e6f0");
    private static readonly Color FeintCaughtColor = Color.FromHex("#b05cff");
    private static readonly Color CommitGlintColor = Color.FromHex("#ff5555");
    private static readonly Color RiposteGlintColor = Color.FromHex("#ffd75e");
    private static readonly Color BreathPuffColor = Color.FromHex("#dce6f2");

    private const float Margin = 6f / EyeManager.PixelsPerMeter;
    private const float Pixel = 1f / EyeManager.PixelsPerMeter;

    private readonly List<ShaderInstance> _shaders = new();
    private int _shadersUsed;

    public override OverlaySpace Space => OverlaySpace.WorldSpace;

    public WGMeleeImpactOverlay(IEntityManager entities, IGameTiming timing, IPrototypeManager prototypes)
    {
        _entities = entities;
        _timing = timing;
        _prototypes = prototypes;
        _combatMode = entities.System<SharedCombatModeSystem>();
        _transform = entities.System<SharedTransformSystem>();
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

        DrawEffects(handle, args.MapId, bounds);
        DrawCommitGlints(handle, args.MapId, bounds);
        DrawFighterTells(handle, args.MapId, bounds);

        handle.UseShader(null);
        handle.Modulate = Color.White;
    }

    private void DrawEffects(DrawingHandleWorld handle, MapId map, Box2 bounds)
    {
        var now = _timing.RealTime;
        var time = (float) (now.TotalSeconds % 600d);
        foreach (var effect in _effects.Active)
        {
            if (effect.Effect == WGMeleeEffect.Dodged || effect.Map != map || !bounds.Contains(effect.Origin))
                continue;

            var t = Math.Clamp((float) (now - effect.Start).TotalSeconds / effect.Duration, 0f, 1f);
            switch (effect.Effect)
            {
                case WGMeleeEffect.Guarded:
                    DrawSparks(handle, effect, t, 5, 5f, MathF.PI * 0.8f, SparkWhite, GuardSpark);
                    break;
                case WGMeleeEffect.Parried:
                    DrawSparks(handle, effect, t, 9, 10f, MathF.PI, SparkWhite, ParrySpark);
                    DrawStar(handle, effect.Origin, t, 6, SparkWhite);
                    break;
                case WGMeleeEffect.Deflected:
                    DrawSparks(handle, effect, t, 8, 9f, MathF.PI * 0.9f, SparkWhite, DeflectSpark);
                    DrawSkid(handle, effect, t, DeflectSpark);
                    DrawStar(handle, effect.Origin, t, 4, DeflectSpark);
                    break;
                case WGMeleeEffect.Clashed:
                    DrawSparks(handle, effect, t, 14, 13f, MathF.Tau, SparkWhite, ClashSpark);
                    DrawStar(handle, effect.Origin, t, 8, SparkWhite);
                    break;
                case WGMeleeEffect.GuardBroken:
                    DrawShards(handle, effect, t);
                    break;
                case WGMeleeEffect.HeavyReleased:
                    DrawSweep(handle, effect, t, time);
                    break;
                case WGMeleeEffect.Feinted:
                    DrawFeintDissolve(handle, effect, t);
                    break;
                case WGMeleeEffect.FeintCaught:
                    DrawShockRing(handle, effect.Origin, t, 5f, 14f, FeintCaughtColor);
                    break;
            }
        }
    }

    private void DrawCommitGlints(DrawingHandleWorld handle, MapId map, Box2 bounds)
    {
        var now = _timing.RealTime;
        foreach (var glint in _effects.CommitGlints)
        {
            if (glint.Map != map || !bounds.Contains(glint.Origin))
                continue;

            var t = Math.Clamp((float) (now - glint.Start).TotalSeconds / glint.Duration, 0f, 1f);
            var color = t < 0.35f ? SparkWhite : CommitGlintColor;
            DrawStar(handle, glint.Origin, t, 6, color);
        }
    }

    /// <summary>Diegetic status tells directly on the fighter: gold riposte glint and winded breath puffs.</summary>
    private void DrawFighterTells(DrawingHandleWorld handle, MapId map, Box2 bounds)
    {
        var curTime = _timing.CurTime;
        var time = (float) (_timing.RealTime.TotalSeconds % 600d);
        var fighters = _entities.EntityQueryEnumerator<WGMeleeCombatantComponent, TransformComponent>();
        while (fighters.MoveNext(out var uid, out var combatant, out var xform))
        {
            if (xform.MapID != map)
                continue;

            var (position, rotation) = _transform.GetWorldPositionRotation(xform);
            if (!bounds.Contains(position))
                continue;

            var facing = rotation.ToWorldVec();

            // Riposte ready: pulsing gold 4-point pixel sparkle at the fighter's weapon-front.
            if (curTime < combatant.RiposteUntil)
            {
                var pulse = 0.5f + 0.5f * MathF.Sin(time * 14f);
                var arm = pulse > 0.5f ? 3 : 2;
                var glintPos = position + facing * 0.42f + new Vector2(0f, MathF.Sin(time * 8f) * Pixel);
                DrawStar(handle, glintPos, 0.15f, arm, pulse > 0.7f ? SparkWhite : RiposteGlintColor);
            }

            // Heavily winded (>= 70% stamina spent) in combat mode: subtle rising breath puffs.
            if (combatant.WindedStep >= 14 && _combatMode.IsInCombatMode(uid))
            {
                var phase = (time * 0.85f + (uid.Id % 17) * 0.13f) % 1f;
                if (phase < 0.55f)
                {
                    var p = phase / 0.55f;
                    var alpha = (1f - p) * 0.65f;
                    var drift = new Vector2(facing.X * 6f + MathF.Sin(p * 4f) * 1.5f, 5f + p * 7f);
                    DrawPixel(handle, position, drift, BreathPuffColor.WithAlpha(alpha));
                    if (p < 0.35f)
                        DrawPixel(handle, position, drift + new Vector2(1f, 0f), BreathPuffColor.WithAlpha(alpha * 0.7f));
                }
            }
        }
    }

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

    private void DrawStar(DrawingHandleWorld handle, Vector2 origin, float t, int armPx, Color color)
    {
        var arm = (int) MathF.Round(armPx * (1f - t));
        if (arm <= 0)
            return;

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
            var distance = WGMeleeOverlay.GuardRadius * EyeManager.PixelsPerMeter + 10f * (1f - (1f - t) * (1f - t)) *
                (0.6f + 0.8f * Noise(effect.Seed, i + 20));
            var at = direction * distance;
            var color = ShardColor.WithAlpha(fade);
            DrawPixel(handle, effect.Origin, at, color);
            DrawPixel(handle, effect.Origin, at + new Vector2(1, 0), color);
            if (Noise(effect.Seed, i + 40) > 0.4f)
                DrawPixel(handle, effect.Origin, at + new Vector2(0, 1), color.WithAlpha(fade * 0.7f));
        }
    }

    /// <summary>Crisp dispersing pixels along the front arc when a fighter snaps out of a windup to feint.</summary>
    private void DrawFeintDissolve(DrawingHandleWorld handle, WGMeleeEffectInstance effect, float t)
    {
        const int motes = 10;
        var heading = MathF.Atan2(effect.Direction.Y, effect.Direction.X);
        var fade = (1f - t) * 0.85f;
        var expand = 1f - (1f - t) * (1f - t);
        for (var i = 0; i < motes; i++)
        {
            var spread = (i / (float) (motes - 1) - 0.5f) * MathF.PI * 0.55f;
            var angle = heading + spread + (Noise(effect.Seed, i) - 0.5f) * 0.25f;
            var dir = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
            var dist = (10f + 12f * Noise(effect.Seed, i + 30)) * (0.4f + 0.6f * expand);
            DrawPixel(handle, effect.Origin, dir * dist, FeintWhiff.WithAlpha(fade));
        }
    }

    /// <summary>An expanding pixel shock ring, used when a defender bites on a feint.</summary>
    private void DrawShockRing(DrawingHandleWorld handle, Vector2 origin, float t, float startPx, float endPx,
        Color color)
    {
        const int points = 16;
        var radius = MathHelper.Lerp(startPx, endPx, 1f - (1f - t) * (1f - t));
        var fade = (1f - t) * 0.9f;
        var tinted = color.WithAlpha(fade);
        for (var i = 0; i < points; i++)
        {
            var angle = i / (float) points * MathF.Tau;
            var offset = new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * radius;
            DrawPixel(handle, origin, offset, tinted);
        }
    }

    private void DrawSweep(DrawingHandleWorld handle, WGMeleeEffectInstance effect, float t, float time)
    {
        if (effect.Weapon is not { } weapon || !_entities.EntityExists(weapon))
            return;

        var melee = _entities.GetComponentOrNull<MeleeWeaponComponent>(weapon);
        var baseArc = melee?.Angle ?? Angle.FromDegrees(60.0);
        var arc = MathF.Max((float) _combat.SwingAngle(effect.Subject, weapon, baseArc).Degrees, WGMeleeOverlay.MinWindupArc);
        var reach = _combat.SwingRange(effect.Subject, weapon, melee?.Range ?? 1.5f);
        var mode = _combat.CurrentMode(effect.Subject, weapon);

        var shader = NextShader();
        shader.SetParameter("kind", 2f);
        shader.SetParameter("progress", t);
        shader.SetParameter("mode", (float) mode.Mark);
        shader.SetParameter("mode_color", mode.Mark == WGMeleeModeMark.None ? SparkWhite : mode.Color);
        DrawShape(handle, shader, effect.Origin, effect.Direction, arc, reach, time);
    }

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
        shader.SetParameter("low_stamina", 0f);
        shader.SetParameter("locked", 0f);
        shader.SetParameter("mode", -1f);
        shader.SetParameter("progress", 0f);
        shader.SetParameter("commit", 0f);
        return shader;
    }

    private static void DrawPixel(DrawingHandleWorld handle, Vector2 origin, Vector2 offsetPx, Color color)
    {
        var x = MathF.Round(offsetPx.X);
        var y = MathF.Round(offsetPx.Y);
        var corner = origin + new Vector2(x, y) * Pixel;
        handle.DrawRect(new Box2(corner, corner + new Vector2(Pixel)), color);
    }

    private static float Noise(int seed, int part)
    {
        var hash = unchecked((uint) (seed * 73856093) ^ (uint) (part * 19349663));
        hash ^= hash >> 13;
        hash = unchecked(hash * 0x5bd1e995);
        hash ^= hash >> 15;
        return (hash & 0xFFFF) / 65535f;
    }
}
