using System.Linq;
using Content.Client.UserInterface.Systems.Chat;
using Content.Shared.Chat;
using Robust.Client.UserInterface;
using Robust.Shared.Utility;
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
                ToolTip = Describe(view, $"wg-intimacy-pose-{hold}") + "\n" + Loc.GetString("wg-intimacy-hold-hint"),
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
            ToolTip = Describe(view, $"wg-intimacy-release-{view.Hold}", !view.StartedHold)
                + "\n" + Loc.GetString("wg-intimacy-hold-release-hint"),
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

    private static readonly Color Lilac = Color.FromHex("#D4A6FF");

    /// <summary>Use the viewer's names for both the preview and the confirmed interaction.</summary>
    private static string Describe(IntimacyView view, string key, bool partnerLeads = false)
    {
        var actor = partnerLeads ? view.Partner : view.Viewer;
        var target = partnerLeads ? view.Viewer : view.Partner;
        return Describe(key, actor, target, view.Solo);
    }

    private static string Describe(string key, string actor, string target, bool solo) =>
        Loc.GetString(key, ("actor", actor),
            ("target", solo ? Loc.GetString("wg-intimacy-self-target") : target),
            ("whose", solo ? Loc.GetString("wg-intimacy-own") : Loc.GetString("wg-intimacy-possessive", ("name", target))));

    /// <summary>Only server-confirmed transitions have a notice. Periodic views never repeat the line.</summary>
    private string? Narrative(IntimacyView view)
    {
        if (view.Notice is not { } key)
            return null;
        if (key.StartsWith("wg-intimacy-pose-", StringComparison.Ordinal))
            return Describe(view, key, !view.StartedHold);
        if (key.StartsWith("wg-intimacy-describe-", StringComparison.Ordinal)
            || key.StartsWith("wg-intimacy-stance-", StringComparison.Ordinal)
            || key.StartsWith("wg-intimacy-move-", StringComparison.Ordinal))
            return Describe(view, key, view.NoticeFromPartner);
        if (key is "wg-intimacy-hold-released" or "wg-intimacy-hold-lost" or "wg-intimacy-stopped"
            && _view is { Hold: not PartnerHold.None } old && view.Hold == PartnerHold.None)
            return Describe(view, $"wg-intimacy-release-{old.Hold}", !old.StartedHold);
        return null;
    }

    /// <summary>Chat scales these sizes with the reader's settings. Names and descriptions stay plain text.</summary>
    private static string IntensityMarkup(string text, InteractionIntensity intensity)
    {
        var escaped = FormattedMessage.EscapeText(text);
        return intensity switch
        {
            InteractionIntensity.Gentle => $"[font size=10]{escaped}[/font]",
            InteractionIntensity.Strong => $"[font size=14][bold]{escaped}[/bold][/font]",
            _ => escaped,
        };
    }

    /// <summary>Observers only receive a line and never open the interaction window.</summary>
    internal static void NearbyLine(IUserInterfaceManager ui, NearbyInteractionLine line) =>
        ChatLine(ui, Describe(line.Key, line.Actor, line.Target, line.Solo), "wg-intimacy-chat-nearby", line.Intensity);

    private static void ChatLine(IUserInterfaceManager ui, string text, string labelKey, InteractionIntensity intensity)
    {
        var label = Loc.GetString(labelKey);
        var line = Loc.GetString("wg-intimacy-chat-line", ("label", label), ("line", text));
        var message = new ChatMessage(ChatChannel.Emotes, label, IntensityMarkup(line, intensity),
            NetEntity.Invalid, null, colorOverride: Lilac);
        ui.GetUIController<ChatUIController>().ProcessChatMessage(message, speechBubble: false);
    }

    private void UpdateHistory(IntimacyView view)
    {
        if (view.Phase == IntimacyPhase.Attached && !IsAttached)
        {
            var knot = Describe(view, "wg-intimacy-knot-chat", !view.KnotSource);
            var shared = !view.Discreet && view.MineShareNearby && view.PartnerShareNearby;
            ChatLine(UserInterfaceManager, knot, shared ? "wg-intimacy-share-active" : "wg-intimacy-chat-private",
                view.Intensity);
        }

        if (view.Notice == null && view.PartnerEmote == null)
        {
            if (_view?.Revision != view.Revision)
                _notice.Visible = false;
            return;
        }
        var narrative = Narrative(view);
        if (narrative != null && _view?.Revision != view.Revision)
        {
            var sharing = !view.Discreet && view.MineShareNearby && (view.Solo || view.PartnerShareNearby);
            // Stop resets the session's intensity before the release reaches the participants.
            var intensity = view.Notice == "wg-intimacy-stopped" && _view != null ? _view.Intensity : view.Intensity;
            ChatLine(UserInterfaceManager, narrative, sharing ? "wg-intimacy-share-active" : "wg-intimacy-chat-private",
                intensity);
        }
        // Reserve the fixed banner for feedback that is not already in chat.
        var banner = view.Notice != null && (narrative == null || view.Notice == "wg-intimacy-stopped")
            ? Loc.GetString(view.Notice) : string.Empty;
        var emote = view.PartnerEmote == null ? string.Empty
            : Loc.GetString(view.PartnerEmote, ("partner", view.Partner));
        _notice.Visible = banner.Length > 0 || emote.Length > 0;
        if (_notice.Visible)
            _notice.SetMessage((banner + " " + emote).Trim());
        var line = ((narrative ?? banner) + " " + emote).Trim();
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
                menu.ToolTip = Describe(view, $"wg-intimacy-stance-{pose}", view.PartnerInitiated);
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
