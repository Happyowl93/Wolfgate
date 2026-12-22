using Content.Client._WG.UserInterface.Controls;
using Content.Shared._WG.Intimacy;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._WG.Intimacy;

internal sealed partial class IntimacyWindow
{
    private void ControlButton(string key, IntimacyCommand command)
    {
        var request = new IntimacyRequest(Revision, command);
        var button = new Button { Name = $"Control{command}", Text = Loc.GetString(key), MinHeight = 32 };
        button.OnPressed += _ => _send(request);
        _body.AddChild(button);
    }

    /// <summary>In a pair the old settings remain active while the proposed values are reviewed.</summary>
    private void LiveControls(IntimacyView view)
    {
        if (view.CanSwitchKnot)
            ControlButton(view.SkipKnot ? "wg-intimacy-enable-knot" : "wg-intimacy-skip-knot",
                IntimacyCommand.ToggleKnot);

        if (view.TuneOffered)
        {
            Note("wg-intimacy-tune-request");
            if (view.Action != null)
                _body.AddChild(Plate(Summary(_proto.Index<IntimacyActionPrototype>(view.Action),
                    view.ProposedPace, view.ProposedIntensity)));
            if (!view.MyTune)
                ControlButton("wg-intimacy-accept-tune", IntimacyCommand.AcceptTune);
            ControlButton("wg-intimacy-reject-tune", IntimacyCommand.RejectTune);
            return;
        }
        if (view.Action == null || _proto.Index<IntimacyActionPrototype>(view.Action).Gain == 0)
            return;

        var row = Row(6);
        var pace = new OptionButton { Name = "LivePace", HorizontalExpand = true };
        foreach (var value in Enum.GetValues<InteractionPace>())
            pace.AddItem(Loc.GetString($"wg-intimacy-pace-{value}"), (int) value);
        pace.SelectId((int) view.Pace);
        var intensity = new OptionButton { Name = "LiveIntensity", HorizontalExpand = true };
        foreach (var value in Enum.GetValues<InteractionIntensity>())
            intensity.AddItem(Loc.GetString($"wg-intimacy-intensity-{value}"), (int) value);
        intensity.SelectId((int) view.Intensity);
        var apply = new Button
        {
            Name = "LiveApply",
            Text = Loc.GetString(view.Solo ? "wg-intimacy-tune" : "wg-intimacy-offer-tune"),
            Disabled = true,
            Modulate = Mint,
        };
        pace.Disabled = intensity.Disabled = !view.CanTune;
        void Update() => apply.Disabled = !view.CanTune
            || pace.SelectedId == (int) view.Pace && intensity.SelectedId == (int) view.Intensity;
        pace.OnItemSelected += args =>
        {
            pace.SelectId(args.Id);
            Update();
        };
        intensity.OnItemSelected += args =>
        {
            intensity.SelectId(args.Id);
            Update();
        };
        apply.OnPressed += _ => _send(new IntimacyRequest(view.Revision, IntimacyCommand.Tune,
            pace: (InteractionPace) pace.SelectedId, intensity: (InteractionIntensity) intensity.SelectedId));
        row.AddChild(Field("wg-intimacy-pace", pace));
        row.AddChild(Field("wg-intimacy-intensity", intensity));
        apply.VerticalAlignment = VAlignment.Bottom;
        row.AddChild(apply);
        _body.AddChild(Plate(row));
    }

    private void Equipment(IntimacyView view)
    {
        if (!view.Equipment)
            return;
        if (view.CanUnlockPartner)
            ControlButton("wg-intimacy-partner-unlock", IntimacyCommand.UnlockPartner);
        if (view.WornBelt)
        {
            Note(view.LockedBelt ? "wg-intimacy-locked" : "wg-intimacy-unlocked");
            if (view.HoldingKey)
                ControlButton(view.LockedBelt ? "wg-intimacy-unlock" : "wg-intimacy-lock",
                    view.LockedBelt ? IntimacyCommand.Unlock : IntimacyCommand.Lock);
            if (view.LockedBelt)
                ControlButton("wg-intimacy-safety", IntimacyCommand.SafetyRelease);
        }
        Note(view.Solo ? "wg-intimacy-craft-hint" : "wg-intimacy-solo-gear");
        if (!view.Solo)
            return;
        var grid = new GridContainer { Columns = 2, HorizontalExpand = true };
        foreach (var gear in Enum.GetValues<InteractionGear>())
        {
            if (gear == InteractionGear.None)
                continue;
            var button = new WGWarnButton
            {
                Name = $"Craft{gear}",
                Text = Loc.GetString($"ent-WGInteraction{gear}"),
                Warning = Loc.GetString("wg-intimacy-craft-warning"),
                HorizontalExpand = true,
                Disabled = !view.HoldingMaterial,
                MinHeight = 32,
            };
            var request = new IntimacyRequest(view.Revision, IntimacyCommand.Craft, gear: gear);
            button.OnConfirmed += _ => _send(request);
            grid.AddChild(button);
        }
        _body.AddChild(grid);
    }
}
