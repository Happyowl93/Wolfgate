using System.Linq;
using System.Numerics;
using Content.Client._WG.FontAwesome;
using Content.Client._WG.UserInterface.Controls;
using Content.Shared._WG.CCVar;
using Content.Shared._WG.Genitals;
using Content.Shared._WG.Intimacy;
using Content.Shared.GameTicking;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Configuration;
using Robust.Shared.Prototypes;

namespace Content.Client._WG.Intimacy;

/// <summary>Show one private panel. Closing it also withdraws consent for the active session.</summary>
public sealed partial class IntimacySystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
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
    private readonly BoxContainer _actions = new() { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 6 };
    private IntimacyView? _view;

    public int Revision => _view?.Revision ?? 0;

    public IntimacyWindow(IPrototypeManager proto, Action<IntimacyRequest> send)
    {
        _proto = proto;
        _send = send;
        Title = Loc.GetString("wg-intimacy-title");
        MinSize = new Vector2(365, 345);
        SetSize = new Vector2(410, 410);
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
        var scroll = new ScrollContainer { VerticalExpand = true, HScrollEnabled = false };
        scroll.AddChild(_actions);
        page.AddChild(scroll);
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
        _stage.Text = Loc.GetString("wg-intimacy-stage", ("stage", view.PregnancyStage));
        if (_view is { } old && old.Revision == view.Revision && old.CanClimax == view.CanClimax
            && old.CanRequestPregnancy == view.CanRequestPregnancy && old.PregnancyStage == view.PregnancyStage
            && old.Choices.SequenceEqual(view.Choices))
            return;

        _view = view;
        _actions.RemoveAllChildren();
        if (view.Notice != null)
            Note(view.Notice);

        if (view.Action != null)
            Note(ActionName(view.Action));

        switch (view.Phase)
        {
            case IntimacyPhase.Idle:
                Note(view.Choices.Length == 0 ? "wg-intimacy-no-actions" : "wg-intimacy-ready");
                foreach (var id in view.Choices)
                    Add(ActionName(id), IntimacyCommand.Propose, id);

                if (view.PregnancyStage > 0 && view.Solo)
                    Warn("wg-intimacy-clear", "wg-intimacy-clear-warning", IntimacyCommand.ClearPregnancy);
                break;
            case IntimacyPhase.Active:
                Note("wg-intimacy-running");
                if (view.CanClimax)
                    Warn("wg-intimacy-climax", "wg-intimacy-climax-warning", IntimacyCommand.Climax);
                if (view.CanRequestPregnancy)
                    Warn("wg-intimacy-request", "wg-intimacy-request-warning", IntimacyCommand.RequestPregnancy);
                Add("wg-intimacy-stop", IntimacyCommand.Stop);
                break;
            default:
                if (!view.CanAccept)
                    Note("wg-intimacy-wait");
                else if (view.Phase == IntimacyPhase.Pregnancy)
                {
                    var prompt = new RichTextLabel();
                    prompt.SetMessage(Loc.GetString("wg-intimacy-pregnancy", ("chance", view.Chance)));
                    _actions.AddChild(prompt);
                    if ((view.Routes & ConceptionRoute.Vaginal) != 0)
                        Warn("wg-intimacy-vaginal", "wg-intimacy-confirm", IntimacyCommand.Accept, ConceptionRoute.Vaginal);
                    if ((view.Routes & ConceptionRoute.Anal) != 0)
                        Warn("wg-intimacy-anal", "wg-intimacy-confirm", IntimacyCommand.Accept, ConceptionRoute.Anal);
                    if ((view.Routes & ConceptionRoute.Oral) != 0)
                        Warn("wg-intimacy-oral", "wg-intimacy-confirm", IntimacyCommand.Accept, ConceptionRoute.Oral);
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

    private void Note(string key)
    {
        var label = new RichTextLabel();
        label.SetMessage(Loc.GetString(key));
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
