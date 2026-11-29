using Content.Shared._Shitmed.Targeting;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._Shitmed.UserInterface.Systems.Targeting.Widgets;

public sealed partial class TargetingControl
{
    private Label? _wgLimb;

    /// <summary>Names the limb aimed at over the doll, or nothing when any of the zone's will do.</summary>
    public void WgShowLimb(TargetBodyPart part, byte limb)
    {
        if (_wgLimb == null)
        {
            if (limb == 0)
                return;

            _wgLimb = new Label
            {
                HorizontalAlignment = HAlignment.Center,
                VerticalAlignment = VAlignment.Top,
                MouseFilter = MouseFilterMode.Ignore,
                Margin = new Thickness(0, -18, 0, 0),
                FontColorShadowOverride = Color.Black,
            };
            TargetDoll.Parent!.AddChild(_wgLimb);
        }

        _wgLimb.Visible = limb > 0;
        if (limb > 0)
            _wgLimb.Text = Loc.GetString("wg-limb-targeting-limb", ("part", WgPartName(part)), ("limb", limb));
    }

    /// <summary>A zone's name; the groin is where the tails and segments are.</summary>
    public static string WgPartName(TargetBodyPart part)
    {
        if (part == TargetBodyPart.Groin)
            return Loc.GetString("wg-limb-targeting-tail");

        var key = part.ToString().Replace("Left", "left-").Replace("Right", "right-").ToLowerInvariant();
        return Loc.GetString($"targeting-part-{key}");
    }
}
