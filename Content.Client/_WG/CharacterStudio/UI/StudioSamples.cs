using System.Numerics;
using Content.Client.Clickable;
using Content.Shared._WG.BodyRig;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Shared.Graphics.RSI;
using Robust.Shared.Utility;

namespace Content.Client._WG.CharacterStudio.UI;

/// <summary>An everyday item for each anchor, drawn where the anchor puts it while anchors are being placed.</summary>
public sealed class StudioSamples
{
    private static readonly Dictionary<BodyRigAnchorSlot, (string Rsi, string State)> Items = new()
    {
        [BodyRigAnchorSlot.Hair] = ("Mobs/Customization/human_hair.rsi", "a"),
        [BodyRigAnchorSlot.Head] = ("Clothing/Head/Hats/beret.rsi", "equipped-HELMET"),
        [BodyRigAnchorSlot.Eyes] = ("Clothing/Eyes/Glasses/glasses.rsi", "equipped-EYES"),
        [BodyRigAnchorSlot.Mask] = ("Clothing/Mask/gas.rsi", "equipped-MASK"),
        [BodyRigAnchorSlot.Ears] = ("Clothing/Ears/Headsets/base.rsi", "equipped-EARS"),
        [BodyRigAnchorSlot.Neck] = ("Clothing/Neck/Scarfs/red.rsi", "equipped-NECK"),
        [BodyRigAnchorSlot.Back] = ("Clothing/Back/Backpacks/backpack.rsi", "equipped-BACKPACK"),
        [BodyRigAnchorSlot.Belt] = ("Clothing/Belt/utility.rsi", "equipped-BELT"),
        [BodyRigAnchorSlot.Id] = ("Objects/Devices/pda.rsi", "equipped-IDCARD"),
        [BodyRigAnchorSlot.SuitStorage] = ("Objects/Tanks/emergency.rsi", "equipped-SUITSTORAGE"),
    };

    private const string Held = "Objects/Tools/crowbar.rsi";

    private readonly IResourceCache _res = IoCManager.Resolve<IResourceCache>();
    private readonly IClickMapManager _clickMap = IoCManager.Resolve<IClickMapManager>();
    private readonly Dictionary<(BodyRigAnchorSlot, bool, int), Vector2> _middles = new();

    /// <summary>The item's sprite in a facing and where its middle is in the human frame.</summary>
    /// <param name="side">The side of the holding part, for a held item.</param>
    public (Texture? Texture, Vector2 Middle) Get(BodyRigAnchorSlot slot, BodyRigSide side, int facing)
    {
        var left = side == BodyRigSide.Left;
        var (path, name) = slot == BodyRigAnchorSlot.Hand ? (Held, left ? "inhand-left" : "inhand-right") : Items[slot];
        var centre = new Vector2(BodyRigRules.FrameSize, BodyRigRules.FrameSize) / 2;
        if (!_res.TryGetResource<RSIResource>(new ResPath($"/Textures/{path}"), out var resource)
            || !resource.RSI.TryGetState(name, out var state))
        {
            return (null, centre);
        }

        var direction = state.RsiDirections == RsiDirectionType.Dir1 ? RsiDirection.South : (RsiDirection) facing;
        if (!_middles.TryGetValue((slot, left, facing), out var middle))
            _middles[(slot, left, facing)] = middle = Middle(resource.RSI, name, direction) ?? centre;

        return (state.GetFrame(direction, 0), middle);
    }

    private Vector2? Middle(RSI rsi, string state, RsiDirection direction)
    {
        var sum = Vector2.Zero;
        var count = 0;
        for (var y = 0; y < rsi.Size.Y; y++)
        {
            for (var x = 0; x < rsi.Size.X; x++)
            {
                if (!_clickMap.IsOpaque(rsi, state, direction, 0, new Vector2i(x, y)))
                    continue;

                sum += new Vector2(x + 0.5f, y + 0.5f);
                count++;
            }
        }

        return count == 0 ? null : sum / count;
    }
}
