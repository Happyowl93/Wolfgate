using System.Numerics;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Utility;

namespace Content.Client._Mono.Water;

public sealed partial class WaterOverlay
{
    private static readonly ResPath Flora = new("/Textures/_WG/DecorImport/Objects/Decoration/Flora/flora_water_plants.rsi");
    private readonly List<(Box2 Bounds, Texture Sprite, Color Tint)> _wgFlora = new();
    private Texture? _wgCoral;
    private Texture? _wgGrass;
    private Texture? _wgKelp;

    /// <summary>Use the same patch and plant on both sides of the waterline.</summary>
    private void WgCollectFlora(TileRef tile)
    {
        if (_wgDepth == 0f)
            return;

        var at = tile.GridIndices;
        var seed = unchecked((uint) (at.X * 73856093 ^ at.Y * 19349663));
        seed = unchecked((seed ^ (seed >> 16)) * 0x7feb352du);
        seed ^= seed >> 15;
        if ((seed & 7) > 1)
            return;

        var def = _wgTiles.GetContentTileDefinition(tile);
        var bed = def.WGSeabedTile?.Id ?? def.ID;
        if (bed != "WGReefBed" && (bed != "WGChannelBed" || (seed & 56) != 0))
            return;

        var sprites = _entManager.System<SpriteSystem>();
        var coral = bed == "WGReefBed" && (seed & 64) != 0;
        var sprite = coral
            ? _wgCoral ??= sprites.Frame0(new SpriteSpecifier.Rsi(Flora, "coral"))
            : (seed & 128) == 0
                ? _wgGrass ??= sprites.Frame0(new SpriteSpecifier.Rsi(Flora, "seaweed1"))
                : _wgKelp ??= sprites.Frame0(new SpriteSpecifier.Rsi(Flora, "longseaweed"));
        var jitter = new Vector2((seed >> 12) & 7, (seed >> 16) & 7) / 32f;
        var centre = (Vector2) at + new Vector2(0.39f) + jitter;
        var size = 0.59f + ((seed >> 8) & 7) * 0.05f;
        var opacity = _wgDepth < 0f ? 0.89f : bed == "WGReefBed" ? 0.56f : 0.24f;
        var tint = coral ? new Color(1f, 0.84f, 0.72f, opacity) : new Color(0.44f, 0.92f, 0.95f, opacity);
        _wgFlora.Add((Box2.CenteredAround(centre, new Vector2(size)), sprite, tint));
    }

    /// <summary>Reuse the water pass's visible tiles and grid transform.</summary>
    private void WgDrawFlora(in OverlayDrawArgs args)
    {
        if (_wgFlora.Count == 0)
            return;

        var upright = -(args.Viewport.Eye?.Rotation ?? Angle.Zero) - _xformSystem.GetWorldRotation(Grid.Owner);
        foreach (var plant in _wgFlora)
        {
            var bounds = new Box2Rotated(plant.Bounds, upright, plant.Bounds.Center);
            args.WorldHandle.DrawTextureRect(plant.Sprite, bounds, plant.Tint);
        }
        _wgFlora.Clear();
    }
}
