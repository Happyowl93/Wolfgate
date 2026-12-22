using System.Linq;
using System.Numerics;
using Content.Client._WG.ChatFont;
using Content.Client._WG.FontAwesome;
using Content.Shared._WG.Intimacy;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Utility;

namespace Content.Client._WG.Intimacy;

internal sealed partial class IntimacyWindow
{
    private enum Page : byte { Actions, Favorites, Recent, Anatomy, Boundaries, Care }
    private enum Region : byte { All, Body, Face, Chest, Groin, Rear, Ears, Tail, Wings, Horns, Antennae, Fur, Scales, Feathers, Fins, Mandibles, Slime, Synthetic }

    private readonly BoxContainer _tabs = Row(4);
    private readonly BoxContainer _filters = Row(6);
    private readonly LineEdit _search = new() { Name = "ActionSearch", HorizontalExpand = true };
    private readonly OptionButton _region = new() { Name = "TargetRegion", MinWidth = 128 };
    private readonly OptionButton _group = new() { Name = "ActionGroup", MinWidth = 156 };
    private readonly Label _matches = new() { Name = "MatchCount", Modulate = Mint, VerticalAlignment = VAlignment.Center };
    private readonly Button _reset = new() { Name = "ResetFilters", Text = Loc.GetString("wg-intimacy-reset") };
    private readonly Dictionary<Page, ContainerButton> _pages = new();
    private readonly HashSet<string> _favorites = new();
    private readonly List<string> _recent = new();
    private Page _page;
    private string? _selected;
    private string? _singleMatch;
    private InteractionPace _pace;
    private InteractionIntensity _intensity;
    private Button? _offer;

    /// <summary>The browser survives meter updates. Only the recent history expires when the panel closes.</summary>
    private void BuildBrowser()
    {
        Tab(Page.Actions, "layer-group");
        Tab(Page.Favorites, "star");
        Tab(Page.Recent, "clock");
        Tab(Page.Anatomy, "heart-pulse");
        Tab(Page.Boundaries, "shield-halved");
        Tab(Page.Care, "user");
        _search.PlaceHolder = Loc.GetString("wg-intimacy-search");
        _search.OnTextChanged += _ => Browse(true);
        _search.OnTextEntered += _ =>
        {
            if (_singleMatch == null || !_filters.Visible)
                return;
            _selected = _singleMatch;
            Browse(true);
        };
        _filters.AddChild(Icon("magnifying-glass", Muted));
        _filters.AddChild(_search);
        _filters.AddChild(_matches);
        _group.AddItem(Loc.GetString("wg-intimacy-all-groups"), 0);
        foreach (var group in Enum.GetValues<IntimacyGroup>())
            _group.AddItem(GroupName(group), (int) group + 1);
        foreach (var region in Enum.GetValues<Region>())
            _region.AddItem(RegionName(region), (int) region);
        foreach (var filter in new[] { _group, _region })
        {
            filter.SelectId(0);
            filter.OnItemSelected += args =>
            {
                filter.SelectId(args.Id);
                Browse(true);
            };
            _filters.AddChild(filter);
        }
        _reset.OnPressed += _ =>
        {
            ClearFilters();
            Browse(true);
        };
        _filters.AddChild(_reset);
    }

    private void ClearFilters()
    {
        _search.SetText(string.Empty);
        _region.SelectId(0);
        _group.SelectId(0);
    }

    private void Tab(Page page, string icon)
    {
        var tab = Key($"Tab{page}", icon, Loc.GetString($"wg-intimacy-page-{page}"));
        tab.OnPressed += _ =>
        {
            if (page != _page)
            {
                ClearFilters();
                _selected = null;
                _page = page;
            }
            Browse(true);
        };
        _pages.Add(page, tab);
        _tabs.AddChild(tab);
    }

    private static ContainerButton Key(string name, string icon, string title, Color? color = null)
    {
        var button = new ContainerButton
        {
            Name = name,
            HorizontalExpand = true,
            MinHeight = 32,
            StyleClasses = { ContainerButton.StyleClassButton },
            ToolTip = title,
        };
        var row = Row(6);
        row.AddChild(Icon(icon, color ?? Muted));
        row.AddChild(new Label
        {
            Text = title, ClipText = true, HorizontalExpand = true, VerticalAlignment = VAlignment.Center,
        });
        button.AddChild(row);
        return button;
    }

    private static string GroupName(IntimacyGroup group) => Loc.GetString($"wg-intimacy-group-{group}");
    private static string RegionName(Region region) => Loc.GetString($"wg-intimacy-region-{region}");

    private static string GroupIcon(IntimacyGroup group) => group switch
    {
        IntimacyGroup.Affection => "heart",
        IntimacyGroup.Touch => "hand",
        IntimacyGroup.Intimate => "hand-holding-heart",
        IntimacyGroup.Aftercare => "mug-hot",
        _ => "circle-dot",
    };

    private static Region TargetRegion(IntimacyActionPrototype action) => action.Target switch
    {
        ContactSite.Mouth => Region.Face,
        ContactSite.Chest => Region.Chest,
        ContactSite.Penis or ContactSite.Vagina or ContactSite.Groin => Region.Groin,
        ContactSite.Rear => Region.Rear,
        ContactSite.Ears => Region.Ears,
        ContactSite.Tail => Region.Tail,
        ContactSite.Wings => Region.Wings,
        ContactSite.Horns => Region.Horns,
        ContactSite.Antennae => Region.Antennae,
        ContactSite.Fur => Region.Fur,
        ContactSite.Scales => Region.Scales,
        ContactSite.Feathers => Region.Feathers,
        ContactSite.Fins => Region.Fins,
        ContactSite.Mandibles => Region.Mandibles,
        ContactSite.Slime => Region.Slime,
        ContactSite.Synthetic => Region.Synthetic,
        _ => Region.Body,
    };

    private void Remember(string id)
    {
        _recent.Remove(id);
        _recent.Insert(0, id);
        if (_recent.Count > 6)
            _recent.RemoveAt(6);
    }

    /// <summary>Filter only server-offered actions. Never keep a selection after access is lost.</summary>
    private void Browse(bool resetScroll = false)
    {
        if (_view is not { } view || view.Phase != IntimacyPhase.Idle && !_changing)
            return;

        if (resetScroll)
        {
            _scroll.SetScrollValue(Vector2.Zero);
            _details.SetScrollValue(Vector2.Zero);
        }
        _body.RemoveAllChildren();
        _footer.RemoveAllChildren();
        _preview.RemoveAllChildren();
        _submit.RemoveAllChildren();
        _offer = null;
        _tabs.Visible = true;
        _filters.Visible = _side.Visible = _page is Page.Actions or Page.Favorites or Page.Recent;
        _pages[Page.Boundaries].Visible = !_changing;
        _pages[Page.Care].Visible = !_changing;
        foreach (var (page, button) in _pages)
            button.StyleBoxOverride = page == _page ? Highlight() : null;

        if (_changing)
        {
            var back = new Button { Name = "BackToAction", Text = Loc.GetString("wg-intimacy-back") };
            back.OnPressed += _ => SwitchBrowser(false);
            _footer.AddChild(back);
            PauseControl(view);
            Decision("wg-intimacy-stop", IntimacyCommand.Stop);
            Note("wg-intimacy-changing");
        }
        if (_page == Page.Anatomy)
        {
            Anatomy();
            return;
        }
        if (_page == Page.Boundaries)
        {
            Boundaries(view);
            return;
        }
        if (_page == Page.Care)
        {
            Care(view);
            return;
        }

        var words = _search.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        _reset.Disabled = _search.Text.Length == 0 && _region.SelectedId == 0 && _group.SelectedId == 0;
        var actions = view.Choices.Select(id => _proto.Index<IntimacyActionPrototype>(id));
        if (_page == Page.Favorites)
            actions = actions.Where(a => _favorites.Contains(a.ID));
        else if (_page == Page.Recent)
            actions = actions.Where(a => _recent.Contains(a.ID)).OrderBy(a => _recent.IndexOf(a.ID));
        var available = actions.ToArray();
        for (var i = 1; i < _region.ItemCount; i++)
            _region.SetItemDisabled(i, !available.Any(a => (int) TargetRegion(a) == _region.GetItemId(i)));
        for (var i = 1; i < _group.ItemCount; i++)
            _group.SetItemDisabled(i, !available.Any(a => (int) a.Group + 1 == _group.GetItemId(i)));
        var choices = available.Where(a => (_region.SelectedId == 0 || (int) TargetRegion(a) == _region.SelectedId)
            && (_group.SelectedId == 0 || (int) a.Group + 1 == _group.SelectedId)
            && Matches(a, words)).ToArray();
        _singleMatch = choices.Length == 1 ? choices[0].ID : null;
        _matches.Text = Loc.GetString("wg-intimacy-results", ("count", choices.Length), ("total", available.Length));
        if (choices.All(a => a.ID != _selected))
            _selected = null;

        if (choices.Length == 0)
        {
            Note(view.Choices.Length == 0 ? "wg-intimacy-no-actions"
                : _page == Page.Favorites && _favorites.Count == 0 ? "wg-intimacy-no-favorites"
                : _page == Page.Recent && _recent.Count == 0 ? "wg-intimacy-no-recent"
                : available.Length == 0 ? "wg-intimacy-unavailable" : "wg-intimacy-no-match");
        }

        IntimacyGroup? previous = null;
        foreach (var action in choices)
        {
            if (_page != Page.Recent && action.Group != previous)
            {
                _body.AddChild(new Label { Text = GroupName(action.Group), Modulate = Rose });
                previous = action.Group;
            }
            _body.AddChild(Choice(action));
        }
        if (_selected != null)
            Preview(view, _proto.Index<IntimacyActionPrototype>(_selected));
        else if (_page != Page.Recent || _history.Count == 0)
            Shortcuts(available);
        History();
    }

    private static bool Matches(IntimacyActionPrototype action, string[] words)
    {
        if (words.Length == 0)
            return true;
        var text = Loc.GetString(action.Name) + " " + RegionName(TargetRegion(action));
        if (action.Stance != PairPose.Free)
            text += " " + PoseLabel(action.Stance);
        return words.All(word => text.Contains(word, StringComparison.OrdinalIgnoreCase));
    }

    private static StyleBoxFlat Highlight()
    {
        var box = new StyleBoxFlat
        {
            BackgroundColor = Color.FromHex("#493043"),
            BorderThickness = new Thickness(3, 0, 0, 0),
            BorderColor = Rose,
        };
        box.SetContentMarginOverride(StyleBox.Margin.All, 6);
        return box;
    }

    /// <summary>Show only categories that can be used on this tab, even after a search returns no results.</summary>
    private void Shortcuts(IntimacyActionPrototype[] actions)
    {
        var card = Column(6);
        var title = Heading();
        title.Text = Loc.GetString("wg-intimacy-quick-filter");
        card.AddChild(title);
        if (actions.Length == 0)
        {
            var all = Key("ShowActions", "layer-group", Loc.GetString("wg-intimacy-page-Actions"));
            all.OnPressed += _ =>
            {
                _page = Page.Actions;
                ClearFilters();
                Browse(true);
            };
            card.AddChild(all);
        }
        foreach (var group in actions.GroupBy(a => a.Group))
        {
            var id = (int) group.Key + 1;
            var button = Key($"Group{group.Key}", GroupIcon(group.Key),
                Loc.GetString("wg-intimacy-shortcut", ("group", GroupName(group.Key)), ("count", group.Count())), Rose);
            button.OnPressed += _ =>
            {
                var active = _group.SelectedId == id;
                ClearFilters();
                if (!active)
                    _group.SelectId(id);
                Browse(true);
            };
            if (_group.SelectedId == id)
                button.StyleBoxOverride = Highlight();
            card.AddChild(button);
        }
        _preview.AddChild(Plate(card, Rose));
        if (actions.Length > 0)
        {
            var help = new RichTextLabel { Modulate = Muted };
            help.SetMessage(Loc.GetString(_singleMatch == null ? "wg-intimacy-select" : "wg-intimacy-enter-preview"));
            _preview.AddChild(help);
        }
    }

    private BoxContainer Choice(IntimacyActionPrototype action)
    {
        var row = Row(2);
        row.HorizontalExpand = true;
        var choose = Key(action.ID, GroupIcon(action.Group), Loc.GetString(action.Name), Rose);
        choose.ToolTip = Describe(_view!, $"wg-intimacy-describe-{action.ID}");
        choose.MinHeight = 34;
        if (_selected == action.ID)
            choose.StyleBoxOverride = Highlight();
        choose.OnPressed += _ =>
        {
            _selected = _selected == action.ID ? null : action.ID;
            _details.SetScrollValue(Vector2.Zero);
            Browse();
        };
        row.AddChild(choose);

        var starred = _favorites.Contains(action.ID);
        var star = new ContainerButton
        {
            Name = $"Star{action.ID}",
            MinWidth = 32,
            ToolTip = Loc.GetString(starred ? "wg-intimacy-unstar" : "wg-intimacy-star"),
            StyleClasses = { ContainerButton.StyleClassButton },
        };
        var glyph = WGFontAwesome.Label("star", 12, starred ? WGFontAwesomeStyle.Solid : WGFontAwesomeStyle.Regular);
        glyph.HorizontalAlignment = HAlignment.Center;
        glyph.VerticalAlignment = VAlignment.Center;
        glyph.Modulate = starred ? Color.FromHex("#FFD482") : Muted;
        star.AddChild(glyph);
        star.OnPressed += _ =>
        {
            if (!_favorites.Add(action.ID))
                _favorites.Remove(action.ID);
            _config.SetCVar(InteractionPreferences.Favorites, string.Join(",", _favorites.OrderBy(id => id)));
            _config.SaveToFile();
            Browse();
        };
        row.AddChild(star);
        return row;
    }

    /// <summary>One summary drives the sender's preview, the recipient's review and the active action.</summary>
    private BoxContainer Summary(IntimacyActionPrototype action, InteractionPace pace, InteractionIntensity intensity)
    {
        var summary = Column(4);
        var receiving = !_changing && _view is { PartnerInitiated: true, Phase: not IntimacyPhase.Idle };
        var lead = !receiving && _view?.Solo == false;
        var title = Row(9);
        title.AddChild(Icon(GroupIcon(action.Group), Rose, 16));
        var heading = Heading();
        heading.Text = Loc.GetString(action.Name);
        title.AddChild(heading);
        heading.ToolTip = heading.Text;
        summary.AddChild(title);
        var description = new RichTextLabel { Name = "ActionDescription", Modulate = Lilac };
        var text = Describe(_view!, $"wg-intimacy-describe-{action.ID}", receiving);
        var markup = IntensityMarkup(text, action.Gain > 0 ? intensity : InteractionIntensity.Normal);
        description.SetMessage(FormattedMessage.FromMarkupOrThrow(markup), WGChatFontTags.Allowed);
        summary.AddChild(description);
        summary.AddChild(new Label
        {
            Text = Loc.GetString("wg-intimacy-target", ("group", GroupName(action.Group)),
                ("area", RegionName(TargetRegion(action)))),
            Modulate = Muted,
        });
        if (action.Stance != PairPose.Free)
            summary.AddChild(new Label { Text = PoseLabel(action.Stance), Modulate = Mint });
        var effect = new RichTextLabel { Modulate = Mint };
        var gain = action.GainAt(intensity, lead);
        effect.SetMessage(gain == 0 ? Loc.GetString("wg-intimacy-neutral")
            : Loc.GetString(action.Intimate ? "wg-intimacy-effect-pleasure" : "wg-intimacy-effect",
                ("pace", Loc.GetString($"wg-intimacy-pace-{pace}")),
                ("strength", Loc.GetString($"wg-intimacy-intensity-{intensity}")),
                ("amount", (gain * (_view?.ArousalSensitivity ?? 100) / 100f).ToString("0.##")),
                ("pleasure", (gain * (_view?.Sensitivity ?? 100) / 100f).ToString("0.##")),
                ("seconds", (action.Interval(pace) / 1000f).ToString("0.##"))));
        summary.AddChild(effect);
        if (action.Cost(intensity, receiving) > 0)
            summary.AddChild(new Label
            {
                Text = Loc.GetString("wg-intimacy-effort", ("cost", action.Cost(intensity, receiving).ToString("0.##"))),
                Modulate = Muted,
            });
        return summary;
    }

    private static BoxContainer Field(string key, OptionButton selector)
    {
        var field = Column(3);
        field.AddChild(new Label { Text = Loc.GetString(key), Modulate = Muted });
        field.AddChild(selector);
        return field;
    }

    /// <summary>Local edits replace just the preview and its pending request, keeping the catalogue in place.</summary>
    private void RefreshPreview()
    {
        if (_view == null || _selected == null || !_side.Visible)
            return;
        _preview.RemoveAllChildren();
        _submit.RemoveAllChildren();
        Preview(_view, _proto.Index<IntimacyActionPrototype>(_selected));
        History();
    }

    private void Preview(IntimacyView view, IntimacyActionPrototype action)
    {
        var card = Summary(action, _pace, _intensity);
        if (action.Gain > 0)
        {
            var controls = Row(8);
            var pace = new OptionButton { Name = "Pace", HorizontalExpand = true };
            foreach (var value in Enum.GetValues<InteractionPace>())
                pace.AddItem(Loc.GetString($"wg-intimacy-pace-{value}"), (int) value);
            pace.SelectId((int) _pace);
            pace.OnItemSelected += args =>
            {
                _pace = (InteractionPace) args.Id;
                RefreshPreview();
            };
            controls.AddChild(Field("wg-intimacy-pace", pace));
            var intensity = new OptionButton { Name = "Intensity", HorizontalExpand = true };
            foreach (var value in Enum.GetValues<InteractionIntensity>())
                intensity.AddItem(Loc.GetString($"wg-intimacy-intensity-{value}"), (int) value);
            intensity.SelectId((int) _intensity);
            intensity.OnItemSelected += args =>
            {
                _intensity = (InteractionIntensity) args.Id;
                RefreshPreview();
            };
            controls.AddChild(Field("wg-intimacy-intensity", intensity));
            card.AddChild(controls);
        }
        var focus = action.Source == ContactSite.Groin || view.Solo && action.Target == ContactSite.Groin
            ? FocusPicker(card, _changing ? view.NextFocus : view.Focus, false) : default;
        var partnerFocus = !view.Solo && action.Target == ContactSite.Groin
            ? FocusPicker(card, _changing ? view.NextPartnerFocus : view.PartnerFocus, true) : default;
        _preview.AddChild(Plate(card, Rose));
        _offer = new Button
        {
            Name = "OfferAction",
            Text = Loc.GetString("wg-intimacy-start"),
            MinHeight = 34,
            HorizontalExpand = true,
            Modulate = Mint,
            Disabled = _delay > 0,
        };
        var request = new IntimacyRequest(view.Revision, IntimacyCommand.Propose, action.ID,
            pace: _pace, intensity: _intensity, focus: focus, partnerFocus: partnerFocus);
        _offer.OnPressed += _ => _send(request);
        _submit.AddChild(_offer);
    }

    private void Boundaries(IntimacyView view)
    {
        Note("wg-intimacy-boundary-hint");
        foreach (var group in Enum.GetValues<IntimacyGroup>())
        {
            if (group == IntimacyGroup.Aftercare && !view.Continuity)
                continue;
            var allowed = new CheckBox
            {
                Name = $"Allow{group}",
                Text = GroupName(group),
                Pressed = !view.Blocked.Contains(group),
                MinHeight = 34,
            };
            allowed.OnToggled += _ =>
            {
                allowed.Disabled = true;
                var mask = _config.GetCVar(InteractionPreferences.BlockedGroups);
                var bit = 1 << (int) group;
                _config.SetCVar(InteractionPreferences.BlockedGroups, allowed.Pressed ? mask & ~bit : mask | bit);
                _config.SaveToFile();
            };
            _body.AddChild(allowed);
        }
    }

    private void Care(IntimacyView view)
    {
        var effects = new CheckBox
        {
            Name = "PleasureEffects",
            Text = Loc.GetString("wg-intimacy-screen-effects"),
            ToolTip = Loc.GetString("wg-intimacy-screen-effects-hint"),
            Pressed = _config.GetCVar(InteractionPreferences.ScreenEffects),
        };
        effects.OnToggled += _ =>
        {
            _config.SetCVar(InteractionPreferences.ScreenEffects, effects.Pressed);
            _config.SaveToFile();
        };
        _body.AddChild(effects);
        Equipment(view);
        if (!view.Equipment && !view.CanWipe && !view.CanReleaseFluid && view.PregnancyStage == 0)
            Note("wg-intimacy-no-care");
        if (view.CanReleaseFluid)
            Warn("wg-intimacy-drain", "wg-intimacy-drain-warning", IntimacyCommand.ReleaseFluid);
        if (view.CanWipe)
            Warn("wg-intimacy-wipe", "wg-intimacy-wipe-warning", IntimacyCommand.Wipe);
        if (view.PregnancyStage > 0 && !view.Solo)
            Note("wg-intimacy-solo-care");
        else if (view.EggsRemaining > 0)
            Warn("wg-intimacy-egg-clear", "wg-intimacy-egg-clear-warning", IntimacyCommand.ClearPregnancy);
        else if (view.PregnancyStage > 0)
            Warn("wg-intimacy-clear", "wg-intimacy-clear-warning", IntimacyCommand.ClearPregnancy);
    }
}
