using Content.Client._WG.UserInterface.Controls;
using Content.Shared._WG.Genitals;
using Content.Shared._WG.Intimacy;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._WG.Intimacy;

internal sealed partial class IntimacyWindow
{
    private static readonly ConceptionRoute[] Routes =
        { ConceptionRoute.Vaginal, ConceptionRoute.Anal, ConceptionRoute.Oral };

    private GenitalSlotFlags _focus;
    private GenitalSlotFlags _partnerFocus;
    private IntimacyRequest? _destination;

    /// <summary>Local highlight only, never included in the other player's view.</summary>
    internal NetEntity? SelectedVessel => _destination?.Command == IntimacyCommand.FillVessel
        ? _destination.Vessel : null;

    private static string SiteName(GenitalSlotFlags site) => Loc.GetString($"wg-intimacy-site-{site}");
    private static string RouteName(ConceptionRoute route) => Loc.GetString(route switch
    {
        ConceptionRoute.Vaginal => "wg-intimacy-vaginal",
        ConceptionRoute.Anal => "wg-intimacy-anal",
        _ => "wg-intimacy-oral",
    });

    /// <summary>The countdown describes only this participant's fallback, independent of the picker.</summary>
    private void ShowCountdown(IntimacyView view, float remaining)
    {
        var route = view.AutomaticRoute;
        var destination = route != ConceptionRoute.None
            ? Loc.GetString("wg-intimacy-partner-route", ("route", RouteName(route)))
            : Loc.GetString(view.AutomaticPartner ? "wg-intimacy-partner-body"
                : view.DepositsFluid ? "wg-intimacy-self-body" : "wg-intimacy-self-only");
        _climaxTimer.Text = Loc.GetString((view.Routes & route) != 0
            ? "wg-intimacy-countdown-pregnancy" : "wg-intimacy-countdown",
            ("seconds", (int) Math.Ceiling(remaining)), ("destination", destination));
        _climaxTimer.ToolTip = Loc.GetString("wg-intimacy-countdown-hint");
    }

    /// <summary>One selector per participant, even for solo mutual contact.</summary>
    private GenitalSlotFlags FocusPicker(BoxContainer card, GenitalSlotFlags options, bool partner)
    {
        if (options != (GenitalSlotFlags.Penis | GenitalSlotFlags.Vagina))
            return options;

        var row = Row(8);
        row.AddChild(new Label { Text = Loc.GetString(partner ? "wg-intimacy-other-site" : "wg-intimacy-my-site") });
        var picker = new OptionButton { Name = partner ? "PartnerFocus" : "MyFocus", HorizontalExpand = true };
        picker.AddItem(SiteName(GenitalSlotFlags.Penis), (int) GenitalSlotFlags.Penis);
        picker.AddItem(SiteName(GenitalSlotFlags.Vagina), (int) GenitalSlotFlags.Vagina);
        var selected = partner ? _partnerFocus : _focus;
        if (selected == GenitalSlotFlags.None)
            selected = GenitalSlotFlags.Penis;
        picker.SelectId((int) selected);
        picker.OnItemSelected += args =>
        {
            if (partner)
                _partnerFocus = (GenitalSlotFlags) args.Id;
            else
                _focus = (GenitalSlotFlags) args.Id;
            RefreshPreview();
        };
        row.AddChild(picker);
        card.AddChild(row);
        return selected;
    }

    /// <summary>Rebuild the confirmation for each selection so an armed button cannot change targets.</summary>
    private void Destinations(IntimacyView view)
    {
        var card = Column(6);
        var row = Row(8);
        row.AddChild(new Label { Text = Loc.GetString("wg-intimacy-destination"), VerticalAlignment = VAlignment.Center });
        var picker = new OptionButton { Name = "ClimaxDestination", HorizontalExpand = true };
        var confirm = Column(4);
        var choices = new List<(IntimacyRequest Request, string Label, string Warning)>();
        void Add(string name, IntimacyCommand command, string label, string warning,
            ConceptionRoute route = ConceptionRoute.None, NetEntity vessel = default)
        {
            picker.AddItem(name, choices.Count);
            choices.Add((new IntimacyRequest(view.Revision, command, route: route, vessel: vessel), label, warning));
        }

        Add(Loc.GetString(view.DepositsFluid ? "wg-intimacy-self-body" : "wg-intimacy-self-only"),
            IntimacyCommand.Climax, "wg-intimacy-climax", "wg-intimacy-climax-warning");
        if (view.CanSelfFace)
            Add(Loc.GetString("wg-intimacy-self-face"), IntimacyCommand.SelfFace,
                "wg-intimacy-climax", "wg-intimacy-climax-warning");
        if (view.FloorUnits > 0)
            Add(Loc.GetString("wg-intimacy-floor", ("units", view.FloorUnits)), IntimacyCommand.FinishOnFloor,
                "wg-intimacy-climax", "wg-intimacy-spill-warning");
        if (view.CanRequestExternal)
            Add(Loc.GetString("wg-intimacy-partner-body"), IntimacyCommand.RequestExternal,
                "wg-intimacy-external", "wg-intimacy-request-warning-contact");
        if (view.CanRequestFace)
            Add(Loc.GetString("wg-intimacy-partner-face"), IntimacyCommand.RequestFace,
                "wg-intimacy-external", "wg-intimacy-request-warning-contact");
        foreach (var route in Routes)
        {
            if ((view.Routes & route) != 0)
                Add(Loc.GetString("wg-intimacy-conceive-route", ("route", RouteName(route))),
                    IntimacyCommand.RequestPregnancy, "wg-intimacy-request", "wg-intimacy-request-warning", route);
            if ((view.FinishRoutes & route) != 0)
                Add(Loc.GetString("wg-intimacy-partner-route", ("route", RouteName(route))),
                    IntimacyCommand.RequestInternal, "wg-intimacy-internal", "wg-intimacy-request-warning-contact", route);
        }

        foreach (var vessel in view.Vessels)
            Add(Loc.GetString("wg-intimacy-vessel", ("name", vessel.Name), ("units", vessel.Units)),
                IntimacyCommand.FillVessel, "wg-intimacy-fill", "wg-intimacy-fill-warning", vessel: vessel.Id);

        void Select(int index)
        {
            picker.SelectId(index);
            confirm.RemoveAllChildren();
            var choice = choices[index];
            _destination = choice.Request;
            var button = new WGWarnButton
            {
                Name = "ConfirmDestination",
                Text = Loc.GetString(choice.Label),
                Warning = Loc.GetString(choice.Warning),
                HorizontalExpand = true,
                MinHeight = 34,
            };
            button.OnConfirmed += _ => _send(choice.Request);
            confirm.AddChild(button);
        }

        picker.OnItemSelected += args => Select(args.Id);
        var selected = choices.FindIndex(c => c.Request.Command == _destination?.Command
            && c.Request.Route == _destination.Route && c.Request.Vessel == _destination.Vessel);
        Select(Math.Max(0, selected));
        row.AddChild(picker);
        card.AddChild(row);
        card.AddChild(confirm);
        _body.AddChild(Plate(card));
    }
}
