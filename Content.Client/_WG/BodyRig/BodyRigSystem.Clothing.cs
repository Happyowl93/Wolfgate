using System.Numerics;
using Content.Client._WG.NeckSuits;
using Content.Shared._WG.BodyRig;
using Content.Shared.Clothing;
using Content.Shared.DisplacementMap;
using Content.Shared.Hands;
using Content.Shared.Hands.Components;
using Content.Shared.Inventory;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.GameObjects;

namespace Content.Client._WG.BodyRig;

// Clothing on a custom body. Jumpsuits, outer clothing, gloves and shoes are refitted with the body's baked maps,
// at twice the size on a 64 canvas so they reach all of it; everything else, and anything not drawn for the 32x32
// frame, is placed at the slot's anchor. Held items sit at their hand's anchor.
public sealed partial class BodyRigSystem
{
    [Dependency] private WGNeckSuitVisualsSystem _neckSuit = default!;
    [Dependency] private InventorySystem _inventory = default!;

    private void InitializeClothing()
    {
        SubscribeLocalEvent<EquipmentVisualsUpdatedEvent>(OnEquipmentVisuals);
        SubscribeLocalEvent<HeldVisualsUpdatedEvent>(OnHeldVisuals);
    }

    /// <summary>The displacement map a slot uses on this wearer, given the one it would use otherwise.</summary>
    public DisplacementData? GetDisplacement(EntityUid wearer, EntityUid item, string slot, DisplacementData? current)
    {
        if (!_worn.TryGetValue(wearer, out var worn))
            return current;

        var warped = BodyRigRules.WarpedIndex(_neckSuit.GetVisualSlot(item, slot));
        if (warped < 0)
            return null;

        return new DisplacementData
        {
            SizeMaps = new Dictionary<int, PrototypeLayerData>
            {
                [BodyRigRules.FrameSize] = new()
                {
                    RsiPath = BodyRigResources.PathFor(PlaceholderMaps).ToString(),
                    State = BodyRigRules.WarpedSlots[warped],
                },
            },
        };
    }

    private void OnEquipmentVisuals(EquipmentVisualsUpdatedEvent ev)
    {
        if (!_worn.TryGetValue(ev.Equipee, out var worn)
            || !TryComp<SpriteComponent>(ev.Equipee, out var spriteComp)
            || !_inventory.TryGetSlotEntity(ev.Equipee, ev.Slot, out var item))
            return;

        var sprite = new Entity<SpriteComponent?>(ev.Equipee, spriteComp);
        var rig = worn.Variant.Rig;
        var visualSlot = _neckSuit.GetVisualSlot(item.Value, ev.Slot);
        var warpedIndex = BodyRigRules.WarpedIndex(visualSlot);
        var warped = warpedIndex >= 0;
        var anchor = BodyRigRules.AnchorFor(visualSlot) is { } slotAnchor ? rig.GetAnchor(slotAnchor) : null;
        foreach (var key in ev.RevealedLayers)
        {
            if (key.EndsWith("-displacement")
                || !_sprite.LayerMapTryGet(sprite, key, out var index, false)
                || spriteComp[index] is not SpriteComponent.Layer layer)
            {
                continue;
            }

            worn.Anchored.Remove(key);
            worn.Hidden.Remove(key);
            var frameSized = layer.ActualRsi is not { } rsi || rsi.Size.X == BodyRigRules.FrameSize && rsi.Size.Y == BodyRigRules.FrameSize;
            if (warped && frameSized)
            {
                var scale = worn.Variant.Baked.Scale;
                if (scale != 1)
                    _sprite.LayerSetScale(sprite, index, layer.Scale * scale);

                _sprite.LayerSetOffset(sprite, index, layer.Offset + BodyOffset(rig));

                // The layer was added with the stand-in map; this body's own replaces it.
                if (_sprite.LayerMapTryGet(sprite, $"{key}-displacement", out var mapIndex, false))
                    _sprite.LayerSetRsi(sprite, mapIndex, worn.Variant.Maps, BodyRigRules.WarpedSlots[warpedIndex]);

                continue;
            }

            // A map drawn for the 32x32 frame would tear a larger sprite apart.
            if (warped && _sprite.LayerMapTryGet(sprite, $"{key}-displacement", out _, false))
            {
                _sprite.RemoveLayer(sprite, $"{key}-displacement", false);
                spriteComp.LayerSetShader(index, (ShaderInstance?) null);
            }

            if (anchor != null)
                Anchor(sprite, worn, key, anchor);
        }
    }

    private void OnHeldVisuals(HeldVisualsUpdatedEvent ev)
    {
        if (!_worn.TryGetValue(ev.User, out var worn) || !TryComp<SpriteComponent>(ev.User, out var spriteComp))
            return;

        var sprite = new Entity<SpriteComponent?>(ev.User, spriteComp);
        foreach (var key in ev.RevealedLayers)
        {
            if (key.EndsWith("-displacement"))
                continue;

            var side = key.Contains("left") ? BodyRigSide.Left
                : key.Contains("right") ? BodyRigSide.Right
                : BodyRigSide.Middle;

            if (HandAnchor(worn.Variant.Rig, side) is { } anchor)
                Anchor(sprite, worn, key, anchor);
        }
    }

    /// <summary>The anchor of the first holding part on a side that has one.</summary>
    private static BodyRigAnchor? HandAnchor(BodyRigData rig, BodyRigSide side)
    {
        for (var i = 0; i < rig.Parts.Count; i++)
        {
            if (BodyRigRules.Can(rig.Parts[i], BodyRigAbility.Holds) && rig.Parts[i].Side == side
                && rig.GetAnchor(BodyRigAnchorSlot.Hand, i) is { } anchor)
                return anchor;
        }

        return null;
    }
}
