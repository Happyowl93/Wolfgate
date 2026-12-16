using Content.Shared._WG.Liquids;
using Content.Shared.Damage.Components;
using Content.Shared.Input;
using Content.Shared.Maps;
using Content.Shared.Movement.Components;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input.Binding;

namespace Content.Client._WG.Liquids;

/// <summary>Show the local swimmer a clickable direction, actual binding and remaining stamina.</summary>
public sealed partial class WGSwimmingHudSystem : EntitySystem
{
    [Dependency] private IInputManager _input = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IUserInterfaceManager _ui = default!;
    [Dependency] private WGLiquidSystem _liquids = default!;
    [Dependency] private TurfSystem _turf = default!;

    private Button _button = default!;
    private bool _ascending;
    private float _refresh;

    public override void Initialize()
    {
        base.Initialize();
        _button = new Button
        {
            Visible = false,
            HorizontalAlignment = Control.HAlignment.Center,
            VerticalAlignment = Control.VAlignment.Top,
        };
        _button.OnPressed += _ => Swim(_ascending);
        _ui.PopupRoot.AddChild(_button);
        LayoutContainer.SetAnchorLeft(_button, 0.30f);
        LayoutContainer.SetAnchorRight(_button, 0.30f);
        LayoutContainer.SetGrowHorizontal(_button, LayoutContainer.GrowDirection.Both);
        LayoutContainer.SetMarginTop(_button, 76);
        CommandBinds.Builder
            .Bind(ContentKeyFunctions.ShuttleAscend, InputCmdHandler.FromDelegate(_ => Swim(true), handle: false))
            .Bind(ContentKeyFunctions.ShuttleDescend, InputCmdHandler.FromDelegate(_ => Swim(false), handle: false))
            .Register<WGSwimmingHudSystem>();
    }

    public override void Shutdown()
    {
        CommandBinds.Unregister<WGSwimmingHudSystem>();
        _button.Orphan();
        base.Shutdown();
    }

    private void Swim(bool ascending)
    {
        if (_button.Visible && _ascending == ascending)
            RaiseNetworkEvent(new WGSwimRequest { Ascending = ascending });
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);
        _refresh -= frameTime;
        if (_refresh > 0)
            return;
        _refresh = 0.15f;
        if (_player.LocalEntity is not { } uid || !HasComp<InputMoverComponent>(uid) ||
            !TryComp(uid, out TransformComponent? xform) || xform.GridUid is not { } grid ||
            xform.ParentUid != grid || !HasComp<WGSwimBelowComponent>(grid) &&
            (!HasComp<WGSwimSurfaceComponent>(grid) || _liquids.Contact(uid).Depth < WGSwimming.MinimumDepth))
        {
            _button.Visible = false;
            return;
        }

        _ascending = HasComp<WGSwimBelowComponent>(grid);
        var key = _input.GetKeyFunctionButtonString(_ascending ? ContentKeyFunctions.ShuttleAscend : ContentKeyFunctions.ShuttleDescend);
        var direction = Loc.GetString(_ascending ? "wg-liquids-surface-verb" : "wg-liquids-dive");
        var text = string.IsNullOrEmpty(key) ? direction : Loc.GetString("wg-liquids-key", ("action", direction), ("key", key));
        if (_ascending && _turf.TryGetTileRef(xform.Coordinates, out var tile))
        {
            var depth = _turf.GetContentTileDefinition(tile.Value).WGBedDepth;
            if (depth > 0f)
                text = Loc.GetString("wg-liquids-below", ("action", text), ("depth", depth));
        }
        else if (TryComp<StaminaComponent>(uid, out var stamina))
        {
            var left = WGSwimming.Reserve(stamina);
            text = Loc.GetString(left > 0f ? "wg-liquids-treading" : "wg-liquids-exhausted",
                ("action", text), ("percent", (int) MathF.Ceiling(100f * left / Math.Max(1f, stamina.CritThreshold))));
        }

        _button.Text = text;
        _button.Visible = true;
    }
}
