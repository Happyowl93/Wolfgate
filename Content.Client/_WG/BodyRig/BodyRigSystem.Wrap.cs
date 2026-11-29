using Content.Shared._WG.BodyRig;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Graphics.RSI;

namespace Content.Client._WG.BodyRig;

// Garments wrapped around parts that are no limb, such as a barrel. The cloth is taken from a garment's legs, so one
// that has too little there (a coat, a skirt, a vest) ends where the part begins.
public sealed partial class BodyRigSystem
{
    private static readonly int[] Legs = { (int) BodyRigWear.RLeg - 1, (int) BodyRigWear.LLeg - 1 };

    private static readonly RsiDirection[] Directions = { RsiDirection.South, RsiDirection.North, RsiDirection.East, RsiDirection.West };

    /// <summary>Whether a worn state covers enough of the legs to wrap around parts, by RSI and state.</summary>
    private readonly Dictionary<(RSI, RSI.StateId), bool> _wrapping = new();

    /// <summary>The map a worn item is drawn with: whether it wraps is the same for all of its layers.</summary>
    private string MapState(BodyRigVariant variant, int slot, SpriteComponent sprite, IEnumerable<string> layers)
    {
        if (variant.Baked.ShortMaps[slot] == null)
            return BodyRigRules.WarpedSlots[slot];

        foreach (var key in layers)
        {
            if (!key.EndsWith(DisplacementSuffix)
                && _sprite.LayerMapTryGet((sprite.Owner, sprite), key, out var index, false)
                && sprite[index] is SpriteComponent.Layer { ActualRsi: { } rsi } layer
                && CoversLegs(rsi, layer.State))
            {
                return BodyRigRules.WarpedSlots[slot];
            }
        }

        return BodyRigVariant.ShortState(slot);
    }

    private bool CoversLegs(RSI rsi, RSI.StateId state)
    {
        if (_wrapping.TryGetValue((rsi, state), out var known))
            return known;

        return _wrapping[(rsi, state)] = LegCover(rsi, state) >= BodyRigRules.WrapCover;
    }

    /// <summary>The share of a human's legs, as they show from all sides, that a worn state covers.</summary>
    private float LegCover(RSI rsi, RSI.StateId id)
    {
        const int size = BodyRigRules.FrameSize;
        if (GetHuman() is not { } human || rsi.Size != new Vector2i(size, size) || !rsi.TryGetState(id, out var state))
            return 0;

        int covered = 0, total = 0;
        for (var f = 0; f < BodyRigRules.Facings; f++)
        {
            var direction = state.RsiDirections == RsiDirectionType.Dir1 ? RsiDirection.South : Directions[f];
            for (var i = 0; i < size * size; i++)
            {
                if (Array.IndexOf(Legs, human.Shown[f][i]) < 0)
                    continue;

                total++;
                if (_clickMaps.IsOpaque(rsi, id, direction, 0, new Vector2i(i % size, i / size)))
                    covered++;
            }
        }

        return (float) covered / total;
    }
}
