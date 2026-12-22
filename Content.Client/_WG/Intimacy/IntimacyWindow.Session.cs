using Content.Shared._WG.Intimacy;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._WG.Intimacy;

internal sealed partial class IntimacyWindow
{
    private bool _changing;
    private readonly Queue<string> _history = new();

    private static string PoseLabel(PairPose pose) => Loc.GetString($"wg-intimacy-pair-{pose}");

    private void SwitchBrowser(IntimacyView view, bool open)
    {
        _changing = open;
        _selected = null;
        _page = Page.Actions;
        _filters.Visible = open;
        _destination = null;
        if (open)
        {
            Browse(true);
            return;
        }
        RenderSession(_view!);
    }

    private void UpdateHistory(IntimacyView view)
    {
        if (view.Notice == null && view.PartnerEmote == null)
            return;
        var line = view.Notice == null ? string.Empty
            : view.Action != null && view.Notice.StartsWith("wg-intimacy-start-", StringComparison.Ordinal)
                ? Loc.GetString(view.Notice, ("action", Loc.GetString(_proto.Index<IntimacyActionPrototype>(view.Action).Name)),
                    ("partner", view.Partner))
                : Loc.GetString(view.Notice);
        if (view.PartnerEmote != null)
            line = (line + " " + Loc.GetString(view.PartnerEmote, ("partner", view.Partner))).Trim();
        _notice.Visible = true;
        _notice.SetMessage(line);
        if (!view.Continuity)
            return;
        _history.Enqueue(line);
        if (_history.Count > 16)
            _history.Dequeue();
    }

    private void History()
    {
        if (_history.Count == 0 || _page != Page.Recent)
            return;
        var text = new RichTextLabel { Modulate = Muted, Name = "SessionHistory" };
        text.SetMessage(string.Join("\n", _history));
        _body.AddChild(Plate(text));
    }

    private void SessionControls(IntimacyView view)
    {
        if (view.Continuity)
        {
            ControlButton(view.MyPause ? "wg-intimacy-resume" : "wg-intimacy-pause",
                view.MyPause ? IntimacyCommand.Resume : IntimacyCommand.Pause);
            if (view.Paused)
            {
                Note(view.MyPause ? "wg-intimacy-my-pause" : "wg-intimacy-other-pause");
                return;
            }
        }
        if (view.Stance != PairPose.Free || view.Embrace)
            Note(view.Embrace ? "wg-intimacy-held-position" : "wg-intimacy-position-now", ("pose", PoseLabel(view.Stance)));
        if (view.ProposedStance is { } offered)
        {
            Note(view.ProposedEmbrace ? "wg-intimacy-offer-held" : "wg-intimacy-offer-position", ("pose", PoseLabel(offered)));
            if (!view.MyPose)
                ControlButton("wg-intimacy-agree-position", IntimacyCommand.AgreePose);
            ControlButton("wg-intimacy-reject-position", IntimacyCommand.RejectPose);
            return;
        }
        if (view.Stances.Length > 0)
        {
            var row = Row(6);
            var menu = new OptionButton { Name = "PairPosition", HorizontalExpand = true };
            foreach (var value in view.Stances)
                menu.AddItem(PoseLabel(value), (int) value);
            menu.SelectId((int) view.Stance);
            var hold = new CheckBox { Text = Loc.GetString("wg-intimacy-hold"), Pressed = view.Embrace };
            var offer = new Button { Text = Loc.GetString("wg-intimacy-offer-pose"), Name = "OfferPose" };
            void Refresh()
            {
                var pose = (PairPose) menu.SelectedId;
                hold.Disabled = !view.AllowEmbrace || pose is PairPose.Kneeling or PairPose.AllFours
                    or PairPose.Leaning or PairPose.Embrace;
                if (hold.Disabled)
                    hold.Pressed = pose == PairPose.Embrace;
                offer.Disabled = pose == view.Stance && hold.Pressed == view.Embrace;
            }
            menu.OnItemSelected += args =>
            {
                menu.SelectId(args.Id);
                Refresh();
            };
            hold.OnPressed += _ => Refresh();
            offer.OnPressed += _ => _send(new IntimacyRequest(view.Revision, IntimacyCommand.Arrange,
                stance: (PairPose) menu.SelectedId, embrace: hold.Pressed));
            Refresh();
            row.AddChild(menu);
            row.AddChild(hold);
            row.AddChild(offer);
            _body.AddChild(row);
        }
        if (view.Choices.Length == 0 || !view.Continuity)
            return;
        var change = new Button { Name = "SwitchAction", Text = Loc.GetString("wg-intimacy-change-action") };
        change.OnPressed += _ => SwitchBrowser(view, true);
        _body.AddChild(change);
    }
}
