using System.Linq;
using System.Numerics;
using Content.Client._WG.FontAwesome;
using Content.Client._WG.UserInterface.Controls;
using Content.Shared._WG.CCVar;
using Content.Shared._WG.Genitals;
using Content.Shared._WG.Intimacy;
using Content.Shared.GameTicking;
using Content.Shared.Popups;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Configuration;
using Robust.Shared.Prototypes;

namespace Content.Client._WG.Intimacy;

/// <summary>Show one private panel. Closing it also withdraws consent for the active session.</summary>
public sealed partial class IntimacySystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private IPrototypeManager _proto = default!;

    private IntimacyWindow? _window;

    /// <summary>The current server revision, or zero when no panel is open.</summary>
    public int Revision => _window?.Revision ?? 0;

    /// <summary>Whether the local player has an open invitation or session.</summary>
    public bool IsOpen => _window?.IsOpen == true;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<IntimacyView>(OnView);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => Close());
        Subs.CVar(_cfg, WolfgateCVars.NsfwEnabled, OnFlag);
        Subs.CVar(_cfg, WolfgateCVars.AnatomyEnabled, OnFlag);
        Subs.CVar(_cfg, WolfgateCVars.IntimacyEnabled, OnFlag);
    }

    private void OnFlag(bool enabled)
    {
        if (!enabled)
            Close();
    }

    public override void Shutdown()
    {
        Close();
        base.Shutdown();
    }

    private void Close()
    {
        var window = _window;
        _window = null;
        window?.Close();
    }

    private void OnView(IntimacyView view)
    {
        if (view.Phase == IntimacyPhase.Closed || !WolfgateCVars.AllowsAnatomy(_cfg)
            || !_cfg.GetCVar(WolfgateCVars.IntimacyEnabled))
        {
            Close();
            return;
        }

        if (view.Phase == IntimacyPhase.Attached && _window?.Revision != view.Revision)
            _popup.PopupCursor(Loc.GetString("wg-intimacy-attached", ("seconds", view.KnotSeconds)));

        if (_window == null)
        {
            var window = new IntimacyWindow(_proto, request => RaiseNetworkEvent(request));
            _window = window;
            window.OnClose += () =>
            {
                if (_window != window)
                    return;

                _window = null;
                RaiseNetworkEvent(new IntimacyRequest(window.Revision, IntimacyCommand.End));
            };
            window.UpdateView(view);
            window.OpenCentered();
            return;
        }

        _window.UpdateView(view);
    }
}

/// <summary>Participant controls and the owner's private status.</summary>
internal sealed class IntimacyWindow : DefaultWindow
{
    private readonly IPrototypeManager _proto;
    private readonly Action<IntimacyRequest> _send;
    private readonly Label _partner = new() { ClipText = true, HorizontalExpand = true, StyleClasses = { "LabelHeading" } };
    private readonly Label _arousal = new();
    private readonly ProgressBar _meter = new() { MaxValue = 100, MinValue = 0, MinHeight = 12 };
    private readonly Label _stage = new();
    private readonly Label _timer = new() { Modulate = Color.FromHex("#FF93B9") };
    private readonly Label _fluid = new();
    private readonly ScrollContainer _scroll = new() { VerticalExpand = true, HScrollEnabled = false };
    private readonly BoxContainer _actions = new() { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 6 };
    private IntimacyView? _view;

    public int Revision => _view?.Revision ?? 0;

    public IntimacyWindow(IPrototypeManager proto, Action<IntimacyRequest> send)
    {
        _proto = proto;
        _send = send;
        Title = Loc.GetString("wg-intimacy-title");
        MinSize = new Vector2(365, 345);
        SetSize = new Vector2(440, 520);
        var page = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = 8,
            Margin = new Thickness(12),
        };
        Contents.AddChild(page);
        var header = new BoxContainer { SeparationOverride = 8 };
        var heart = WGFontAwesome.Label("heart", 16);
        heart.Modulate = Color.FromHex("#EB92AC");
        header.AddChild(heart);
        header.AddChild(_partner);
        page.AddChild(header);
        page.AddChild(_arousal);
        page.AddChild(_meter);
        page.AddChild(_stage);
        page.AddChild(_fluid);
        page.AddChild(_timer);
        _scroll.AddChild(_actions);
        page.AddChild(_scroll);
        var end = new Button { Text = Loc.GetString("wg-intimacy-end") };
        end.OnPressed += _ => Close();
        page.AddChild(end);
    }

    /// <summary>Preserve focus and pending warning confirmations between meter updates.</summary>
    public void UpdateView(IntimacyView view)
    {
        _partner.Text = view.Partner;
        _arousal.Text = Loc.GetString("wg-intimacy-arousal", ("value", view.Arousal));
        _meter.Value = view.Arousal;
        _stage.Visible = view.PregnancyStage > 0;
        _stage.Text = view.EggsRemaining > 0
            ? Loc.GetString("wg-intimacy-egg-status", ("count", view.EggsRemaining), ("seconds", view.NextEggSeconds))
            : Loc.GetString("wg-intimacy-stage", ("stage", view.PregnancyStage));
        _timer.Visible = view.Phase == IntimacyPhase.Attached;
        _timer.Text = Loc.GetString("wg-intimacy-attached", ("seconds", view.KnotSeconds));
        _fluid.Visible = view.InternalUnits + view.ExternalUnits > 0;
        _fluid.Text = Loc.GetString("wg-intimacy-fluid-status",
            ("inside", view.InternalUnits), ("outside", view.ExternalUnits));
        if (_view is { } old && old.Revision == view.Revision && old.CanClimax == view.CanClimax
            && old.CanRequestPregnancy == view.CanRequestPregnancy && old.PregnancyStage == view.PregnancyStage
            && old.CanRequestInternal == view.CanRequestInternal && old.CanRequestExternal == view.CanRequestExternal
            && old.DepositsFluid == view.DepositsFluid && old.InternalUnits == view.InternalUnits
            && old.ExternalUnits == view.ExternalUnits
            && (view.Phase == IntimacyPhase.Attached || old.KnotSeconds == view.KnotSeconds)
            && old.EggsRemaining == view.EggsRemaining
            && old.Choices.SequenceEqual(view.Choices))
            return;

        if (_view?.Revision != view.Revision)
            _scroll.VScrollTarget = 0;
        _view = view;
        _actions.RemoveAllChildren();
        if (view.Notice != null)
            Note(view.Notice);

        if (view.Action != null)
        {
            Note(ActionName(view.Action));
            if (view.PartnerInitiated)
                Note("wg-intimacy-direction", ("name", view.Partner));
        }

        if (view.KnotSeconds > 0 && view.Phase != IntimacyPhase.Attached)
            Note(view.Phase == IntimacyPhase.Active ? "wg-intimacy-knot-preview" : "wg-intimacy-knot-offer",
                ("seconds", view.KnotSeconds));

        if (view.DepositsFluid && view.Phase != IntimacyPhase.Attached)
            Note(view.Phase == IntimacyPhase.Active ? "wg-intimacy-self-deposit" : "wg-intimacy-deposit");

        switch (view.Phase)
        {
            case IntimacyPhase.Idle:
                if (view.InternalUnits > 0)
                    Warn("wg-intimacy-drain", "wg-intimacy-drain-warning", IntimacyCommand.ReleaseFluid);
                if (view.ExternalUnits > 0)
                {
                    Warn("wg-intimacy-wipe", "wg-intimacy-wipe-warning", IntimacyCommand.Wipe);
                    Warn("wg-intimacy-spill", "wg-intimacy-spill-warning", IntimacyCommand.Spill);
                }
                if (view.EggsRemaining > 0 && view.Solo)
                    Warn("wg-intimacy-egg-clear", "wg-intimacy-egg-clear-warning", IntimacyCommand.ClearPregnancy);
                else if (view.PregnancyStage > 0 && view.Solo)
                    Warn("wg-intimacy-clear", "wg-intimacy-clear-warning", IntimacyCommand.ClearPregnancy);

                Note(view.Choices.Length == 0 ? "wg-intimacy-no-actions" : "wg-intimacy-ready");
                foreach (var group in view.Choices.GroupBy(id => _proto.Index<IntimacyActionPrototype>(id).Group))
                {
                    _actions.AddChild(new Label
                    {
                        Text = Loc.GetString($"wg-intimacy-group-{group.Key}"),
                        StyleClasses = { "LabelHeading" },
                        Modulate = Color.FromHex("#FF93B9"),
                    });
                    foreach (var id in group)
                        Add(ActionName(id), IntimacyCommand.Propose, id);
                }
                break;
            case IntimacyPhase.Attached:
                Add("wg-intimacy-release", IntimacyCommand.Stop);
                break;
            case IntimacyPhase.Active:
                Note("wg-intimacy-running");
                if (view.CanClimax)
                    Warn("wg-intimacy-climax", "wg-intimacy-climax-warning", IntimacyCommand.Climax);
                if (view.CanRequestExternal)
                    Warn("wg-intimacy-external", "wg-intimacy-request-warning-contact", IntimacyCommand.RequestExternal);
                if (view.CanRequestInternal)
                    Warn("wg-intimacy-internal", "wg-intimacy-request-warning-contact", IntimacyCommand.RequestInternal);
                if (view.CanRequestPregnancy)
                    Warn("wg-intimacy-request", "wg-intimacy-request-warning", IntimacyCommand.RequestPregnancy);
                Add("wg-intimacy-stop", IntimacyCommand.Stop);
                break;
            default:
                if (!view.CanAccept)
                    Note("wg-intimacy-wait");
                else if (view.Phase is IntimacyPhase.Internal or IntimacyPhase.External)
                {
                    Note(view.Phase == IntimacyPhase.Internal ? "wg-intimacy-internal-offer" : "wg-intimacy-external-offer");
                    Warn("wg-intimacy-accept", "wg-intimacy-accept-warning-contact", IntimacyCommand.Accept);
                }
                else if (view.Phase == IntimacyPhase.Pregnancy)
                {
                    var warning = view.OfferedEggs > 0 ? "wg-intimacy-egg-confirm" : "wg-intimacy-confirm";
                    if (view.OfferedEggs > 0)
                        Note(view.OfferedEggs == 1 ? "wg-intimacy-egg-single" : "wg-intimacy-egg-offer",
                            ("chance", view.Chance), ("count", view.OfferedEggs),
                            ("minutes", view.EggDelayMinutes), ("interval", view.EggIntervalSeconds));
                    else
                        Note("wg-intimacy-pregnancy", ("chance", view.Chance));

                    if ((view.Routes & ConceptionRoute.Vaginal) != 0)
                        Warn("wg-intimacy-vaginal", warning, IntimacyCommand.Accept, ConceptionRoute.Vaginal);
                    if ((view.Routes & ConceptionRoute.Anal) != 0)
                        Warn("wg-intimacy-anal", warning, IntimacyCommand.Accept, ConceptionRoute.Anal);
                    if ((view.Routes & ConceptionRoute.Oral) != 0)
                        Warn("wg-intimacy-oral", warning, IntimacyCommand.Accept, ConceptionRoute.Oral);
                }
                else
                {
                    Note(view.Phase == IntimacyPhase.Invitation ? "wg-intimacy-invite" : "wg-intimacy-offer");
                    Add("wg-intimacy-accept", IntimacyCommand.Accept);
                }

                Add(view.CanAccept ? "wg-intimacy-decline" : "wg-intimacy-cancel",
                    view.Phase == IntimacyPhase.Invitation ? IntimacyCommand.End : IntimacyCommand.Stop);
                break;
        }
    }

    private string ActionName(string id) => _proto.Index<IntimacyActionPrototype>(id).Name;

    private void Note(string key, params (string, object)[] args)
    {
        var label = new RichTextLabel();
        label.SetMessage(Loc.GetString(key, args));
        _actions.AddChild(label);
    }

    private void Add(string key, IntimacyCommand command, string? action = null)
    {
        var request = new IntimacyRequest(Revision, command, action);
        var button = new Button { Text = Loc.GetString(key) };
        button.OnPressed += _ => _send(request);
        _actions.AddChild(button);
    }

    private void Warn(string key, string warning, IntimacyCommand command, ConceptionRoute route = ConceptionRoute.None)
    {
        var request = new IntimacyRequest(Revision, command, route: route);
        var button = new WGWarnButton { Text = Loc.GetString(key), Warning = Loc.GetString(warning) };
        button.OnConfirmed += _ => _send(request);
        _actions.AddChild(button);
    }
}
