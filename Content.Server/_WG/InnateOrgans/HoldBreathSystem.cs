using Content.Server.Body.Systems;
using Content.Shared._WG.InnateOrgans;
using Content.Shared.Actions;
using Content.Shared.Popups;

namespace Content.Server._WG.InnateOrgans;

/// <summary>The action to hold one's breath. RespiratorSystem.HoldBreath.cs does the holding.</summary>
public sealed partial class HoldBreathSystem : EntitySystem
{
    [Dependency] private RespiratorSystem _respirator = default!;
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private SharedPopupSystem _popup = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<WGBreathHoldComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<WGBreathHoldComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<WGBreathHoldComponent, WGHoldBreathActionEvent>(OnAction);
    }

    private void OnMapInit(Entity<WGBreathHoldComponent> ent, ref MapInitEvent args)
    {
        _actions.AddAction(ent, ref ent.Comp.ActionEntity, ent.Comp.Action);
    }

    private void OnShutdown(Entity<WGBreathHoldComponent> ent, ref ComponentShutdown args)
    {
        _actions.RemoveAction(ent, ent.Comp.ActionEntity);
    }

    private void OnAction(Entity<WGBreathHoldComponent> ent, ref WGHoldBreathActionEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;
        if (ent.Comp.Holding)
            Set(ent, false, "wg-hold-breath-stop");
        else if (_respirator.WgCanHoldBreath(ent))
            Set(ent, true, "wg-hold-breath-start");
        else
            _popup.PopupEntity(Loc.GetString("wg-hold-breath-cant"), ent, ent);
    }

    /// <summary>Has a body that can't hold its breath any longer breathe again.</summary>
    public void GiveOut(Entity<WGBreathHoldComponent> ent)
    {
        Set(ent, false, "wg-hold-breath-gave-out");
    }

    private void Set(Entity<WGBreathHoldComponent> ent, bool holding, string notice)
    {
        ent.Comp.Holding = holding;
        _actions.SetToggled(ent.Comp.ActionEntity, holding);
        _popup.PopupEntity(Loc.GetString(notice), ent, ent);
    }
}
