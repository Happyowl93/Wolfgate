using System.Linq;
using Content.Shared._WG.Intimacy;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._WG.Intimacy;

internal sealed partial class IntimacyWindow
{
    private bool _changing;
    private readonly Queue<string> _history = new();

    private static string PoseLabel(PairPose pose) => Loc.GetString($"wg-intimacy-pair-{pose}");

    /// <summary>Keep release accessible in the catalogue, while paused and during action changes.</summary>
    private void HoldControls(IntimacyView view)
    {
        _holds.RemoveAllChildren();
        _holds.Visible = view.Hold != PartnerHold.None || view.Holds.Length > 0;
        if (!_holds.Visible)
            return;

        var role = view.StartedHold ? "lead" : "follow";
        _holds.AddChild(new Label
        {
            Name = "HoldStatus",
            Text = Loc.GetString(view.Hold == PartnerHold.None
                ? "wg-intimacy-hold-options" : $"wg-intimacy-hold-{role}-{view.Hold}"),
            HorizontalExpand = true,
            Modulate = Mint,
        });
        foreach (var hold in view.Holds)
        {
            var button = new Button
            {
                Name = $"Hold{hold}",
                Text = Loc.GetString($"wg-intimacy-hold-action-{hold}"),
                ToolTip = Loc.GetString("wg-intimacy-hold-hint"),
            };
            button.OnPressed += _ => _send(new IntimacyRequest(Revision, IntimacyCommand.SetHold, hold: hold));
            _holds.AddChild(button);
        }

        if (view.Hold == PartnerHold.None)
            return;
        var release = new Button
        {
            Name = "ReleaseHold",
            Text = Loc.GetString("wg-intimacy-hold-release"),
            ToolTip = Loc.GetString("wg-intimacy-hold-release-hint"),
            Modulate = Rose,
        };
        release.OnPressed += _ => _send(new IntimacyRequest(Revision, IntimacyCommand.ReleaseHold));
        _holds.AddChild(release);
    }

    private void SwitchBrowser(bool open)
    {
        _changing = open;
        _selected = null;
        _page = Page.Actions;
        _filters.Visible = open;
        _destination = null;
        if (open)
        {
            ClearFilters();
            Browse(true);
            return;
        }
        _scroll.SetScrollValue(System.Numerics.Vector2.Zero);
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
                : view.Notice.StartsWith("wg-intimacy-hold-start-", StringComparison.Ordinal)
                    ? Loc.GetString($"{view.Notice}-{(view.StartedHold ? "lead" : "follow")}", ("partner", view.Partner))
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
        var entries = Column(6);
        var title = Heading();
        title.Text = Loc.GetString("wg-intimacy-session-history");
        entries.AddChild(title);
        var latest = true;
        foreach (var line in _history.Reverse())
        {
            var entry = new RichTextLabel { Modulate = latest ? Mint : Muted };
            entry.SetMessage(line);
            latest = false;
            entries.AddChild(entry);
        }
        entries.Name = "SessionHistory";
        _preview.AddChild(Plate(entries));
    }

    private void PauseControl(IntimacyView view)
    {
        if (!view.Continuity)
            return;
        var command = view.MyPause ? IntimacyCommand.Resume : IntimacyCommand.Pause;
        var button = new Button
        {
            Name = $"Control{command}",
            Text = Loc.GetString(view.MyPause ? "wg-intimacy-resume" : "wg-intimacy-pause"),
            MinHeight = 34, Modulate = view.MyPause ? Mint : Color.White,
        };
        button.OnPressed += _ => _send(new IntimacyRequest(view.Revision, command));
        _footer.AddChild(button);
    }

    private void SessionControls(IntimacyView view)
    {
        if (view.Paused)
        {
            Note(view.MyPause ? "wg-intimacy-my-pause" : "wg-intimacy-other-pause");
            return;
        }
        if (view.Stance != PairPose.Free || view.Embrace)
            Note(view.Embrace ? "wg-intimacy-held-position" : "wg-intimacy-position-now", ("pose", PoseLabel(view.Stance)));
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
            row.AddChild(Field("wg-intimacy-pose", menu));
            hold.VerticalAlignment = VAlignment.Bottom;
            offer.VerticalAlignment = VAlignment.Bottom;
            row.AddChild(hold);
            row.AddChild(offer);
            _body.AddChild(row);
        }
        if (view.Choices.Length == 0 || !view.Continuity)
            return;
        var change = new Button { Name = "SwitchAction", Text = Loc.GetString("wg-intimacy-change-action") };
        change.OnPressed += _ => SwitchBrowser(true);
        _footer.AddChild(change);
    }
}
