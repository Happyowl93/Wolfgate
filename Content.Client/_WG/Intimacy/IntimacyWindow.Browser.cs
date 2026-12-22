using System.Linq;
using System.Numerics;
using Content.Client._WG.FontAwesome;
using Content.Shared._WG.Intimacy;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._WG.Intimacy;

internal sealed partial class IntimacyWindow
{
    private enum Page : byte { Actions, Favorites, Recent, Boundaries, Care }
    private enum Region : byte { All, Body, Face, Chest, Groin, Rear, Ears, Tail, Wings, Horns, Antennae, Fur, Scales, Feathers, Fins, Mandibles, Slime, Synthetic }

    private readonly BoxContainer _tabs = Row(4);
    private readonly BoxContainer _filters = Row(6);
    private readonly LineEdit _search = new() { Name = "ActionSearch", HorizontalExpand = true };
    private readonly OptionButton _region = new() { Name = "TargetRegion", MinWidth = 128 };
    private readonly OptionButton _group = new() { Name = "ActionGroup", MinWidth = 156 };
    private readonly Dictionary<Page, ContainerButton> _pages = new();
    private readonly HashSet<string> _favorites = new();
    private readonly List<string> _recent = new();
    private Page _page;
    private string? _selected;
    private InteractionPace _pace;
    private InteractionIntensity _intensity;
    private Button? _offer;

    /// <summary>The browser survives meter updates. Favorites and history expire when the panel closes.</summary>
    private void BuildBrowser()
    {
        Tab(Page.Actions, "layer-group");
        Tab(Page.Favorites, "star");
        Tab(Page.Recent, "clock");
        Tab(Page.Boundaries, "shield-halved");
        Tab(Page.Care, "user");
        _search.PlaceHolder = Loc.GetString("wg-intimacy-search");
        _search.OnTextChanged += _ => Browse(true);
        _filters.AddChild(_search);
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
    }

    private void Tab(Page page, string icon)
    {
        var tab = Key($"Tab{page}", icon, Loc.GetString($"wg-intimacy-page-{page}"));
        tab.OnPressed += _ =>
        {
            _page = page;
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
        row.AddChild(new Label { Text = title, VerticalAlignment = VAlignment.Center });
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
            _scroll.SetScrollValue(Vector2.Zero);
        _body.RemoveAllChildren();
        _footer.RemoveAllChildren();
        _offer = null;
        _preview.Visible = false;
        if (_changing)
        {
            var back = new Button { Name = "BackToAction", Text = Loc.GetString("wg-intimacy-back") };
            back.OnPressed += _ => SwitchBrowser(view, false);
            _footer.AddChild(back);
            Decision("wg-intimacy-stop", IntimacyCommand.Stop);
            Note("wg-intimacy-changing");
        }
        else
            History();
        _filters.Visible = _page is Page.Actions or Page.Favorites or Page.Recent;
        _pages[Page.Boundaries].Visible = !view.Solo;
        foreach (var (page, button) in _pages)
            button.Modulate = page == _page ? Rose : Color.White;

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

        var term = _search.Text.Trim();
        var actions = view.Choices.Select(id => _proto.Index<IntimacyActionPrototype>(id))
            .Where(a => (_region.SelectedId == 0 || (int) TargetRegion(a) == _region.SelectedId)
                && (_group.SelectedId == 0 || (int) a.Group + 1 == _group.SelectedId)
                && Loc.GetString(a.Name).Contains(term, StringComparison.OrdinalIgnoreCase));
        if (_page == Page.Favorites)
            actions = actions.Where(a => _favorites.Contains(a.ID));
        else if (_page == Page.Recent)
            actions = actions.Where(a => _recent.Contains(a.ID)).OrderBy(a => _recent.IndexOf(a.ID));

        var choices = actions.ToArray();
        if (choices.All(a => a.ID != _selected))
            _selected = null;

        if (choices.Length == 0)
        {
            Note(view.Choices.Length == 0 ? "wg-intimacy-no-actions"
                : _page == Page.Favorites && _favorites.Count == 0 ? "wg-intimacy-no-favorites"
                : _page == Page.Recent && _recent.Count == 0 ? "wg-intimacy-no-recent"
                : "wg-intimacy-no-match");
            return;
        }

        var grid = new GridContainer { Columns = 2, HorizontalExpand = true };
        foreach (var action in choices)
            grid.AddChild(Choice(action));

        _body.AddChild(grid);
        if (_selected != null)
            Preview(view, _proto.Index<IntimacyActionPrototype>(_selected));
        else
            _footer.AddChild(new Label { Text = Loc.GetString("wg-intimacy-select"), Modulate = Muted });
    }

    private BoxContainer Choice(IntimacyActionPrototype action)
    {
        var row = Row(2);
        row.HorizontalExpand = true;
        var choose = Key(action.ID, GroupIcon(action.Group), Loc.GetString(action.Name), Rose);
        choose.MinHeight = 38;
        choose.Modulate = _selected == action.ID ? Rose : Color.White;
        choose.OnPressed += _ =>
        {
            _selected = action.ID;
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
        title.AddChild(new Label
        {
            Text = Loc.GetString("wg-intimacy-target", ("group", GroupName(action.Group)),
                ("area", RegionName(TargetRegion(action)))),
            Modulate = Muted,
        });
        summary.AddChild(title);
        if (action.Stance != PairPose.Free)
            summary.AddChild(new Label { Text = PoseLabel(action.Stance), Modulate = Mint });
        var effect = new RichTextLabel { Modulate = Mint };
        effect.SetMessage(action.Gain == 0 ? Loc.GetString("wg-intimacy-neutral")
            : Loc.GetString("wg-intimacy-effect", ("pace", Loc.GetString($"wg-intimacy-pace-{pace}")),
                ("strength", Loc.GetString($"wg-intimacy-intensity-{intensity}")),
                ("amount", (action.GainAt(intensity, lead) * (_view?.Sensitivity ?? 100) / 100f).ToString("0.##")),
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

    private void Preview(IntimacyView view, IntimacyActionPrototype action)
    {
        _preview.RemoveAllChildren();
        _preview.Visible = true;
        var card = Summary(action, _pace, _intensity);
        if (action.Gain > 0)
        {
            var controls = Row(8);
            controls.AddChild(new Label { Text = Loc.GetString("wg-intimacy-pace"), VerticalAlignment = VAlignment.Center });
            var pace = new OptionButton { Name = "Pace", HorizontalExpand = true };
            foreach (var value in Enum.GetValues<InteractionPace>())
                pace.AddItem(Loc.GetString($"wg-intimacy-pace-{value}"), (int) value);
            pace.SelectId((int) _pace);
            pace.OnItemSelected += args =>
            {
                _pace = (InteractionPace) args.Id;
                Browse();
            };
            controls.AddChild(pace);
            controls.AddChild(new Label { Text = Loc.GetString("wg-intimacy-intensity"), VerticalAlignment = VAlignment.Center });
            var intensity = new OptionButton { Name = "Intensity", HorizontalExpand = true };
            foreach (var value in Enum.GetValues<InteractionIntensity>())
                intensity.AddItem(Loc.GetString($"wg-intimacy-intensity-{value}"), (int) value);
            intensity.SelectId((int) _intensity);
            intensity.OnItemSelected += args =>
            {
                _intensity = (InteractionIntensity) args.Id;
                Browse();
            };
            controls.AddChild(intensity);
            card.AddChild(controls);
        }
        var focus = action.Source == ContactSite.Groin || view.Solo && action.Target == ContactSite.Groin
            ? FocusPicker(card, _changing ? view.NextFocus : view.Focus, false) : default;
        var partnerFocus = !view.Solo && action.Target == ContactSite.Groin
            ? FocusPicker(card, _changing ? view.NextPartnerFocus : view.PartnerFocus, true) : default;
        _preview.AddChild(Plate(card));
        _offer = new Button
        {
            Name = "OfferAction",
            Text = Loc.GetString(view.Solo ? "wg-intimacy-start" : "wg-intimacy-propose"),
            MinHeight = 34,
            HorizontalExpand = true,
            Modulate = Mint,
            Disabled = _delay > 0,
        };
        var request = new IntimacyRequest(view.Revision, IntimacyCommand.Propose, action.ID,
            pace: _pace, intensity: _intensity, focus: focus, partnerFocus: partnerFocus);
        _offer.OnPressed += _ => _send(request);
        _footer.AddChild(_offer);
    }

    private void Boundaries(IntimacyView view)
    {
        Note("wg-intimacy-boundary-hint");
        foreach (var group in Enum.GetValues<IntimacyGroup>())
        {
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
                _send(new IntimacyRequest(view.Revision, IntimacyCommand.ToggleBoundary, group: group));
            };
            _body.AddChild(allowed);
        }
    }

    private void Care(IntimacyView view)
    {
        Equipment(view);
        if (view.Leaking)
            Note("wg-intimacy-leaking");
        if (view.Dried)
            Note("wg-intimacy-dry");
        if (!view.Equipment && view.InternalUnits + view.ExternalUnits + view.FaceUnits == 0 && view.PregnancyStage == 0)
            Note("wg-intimacy-no-care");
        if (view.InternalUnits > 0)
        {
            foreach (var route in Routes)
            {
                if ((view.RetainedRoutes & route) != 0)
                    Note("wg-intimacy-retained", ("route", RouteName(route)));
            }
            Warn("wg-intimacy-drain", "wg-intimacy-drain-warning", IntimacyCommand.ReleaseFluid);
        }
        if (view.ExternalUnits + view.FaceUnits > 0)
        {
            Warn("wg-intimacy-wipe", "wg-intimacy-wipe-warning", IntimacyCommand.Wipe);
            if (!view.Dried)
                Warn("wg-intimacy-spill", "wg-intimacy-spill-warning", IntimacyCommand.Spill);
        }
        if (view.PregnancyStage > 0 && !view.Solo)
            Note("wg-intimacy-solo-care");
        else if (view.EggsRemaining > 0)
            Warn("wg-intimacy-egg-clear", "wg-intimacy-egg-clear-warning", IntimacyCommand.ClearPregnancy);
        else if (view.PregnancyStage > 0)
            Warn("wg-intimacy-clear", "wg-intimacy-clear-warning", IntimacyCommand.ClearPregnancy);
    }
}
