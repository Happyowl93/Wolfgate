using System.Numerics;
using Robust.Client.Graphics;
using Robust.Client.GameObjects;
using Content.Shared.Humanoid;
using Content.Shared.Damage.Components;
using Content.Client._Mono.Tiles;
using Content.Shared._Mono.Tiles;
using Content.Shared._WG.Liquids;

namespace Content.Client._WG.Liquids;

/// <summary>Moves the existing wading shader's waterline with the local column.</summary>
public sealed partial class WGLiquidVisualsSystem : EntitySystem
{
    [Dependency] private SpriteSystem _sprites = default!;
    [Dependency] private WGLiquidSystem _liquids = default!;

    [Dependency] private IOverlayManager _overlays = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    private WGWakeOverlay _wake = default!;

    public override void Initialize()
    {
        base.Initialize();
        _overlays.AddOverlay(_wake = new WGWakeOverlay());
        SubscribeLocalEvent<WGMarineWakeComponent, MoveEvent>(OnBoat);
        SubscribeLocalEvent<TileShaderTargetComponent, MoveEvent>(OnStep);
        SubscribeLocalEvent<TileShaderTargetComponent, TileShaderParametersEvent>(OnWaterline);
    }

    public override void Shutdown()
    {
        _overlays.RemoveOverlay<WGWakeOverlay>();
        base.Shutdown();
    }

    private void OnBoat(Entity<WGMarineWakeComponent> ent, ref MoveEvent ev)
    {
        var delta = ev.NewPosition.Position - ev.OldPosition.Position;
        if (ev.NewPosition.EntityId != ev.OldPosition.EntityId || delta.LengthSquared() < 0.0001f ||
            (ev.NewPosition.Position * 2f).Floored() == (ev.OldPosition.Position * 2f).Floored())
            return;
        var course = Vector2.Normalize(delta);
        var beam = new Vector2(-course.Y, course.X) * 2f;
        var stern = _transform.GetWorldPosition(ent.Owner) - course * 2.8f;
        _wake.Add(ev.Component.MapID, stern + beam, 1.15f);
        _wake.Add(ev.Component.MapID, stern - beam, 1.15f);
    }

    private void OnStep(Entity<TileShaderTargetComponent> ent, ref MoveEvent ev)
    {
        if (ev.NewPosition.Position.Floored() == ev.OldPosition.Position.Floored() ||
            _liquids.Contact(ent) is not { Depth: > 0 } water)
            return;
        _wake.Add(ev.Component.MapID, _transform.GetWorldPosition(ent.Owner), 0.35f + MathF.Min(water.Depth, 1f) * 0.22f);
    }

    private void OnWaterline(Entity<TileShaderTargetComponent> ent, ref TileShaderParametersEvent args)
    {
        var water = _liquids.Contact(ent);
        if (water.Depth <= 0 && args.Tile.WGLiquidDepth <= 0 && args.Tile.WGBasinDepth == 0)
            return;
        var height = 1f;
        if (TryComp<SpriteComponent>(ent, out var sprite))
        {
            var bounds = _sprites.GetLocalBounds((ent.Owner, sprite));
            // The post-shader target already follows pixel shifts. Ignore oversized equipment layers on humanoids.
            height = MathF.Max(0.01f, HasComp<HumanoidAppearanceComponent>(ent)
                ? MathF.Abs(sprite.Scale.Y) : bounds.Height);
            args.Shader.SetParameter("GROUND", -height * 0.5f - bounds.Center.Y);
        }

        var reserve = water.Infinite && TryComp<StaminaComponent>(ent, out var stamina)
            ? WGSwimming.Reserve(stamina) / Math.Max(1f, stamina.CritThreshold) : 1f;
        args.Shader.SetParameter("SUBMERGE_HEIGHT", WGSwimming.Waterline(water.Depth, height, reserve));
        args.Shader.SetParameter("TINT", water.Tint);
        args.Shader.SetParameter("TINT_STRENGTH", 0.48f);
        args.Shader.SetParameter("SUBMERGED_ALPHA", 0.58f);
        args.Shader.SetParameter("WAVE_AMPLITUDE", 0.017f);
        args.Shader.SetParameter("SURFACE_COLOR", Color.InterpolateBetween(water.Tint, Color.White, 0.56f).WithAlpha(0.8f));
    }
}
