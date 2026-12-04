using System.Numerics;
using Content.Shared._WG.MeleeCombat;
using Content.Shared.Damage.Components;
using Content.Shared.Weapons.Melee;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._WG.MeleeCombat;

/// <summary>
/// Floor-layer melee visuals drawn below entities: mode-shaped windup silhouettes, tight guard rims with low-stamina
/// flicker, and dodge afterimages. Impacts, sweeps and glints render above entities in <see cref="WGMeleeImpactOverlay"/>.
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

    private static readonly Color GuardRim = Color.FromHex("#7fbfff").WithAlpha(0.9f);
    private static readonly Color ParryRim = Color.FromHex("#e6f6ff").WithAlpha(1f);
    private static readonly Color WindupFill = Color.FromHex("#ff4a4a").WithAlpha(0.85f);
    private static readonly Color CommittedFill = Color.FromHex("#d61818").WithAlpha(0.95f);
    private static readonly Color WindupRim = Color.FromHex("#ffd8d0").WithAlpha(0.92f);
    private static readonly Color AfterimageTint = Color.FromHex("#a8d0ff");

    /// <summary>Size of a raised guard's rim arc, in tiles.</summary>
    public const float GuardRadius = 0.68f;

    /// <summary>Narrowest wedge drawn, so a thrusting weapon's single-target heavy still shows.</summary>
    private const float MinWindupArc = 10f;

    /// <summary>Room past a telegraph's reach for its mode mark, in tiles.</summary>
    private const float Margin = 6f / EyeManager.PixelsPerMeter;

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
        DrawAfterimages(handle, args.MapId, bounds, args.Viewport.Eye?.Rotation ?? Angle.Zero);

        handle.UseShader(null);
        handle.Modulate = Color.White;
    }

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

                var lowStamina = 0f;
                if (_entities.TryGetComponent<StaminaComponent>(uid, out var stamina) && stamina.CritThreshold > 0f)
                {
                    var spent = stamina.StaminaDamage / stamina.CritThreshold;
                    if (spent > 0.65f)
                        lowStamina = Math.Clamp((spent - 0.65f) / 0.35f, 0f, 1f);
                }

                var shader = NextShader();
                shader.SetParameter("kind", 1f);
                shader.SetParameter("rim_color", parrying ? ParryRim : GuardRim);
                shader.SetParameter("glint", Math.Clamp(glint, -1f, 1f));
                shader.SetParameter("low_stamina", lowStamina);
                DrawShape(handle, shader, position, facing, arc, GuardRadius, time);
            }

            if (combatant.WindupWeapon is { } windup)
            {
                var (arc, reach, mode) = SwingShape(_entities, _combat, uid, windup);

                var committed = _combat.Committed(uid, combatant, windup);
                var shader = NextShader();
                shader.SetParameter("kind", 0f);
                shader.SetParameter("progress", _combat.WindupShare(combatant));
                shader.SetParameter("commit", _combat.Stat(uid, windup, WGMeleeStat.WindupCommitShare));
                shader.SetParameter("mode", (float) mode.Mark);
                shader.SetParameter("fill_color", committed ? CommittedFill : WindupFill);
                shader.SetParameter("rim_color", WindupRim);
                shader.SetParameter("mode_color", mode.Color.WithAlpha(0.95f));
                DrawShape(handle, shader, position, facing, arc, reach, time);
            }
        }
    }

    private void DrawAfterimages(DrawingHandleWorld handle, MapId map, Box2 bounds, Angle eyeRotation)
    {
        var now = _timing.RealTime;
        foreach (var effect in _effects.Active)
        {
            if (effect.Effect != WGMeleeEffect.Dodged || effect.Map != map || !bounds.Contains(effect.Origin))
                continue;

            if (!_entities.TryGetComponent<SpriteComponent>(effect.Subject, out var sprite) || effect.Trail.Count < 2)
                continue;

            var t = Math.Clamp((float) (now - effect.Start).TotalSeconds / effect.Duration, 0f, 1f);
            var rotation = _transform.GetWorldRotation(effect.Subject);
            // The newest point is where the body stands now; it needs no ghost.
            var ghosts = effect.Trail.Count - 1;
            for (var i = 0; i < ghosts; i++)
            {
                var alpha = 0.45f * (i + 1) / ghosts * (1f - t);
                handle.Modulate = AfterimageTint.WithAlpha(alpha);
                _sprite.RenderSprite((effect.Subject, sprite), handle, eyeRotation, rotation, effect.Trail[i]);
            }
        }

        handle.Modulate = Color.White;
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

    /// <summary>The wedge a heavy blow covers: its arc in degrees, its reach in tiles and its attack mode.</summary>
    public static (float Arc, float Reach, WGMeleeModePrototype Mode) SwingShape(IEntityManager entities,
        WGMeleeCombatSystem combat, EntityUid user, EntityUid weapon)
    {
        var melee = entities.GetComponentOrNull<MeleeWeaponComponent>(weapon);
        var arc = MathF.Max((float) combat.SwingAngle(user, weapon, melee?.Angle ?? Angle.FromDegrees(60.0)).Degrees,
            MinWindupArc);
        return (arc, combat.SwingRange(user, weapon, melee?.Range ?? 1.5f), combat.CurrentMode(user, weapon));
    }

    private ShaderInstance NextShader()
    {
        if (_shadersUsed == _shaders.Count)
            _shaders.Add(_prototypes.Index(TelegraphShader).InstanceUnique());

        var shader = _shaders[_shadersUsed++];
        shader.SetParameter("glint", -1f);
        shader.SetParameter("low_stamina", 0f);
        shader.SetParameter("mode", -1f);
        shader.SetParameter("progress", 0f);
        shader.SetParameter("commit", 0f);
        return shader;
    }
}
