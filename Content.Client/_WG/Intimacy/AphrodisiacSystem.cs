using System.Numerics;
using Content.Client._WG.DisplayOptions;
using Robust.Client.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Player;
using Content.Shared._WG.CCVar;
using Content.Shared._WG.Intimacy;
using Content.Shared.GameTicking;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Configuration;
using Robust.Shared.Timing;

namespace Content.Client._WG.Intimacy;

/// <summary>A private, dismissible choice for the drinker, independent of any partner's panel.</summary>
public sealed partial class AphrodisiacSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IGameTiming _timing = default!;

    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private SharedAudioSystem _audio = default!;

    [Dependency] private WGWorldEffectsSystem _worldEffects = default!;
    [Dependency] private IPlayerManager _player = default!;
    private EntityUid? _owner;
    private float _strength;
    private TimeSpan _started;

    private DefaultWindow? _window;
    private Label? _countdown;
    private AphrodisiacView? _view;
    private int _seconds;

    public override void Initialize()
    {
        base.Initialize();
        _worldEffects.Collect += Collect;
        SubscribeNetworkEvent<AphrodisiacView>(OnView);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => Close());
        Subs.CVar(_cfg, WolfgateCVars.AphrodisiacsEnabled, OnFlag);
        Subs.CVar(_cfg, WolfgateCVars.IntimacyEnabled, OnFlag);
        Subs.CVar(_cfg, WolfgateCVars.NsfwEnabled, OnFlag);
        Subs.CVar(_cfg, WolfgateCVars.AnatomyEnabled, OnFlag);
    }

    private void OnFlag(bool enabled)
    {
        if (!enabled)
            Close();
    }

    public override void Shutdown()
    {
        _worldEffects.Collect -= Collect;
        Close();
        base.Shutdown();
    }

    private void Close()
    {
        var window = _window;
        _window = null;
        _view = null;
        _owner = null;
        _strength = 0f;
        _countdown = null;
        window?.Close();
    }

    private void OnView(AphrodisiacView view)
    {
        Close();
        if (view.Choices == Aphrodisiac.None || !WolfgateCVars.AllowsAphrodisiacs(_cfg)
            || view.Deadline <= _timing.CurTime)
            return;

        _owner = _player.LocalEntity;
        _started = _timing.CurTime;
        _view = view;
        var both = view.Choices == (Aphrodisiac.Roseglow | Aphrodisiac.Sunbright);
        var window = new DefaultWindow
        {
            Name = "AphrodisiacWindow",
            Title = Loc.GetString(view.Active ? "wg-intimacy-drink-active" : "wg-intimacy-drink-offer"),
            SetSize = new Vector2(430, both ? 305 : 225),
            Resizable = false,
        };
        _window = window;
        window.OnClose += () =>
        {
            if (_window != window)
                return;
            Close();
            RaiseNetworkEvent(new AphrodisiacReply(view.Token, Aphrodisiac.None));
        };

        var body = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 8 };
        var buttons = new BoxContainer { SeparationOverride = 5 };
        _countdown = new Label { Modulate = Color.FromHex("#7DD8BF") };
        body.AddChild(_countdown);
        _seconds = -1;
        UpdateCountdown();
        foreach (var choice in new[] { Aphrodisiac.Roseglow, Aphrodisiac.Sunbright })
        {
            if ((view.Choices & choice) == 0)
                continue;

            var rose = choice == Aphrodisiac.Roseglow;
            var tier = rose ? view.RoseTier : view.SunTier;
            var grade = tier switch { 0 => "low", 1 => "medium", _ => "high" };
            body.AddChild(new Label { Text = Loc.GetString($"wg-intimacy-dose-{grade}"),
                Modulate = Color.FromHex(rose ? "#FFA4BF" : "#FFCE83") });
            if (view.Active)
            {
                _strength = _proto.Index(AphrodisiacView.Profile).Tiers[tier].Overlay;
                _audio.PlayGlobal(new SoundPathSpecifier("/Audio/Effects/Fluids/glug.ogg"), Filter.Local(), false,
                    AudioParams.Default.WithVolume(-15f).WithPitchScale(1.05f - 0.1f * tier));
            }

            var description = new RichTextLabel { VerticalExpand = true };
            description.SetMessage(rose
                ? Loc.GetString("wg-intimacy-drink-rose", ("gain", AphrodisiacView.Gain(tier)))
                : Loc.GetString("wg-intimacy-drink-sun", ("bonus", AphrodisiacView.Bonus(tier))));
            body.AddChild(description);
            if (view.Active)
                continue;

            var accept = new Button
            {
                Name = $"Accept{choice}",
                Text = Loc.GetString(rose ? "wg-intimacy-drink-accept-rose" : "wg-intimacy-drink-accept-sun"),
                Modulate = Color.FromHex(rose ? "#FFA4BF" : "#FFCE83"),
                HorizontalExpand = true,
            };
            accept.OnPressed += _ =>
            {
                accept.Disabled = true;
                RaiseNetworkEvent(new AphrodisiacReply(view.Token, choice));
            };
            buttons.AddChild(accept);
        }

        var cancel = new Button
        {
            Name = "DeclineDrink",
            Text = Loc.GetString(view.Active ? "wg-intimacy-drink-stop" : "wg-intimacy-decline"),
            HorizontalExpand = true,
        };
        cancel.OnPressed += _ => window.Close();
        buttons.AddChild(cancel);
        body.AddChild(buttons);
        window.Contents.AddChild(body);
        window.OpenCentered();
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);
        if (_view != null && _owner != _player.LocalEntity)
            Close();
        else if (_view != null)
            UpdateCountdown();
    }

    /// <summary>Rose lifts the midtones and edges. Sunbright catches lit surfaces in gold.</summary>
    private void Collect(EntityUid owner, ref WGWorldEffects effects)
    {
        if (_owner != owner || _view is not { Active: true } view || !WolfgateCVars.AllowsAphrodisiacs(_cfg)
            || !_cfg.GetCVar(InteractionPreferences.ScreenEffects))
            return;

        var now = _timing.CurTime;
        var fade = Math.Min((now - _started).TotalSeconds, (view.Deadline - now).TotalSeconds);
        var dose = _strength * (float) Math.Clamp(fade, 0, 1);
        if (view.Choices == Aphrodisiac.Roseglow)
        {
            effects.Grade(0f, new Vector3(0.27f, 0.025f, 0.12f) * dose, Vector3.Zero);
            effects.TintEdges(dose, new Vector3(0.39f, 0.03f, 0.13f) * dose);
        }
        else if (view.Choices == Aphrodisiac.Sunbright)
        {
            effects.Grade(0.44f * dose, new Vector3(0.07f, 0.042f, 0f) * dose,
                new Vector3(0.66f, 0.34f, 0.045f) * dose);
        }
    }

    private void UpdateCountdown()
    {
        if (_view == null || _countdown == null)
            return;

        var remaining = (int) Math.Ceiling((_view.Deadline - _timing.CurTime).TotalSeconds);
        if (remaining <= 0)
        {
            Close();
            return;
        }
        if (remaining == _seconds)
            return;

        _seconds = remaining;
        _countdown.Text = Loc.GetString(_view.Active ? "wg-intimacy-drink-remaining" : "wg-intimacy-drink-timeout",
            ("seconds", remaining));
    }
}
