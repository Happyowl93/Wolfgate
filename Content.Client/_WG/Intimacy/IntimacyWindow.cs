using System.Linq;
using System.Numerics;
using Content.Client._WG.FontAwesome;
using Content.Client._WG.UserInterface.Controls;
using Content.Shared._WG.Genitals;
using Content.Shared._WG.Intimacy;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Configuration;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._WG.Intimacy;

/// <summary>Private status, action previews and a fixed exit row shared by every phase.</summary>
internal sealed partial class IntimacyWindow : DefaultWindow
{
    private static readonly Color Rose = Color.FromHex("#FFA4BF");
    private static readonly Color Mint = Color.FromHex("#7DD8BF");
    private static readonly Color Muted = Color.FromHex("#C3B9C9");
    private readonly IPrototypeManager _proto;
    private readonly Action<IntimacyRequest> _send;
    private readonly Label _partner = Heading();
    private readonly Label _phase = new() { Modulate = Rose };
    private readonly Label _clock = new() { MinWidth = 56 };
    private readonly Label _heart = Icon("heart-pulse", Rose, 16);
    private readonly Label _arousal = new();
    private readonly Label _pleasure = new() { Name = "Pleasure" };
    private readonly ProgressBar _pleasureBar = Meter(Rose);
    private readonly Label _stamina = new();
    private readonly Label _recovery = new() { Modulate = Muted };
    private readonly Label _stage = new();
    private readonly Label _climaxTimer = new() { Name = "ClimaxCountdown", Modulate = Rose };
    private float _climaxRemaining;
    private readonly Label _reserve = new() { Modulate = Mint };
    private readonly BoxContainer _postureRow = Row(8);
    private readonly BoxContainer _holds = Row(6);
    private readonly OptionButton _layer = new() { Name = "SpriteOrder", MinWidth = 144 };
    private readonly Button _releaseStance = new() { Name = "ReleaseStance", Text = Loc.GetString("wg-intimacy-release-stance") };

    internal bool IsAttached => _view?.Phase == IntimacyPhase.Attached;
    private readonly Label _posture = new() { HorizontalExpand = true, ClipText = true, VerticalAlignment = VAlignment.Center };
    private readonly OptionButton _positions = new() { Name = "Position", MinWidth = 160 };
    private readonly RichTextLabel _notice = new() { Modulate = Mint };
    private readonly ProgressBar _arousalBar = Meter(Lilac);
    private readonly ProgressBar _staminaBar = Meter(Mint);
    private readonly ProgressBar _timeBar = Meter(Rose, 3);
    private readonly ProgressBar _beat = Meter(Mint, 5);
    private readonly BoxContainer _vitals = Row(14);
    private readonly BoxContainer _body = Column(7);
    private readonly ScrollContainer _scroll = Pane("ActionList");
    private readonly ScrollContainer _details = Pane("ActionDetails");
    private readonly BoxContainer _side = Column(6);
    private readonly BoxContainer _submit = Column(0);
    private readonly BoxContainer _footer = Row(8);
    private readonly BoxContainer _preview = Column(6);
    private readonly BoxContainer _status = Column(3);
    private readonly Button _block = new() { Name = "BlockRound", MinHeight = 34, Modulate = Rose };
    private readonly Button _exit = new() { Name = "EndSession", MinHeight = 34 };
    private IntimacyView? _view;
    private readonly CheckBox _share = new() { Name = "ShareNearby" };
    private readonly CheckBox _discreet = new() { Name = "Discreet", Text = Loc.GetString("wg-intimacy-discreet") };
    private float _remaining;
    private float _duration;
    private float _delay;
    private int _lastSecond = -1;

    public int Revision => _view?.Revision ?? 0;

    private readonly IConfigurationManager _config;

    public IntimacyWindow(IPrototypeManager proto, IConfigurationManager config, IEntityManager entities,
        IPlayerManager player, Action<IntimacyRequest> send)
    {
        _entities = entities;
        _player = player;
        _proto = proto;
        _send = send;
        _config = config;
        _favorites.UnionWith(config.GetCVar(InteractionPreferences.Favorites).Split(',', StringSplitOptions.RemoveEmptyEntries));
        Name = "PrivateInteraction";
        Title = Loc.GetString("wg-intimacy-title");
        MinSize = new Vector2(600, 440);
        SetSize = new Vector2(748, 590);

        var page = Column(6);
        page.Margin = new Thickness(10);
        Contents.AddChild(page);
        var header = Row(9);
        header.AddChild(Icon("lock", Muted));
        header.AddChild(_partner);
        header.AddChild(_share);
        header.AddChild(_discreet);
        header.AddChild(_phase);
        header.AddChild(Icon("clock", Muted));
        header.AddChild(_clock);
        page.AddChild(header);
        page.AddChild(_timeBar);
        _arousal.ToolTip = Loc.GetString("wg-intimacy-arousal-hint");
        _pleasure.ToolTip = Loc.GetString("wg-intimacy-pleasure-hint");
        _vitals.AddChild(Vital(Icon("heart", Lilac, 15), _arousal, _arousalBar));
        _vitals.AddChild(Vital(_heart, _pleasure, _pleasureBar));
        _vitals.AddChild(Vital(Icon("bolt", Mint, 15), _stamina, _staminaBar));
        _status.AddChild(_vitals);
        var reserves = Row(14);
        reserves.AddChild(_reserve);
        reserves.AddChild(_recovery);
        _status.AddChild(reserves);
        _status.AddChild(_stage);
        _status.AddChild(_climaxTimer);
        _postureRow.AddChild(_posture);
        _postureRow.AddChild(_positions);
        _postureRow.AddChild(_releaseStance);
        _releaseStance.OnPressed += _ => _send(new IntimacyRequest(Revision, IntimacyCommand.ReleaseStance));
        _postureRow.AddChild(_layer);
        _layer.ToolTip = Loc.GetString("wg-intimacy-layer-hint");
        foreach (var layer in Enum.GetValues<InteractionLayer>())
            _layer.AddItem(Loc.GetString($"wg-intimacy-layer-{layer}"), (int) layer);
        _layer.OnItemSelected += args =>
        {
            if (_view?.Layer != null)
                _send(new IntimacyRequest(Revision, IntimacyCommand.SetLayer, layer: (InteractionLayer) args.Id));
        };
        _positions.OnItemSelected += args =>
        {
            if (_view?.Phase == IntimacyPhase.Idle && args.Id >= 0)
                _send(new IntimacyRequest(Revision, IntimacyCommand.Position, position: (PositionChange) args.Id));
        };
        _status.AddChild(_postureRow);
        _status.AddChild(_holds);
        page.AddChild(Plate(_status));
        page.AddChild(_notice);
        BuildBrowser();
        page.AddChild(_tabs);
        page.AddChild(_filters);
        _scroll.AddChild(_body);
        _details.AddChild(_preview);
        _side.AddChild(_details);
        _side.AddChild(_submit);
        var panes = Row(10);
        panes.VerticalExpand = true;
        panes.AddChild(_scroll);
        panes.AddChild(_side);
        page.AddChild(panes);

        var bottom = Row(8);
        _footer.HorizontalExpand = true;
        bottom.AddChild(_footer);
        _exit.Text = Loc.GetString("wg-intimacy-end");
        _exit.OnPressed += _ => Close();
        _share.OnPressed += _ => _send(new IntimacyRequest(Revision, _view?.MineShareNearby == true
            ? IntimacyCommand.UnshareNearby : IntimacyCommand.ShareNearby));
        _discreet.OnPressed += _ => _send(new IntimacyRequest(Revision, IntimacyCommand.Discreet));
        _block.Text = Loc.GetString("wg-intimacy-block");
        _block.ToolTip = Loc.GetString("wg-intimacy-block-hint");
        _block.OnPressed += _ => _send(new IntimacyRequest(Revision, IntimacyCommand.Block));
        bottom.AddChild(_block);
        bottom.AddChild(_exit);
        page.AddChild(bottom);
    }

    private static ScrollContainer Pane(string name) => new()
    {
        Name = name, VerticalExpand = true, HorizontalExpand = true, HScrollEnabled = false,
    };

    private static BoxContainer Row(int gap) => new() { SeparationOverride = gap };

    private static BoxContainer Column(int gap) => new()
    {
        Orientation = BoxContainer.LayoutOrientation.Vertical,
        SeparationOverride = gap,
        HorizontalExpand = true,
    };

    private static Label Heading() => new()
    {
        ClipText = true,
        HorizontalExpand = true,
        StyleClasses = { "LabelHeading" },
    };

    private static Label Icon(string name, Color color, int size = 12)
    {
        var label = WGFontAwesome.Label(name, size);
        label.Modulate = color;
        label.VerticalAlignment = VAlignment.Center;
        return label;
    }

    private static ProgressBar Meter(Color color, int height = 7) => new()
    {
        MinValue = 0, MaxValue = 100, MinHeight = height, MaxHeight = height,
        HorizontalExpand = true,
        BackgroundStyleBoxOverride = new StyleBoxFlat { BackgroundColor = Color.FromHex("#443847") },
        ForegroundStyleBoxOverride = new StyleBoxFlat { BackgroundColor = color },
    };

    private static PanelContainer Plate(Control content, Color? accent = null)
    {
        var box = new StyleBoxFlat
        {
            BackgroundColor = Color.FromHex("#241F2A"),
            BorderColor = accent ?? Color.FromHex("#534151"),
            BorderThickness = accent == null ? new Thickness(1) : new Thickness(3, 0, 0, 0),
        };
        box.SetContentMarginOverride(StyleBox.Margin.All, 9);
        var plate = new PanelContainer { PanelOverride = box, HorizontalExpand = true };
        plate.AddChild(content);
        return plate;
    }

    private static BoxContainer Vital(Label icon, Label title, ProgressBar bar)
    {
        var row = Row(7);
        row.HorizontalExpand = true;
        bar.VerticalAlignment = VAlignment.Center;
        row.AddChild(icon);
        row.AddChild(title);
        row.AddChild(bar);
        return row;
    }

    /// <summary>Animate locally between authoritative snapshots. Countdown expiry never commits an action.</summary>
    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        if (_view == null)
            return;

        if (_climaxTimer.Visible)
        {
            var next = Math.Max(0, _climaxRemaining - args.DeltaSeconds);
            if (Math.Ceiling(next) != Math.Ceiling(_climaxRemaining))
                ShowCountdown(_view, next);
            _climaxRemaining = next;
        }
        _remaining = Math.Max(0, _remaining - args.DeltaSeconds);
        _timeBar.Value = Math.Clamp(100 * _remaining / _duration, 0, 100);
        var second = (int) Math.Ceiling(_remaining);
        if (second != _lastSecond)
        {
            _clock.Text = Loc.GetString("wg-intimacy-seconds", ("seconds", second));
            _lastSecond = second;
        }

        if (_delay > 0)
        {
            _delay = Math.Max(0, _delay - args.DeltaSeconds);
            if (_delay == 0 && _offer != null)
                _offer.Disabled = false;
        }

        if (_view.Phase == IntimacyPhase.Active && !_view.Paused)
        {
            var beats = (_duration - _remaining) * 1000 / _view.IntervalMs;
            _heart.Modulate = Rose.WithAlpha(0.65f + 0.35f * MathF.Cos(beats * MathF.Tau));
            _beat.Value = (beats - MathF.Floor(beats)) * 100;
        }
    }

    /// <summary>Keep search, scroll position and warning confirmations intact across status updates.</summary>
    public void UpdateView(IntimacyView view)
    {
        var old = _view;
        if (old == null)
            _intensity = view.PreferredIntensity;
        _reserve.Visible = view.Capacity >= 0;
        _reserve.Text = Loc.GetString("wg-intimacy-reserve", ("value", view.Reserve), ("max", view.Capacity));
        _postureRow.Visible = view.Posture != null;
        _layer.Visible = view.Layer != null;
        if (view.Layer is { } layer)
            _layer.SelectId((int) layer);
        _releaseStance.Visible = view.Phase != IntimacyPhase.Active && view.Posed;
        if (_releaseStance.Visible)
            _releaseStance.ToolTip = PoseLabel(view.Stance);
        if (view.Posture is { } posture)
        {
            var self = Loc.GetString($"wg-intimacy-posture-{posture}");
            _posture.Text = view.Solo ? self : Loc.GetString("wg-intimacy-positions",
                ("self", self), ("partner", Loc.GetString($"wg-intimacy-posture-{view.PartnerPosture}")));
            _posture.ToolTip = _posture.Text;
            _positions.Visible = view.Positions.Length > 0;
            if (_positions.Visible && (old == null || !old.Positions.SequenceEqual(view.Positions)))
            {
                _positions.Clear();
                _positions.AddItem(Loc.GetString("wg-intimacy-position"), -1);
                _positions.SetItemDisabled(0, true);
                foreach (var change in view.Positions)
                    _positions.AddItem(Loc.GetString($"wg-intimacy-position-{change}"), (int) change);
            }
        }
        if (old == null || old.Hold != view.Hold || old.StartedHold != view.StartedHold
            || !old.Holds.SequenceEqual(view.Holds))
            HoldControls(view);
        var holdChanged = old != null && (old.Hold != view.Hold || old.Layer != view.Layer)
            && old.Phase == view.Phase && old.Action == view.Action;
        if (old?.Revision != view.Revision && _changing && !holdChanged)
        {
            _changing = false;
            _selected = null;
            _page = Page.Actions;
        }
        UpdateHistory(view);
        _view = view;
        if (_page == Page.Anatomy && _tabs.Visible)
            RefreshAnatomy();
        _block.Visible = !view.Solo;
        _discreet.Visible = view.Phase is IntimacyPhase.Idle or IntimacyPhase.Active or IntimacyPhase.Attached;
        _share.Pressed = view.MineShareNearby;
        _share.Disabled = view.Discreet;
        _share.Text = Loc.GetString(view.MineShareNearby
            ? view.Solo || view.PartnerShareNearby ? "wg-intimacy-share-active" : "wg-intimacy-share-wait"
            : view.PartnerShareNearby ? "wg-intimacy-share-offer" : "wg-intimacy-share");
        _share.ToolTip = Loc.GetString(view.Solo ? "wg-intimacy-share-solo" : "wg-intimacy-share-hint");
        _discreet.Pressed = view.MineDiscreet;
        _discreet.ToolTip = Loc.GetString("wg-intimacy-discreet-hint");
        _remaining = view.SecondsLeft;
        _climaxRemaining = view.ClimaxIn;
        _climaxTimer.Visible = _climaxRemaining > 0 && _climaxRemaining < _remaining;
        if (_climaxTimer.Visible)
            ShowCountdown(view, _climaxRemaining);
        _delay = view.OfferDelay;
        if (_offer != null)
            _offer.Disabled = _delay > 0;
        _partner.Text = _partner.ToolTip = view.Partner;
        _phase.Modulate = view.Paused ? Muted : Rose;
        _phase.Text = view.Paused ? Loc.GetString("wg-intimacy-phase-paused")
            : view.Reactions && view.Phase == IntimacyPhase.Active
            ? Loc.GetString($"wg-intimacy-rhythm-{view.Motion.Stage}")
            : Loc.GetString($"wg-intimacy-phase-{view.Phase}");
        _arousal.Text = Loc.GetString("wg-intimacy-arousal", ("value", view.Arousal));
        _arousalBar.Value = view.Arousal;
        _pleasure.Text = Loc.GetString("wg-intimacy-pleasure", ("value", view.Pleasure));
        _pleasureBar.Value = view.Pleasure;
        _vitals.GetChild(2).Visible = view.Stamina >= 0;
        _stamina.Text = Loc.GetString("wg-intimacy-stamina", ("value", view.Stamina));
        _staminaBar.Value = Math.Max(0, view.Stamina);
        _recovery.Visible = view.RecoverySeconds > 0;
        _recovery.Text = Loc.GetString("wg-intimacy-recovery", ("seconds", view.RecoverySeconds));
        _stage.Visible = view.PregnancyStage > 0;
        _stage.Text = view.EggsRemaining > 0
            ? Loc.GetString("wg-intimacy-egg-status", ("count", view.EggsRemaining), ("seconds", view.NextEggSeconds))
            : Loc.GetString("wg-intimacy-stage", ("stage", view.PregnancyStage));
        if (old?.Revision != view.Revision)
        {
            if (!holdChanged)
                _duration = Math.Max(1, _remaining);
            _heart.Modulate = Rose;
            if (view.Phase == IntimacyPhase.Active && view.Action is { } id && !view.PartnerInitiated)
                Remember(id);
            if (old?.Phase != view.Phase)
                _scroll.SetScrollValue(Vector2.Zero);
        }
        else if (old.Stances.SequenceEqual(view.Stances) && old.NextFocus == view.NextFocus
            && old.NextPartnerFocus == view.NextPartnerFocus && old.Sensitivity == view.Sensitivity
            && old.ArousalSensitivity == view.ArousalSensitivity && old.CanClimax == view.CanClimax
            && old.Routes == view.Routes
            && old.HoldingKey == view.HoldingKey
            && old.HoldingMaterial == view.HoldingMaterial
            && old.CanUnlockPartner == view.CanUnlockPartner
            && old.WornBelt == view.WornBelt
            && old.LockedBelt == view.LockedBelt
            && old.Equipment == view.Equipment
            && old.CanRequestFace == view.CanRequestFace
            && old.CanSelfFace == view.CanSelfFace && old.FloorUnits == view.FloorUnits
            && old.CanWipe == view.CanWipe && old.CanReleaseFluid == view.CanReleaseFluid && old.CanTune == view.CanTune
            && old.CanSwitchKnot == view.CanSwitchKnot
            && old.Focus == view.Focus && old.PartnerFocus == view.PartnerFocus
            && old.FinishRoutes == view.FinishRoutes && old.Vessels.SequenceEqual(view.Vessels)
            && old.PregnancyStage == view.PregnancyStage && old.CanRequestInternal == view.CanRequestInternal
            && old.CanRequestExternal == view.CanRequestExternal && old.DepositsFluid == view.DepositsFluid
            && (view.Phase == IntimacyPhase.Attached || old.KnotSeconds == view.KnotSeconds)
            && old.EggsRemaining == view.EggsRemaining && old.Choices.SequenceEqual(view.Choices))
            return;

        if (view.Phase != IntimacyPhase.Active || !view.CanClimax || old?.Revision != view.Revision && !holdChanged)
            _destination = null;
        RenderSession(view);
    }

    private void RenderSession(IntimacyView view)
    {
        _tabs.Visible = view.Phase == IntimacyPhase.Idle;
        _filters.Visible = false;
        _beat.Orphan();
        _side.Visible = false;
        _submit.RemoveAllChildren();
        _preview.RemoveAllChildren();
        _body.RemoveAllChildren();
        _footer.RemoveAllChildren();
        _offer = null;
        if (view.Phase == IntimacyPhase.Idle || _changing)
        {
            Browse();
            return;
        }

        if (view.Action != null)
        {
            var action = _proto.Index<IntimacyActionPrototype>(view.Action);
            var card = Summary(action, view.Pace, view.Intensity);
            if (view.Phase == IntimacyPhase.Active && !view.Paused && action.Gain > 0)
                card.AddChild(_beat);
            _body.AddChild(Plate(card, Rose));
            if (view.Focus != GenitalSlotFlags.None)
                Note("wg-intimacy-my-focus", ("site", SiteName(view.Focus)));
            if (view.PartnerFocus != GenitalSlotFlags.None)
                Note("wg-intimacy-other-focus", ("site", SiteName(view.PartnerFocus)));
            if (view.PartnerInitiated)
                Note("wg-intimacy-direction", ("name", view.Partner));
        }

        if (view.Discreet)
            Note("wg-intimacy-discreet-on");
        if (view.KnotSeconds > 0 && view.Phase == IntimacyPhase.Active)
            Note("wg-intimacy-knot-preview", ("seconds", view.KnotSeconds));

        Review(view);
    }

    /// <summary>Keep Stop and Release outside the scroll area.</summary>
    private void Review(IntimacyView view)
    {
        switch (view.Phase)
        {
            case IntimacyPhase.Attached:
                Note("wg-intimacy-tethered");
                if (view.CanHoldHands)
                {
                    Note(view.MutualTouch ? "wg-intimacy-mutual" : "wg-intimacy-mutual-hint");
                    ControlButton(view.MutualTouch ? "wg-intimacy-rest-hands" : "wg-intimacy-join-hands",
                        view.MutualTouch ? IntimacyCommand.AttachedRest : IntimacyCommand.AttachedTouch);
                }
                Decision("wg-intimacy-release", IntimacyCommand.Stop);
                break;
            case IntimacyPhase.Active:
                PauseControl(view);
                SessionControls(view);
                if (view.Paused)
                {
                    Decision("wg-intimacy-stop", IntimacyCommand.Stop);
                    break;
                }
                if (view.CanClimax)
                    Destinations(view);
                LiveControls(view);
                Decision("wg-intimacy-stop", IntimacyCommand.Stop);
                break;
        }
    }

    private void Note(string key, params (string, object)[] args)
    {
        var label = new RichTextLabel();
        label.SetMessage(Loc.GetString(key, args));
        _body.AddChild(label);
    }

    private void Decision(string key, IntimacyCommand command)
    {
        var request = new IntimacyRequest(Revision, command);
        var button = new Button
        {
            Name = $"Decision{command}",
            Text = Loc.GetString(key),
            HorizontalExpand = true,
            MinHeight = 34,
            Modulate = Rose,
        };
        button.OnPressed += _ => _send(request);
        _footer.AddChild(button);
    }

    private void Warn(string key, string warning, IntimacyCommand command, ConceptionRoute route = ConceptionRoute.None)
    {
        var request = new IntimacyRequest(Revision, command, route: route);
        var button = new WGWarnButton { Text = Loc.GetString(key), Warning = Loc.GetString(warning) };
        button.OnConfirmed += _ => _send(request);
        _body.AddChild(button);
    }
}
