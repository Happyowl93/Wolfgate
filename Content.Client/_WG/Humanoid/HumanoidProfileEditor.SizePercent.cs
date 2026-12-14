using System.Globalization;
using Content.Client._WG.BodyRig;
using Content.Shared._WG.BodyRig;
using Content.Shared._WG.CharacterSize;
using Robust.Client.UserInterface.Controls;

namespace Content.Client.Lobby.UI;

/// <summary>A typed percentage beside the height and width sliders, kept in step with them both ways.</summary>
public sealed partial class HumanoidProfileEditor
{
    private bool _syncingSize;

    private void InitializeSizePercent()
    {
        UpdateSizeControls();
        _bodyRigStats.BodyReceived += UpdateSizeControls;
        BindPercent(HeightSlider, HeightPercent);
        BindPercent(WidthSlider, WidthPercent);
    }

    /// <summary>Set both controls together so a range change cannot overwrite a newly loaded profile.</summary>
    private void UpdateSizeControls()
    {
        var canvas = BodyRigRules.FrameSize;
        if (Profile?.BodyRig is { } hash && _cfgManager.GetCVar(BodyRigCVars.Enabled)
            && _entManager.System<BodyRigSystem>().TryGetBody(hash, out var rig))
            canvas = rig.Canvas;

        var appearance = Profile?.Appearance;
        var scale = CharacterScale.Clamp(appearance?.Width ?? WidthSlider.Value, appearance?.Height ?? HeightSlider.Value, canvas);
        var range = CharacterScale.WidthRange(scale.Height, canvas);
        _syncingSize = true;
        try
        {
            HeightSlider.MinValue = CharacterScale.Minimum;
            HeightSlider.MaxValue = CharacterScale.Maximum(canvas);
            HeightSlider.Value = scale.Height;
            // Expand before shrinking so the two ranges need not intersect.
            WidthSlider.MinValue = CharacterScale.Minimum;
            WidthSlider.MaxValue = range.Max;
            WidthSlider.MinValue = range.Min;
            WidthSlider.Value = scale.Width;
        }
        finally
        {
            _syncingSize = false;
        }

        if (Profile != null && appearance != null && (appearance.Width, appearance.Height) != scale)
            Profile = Profile.WithCharacterAppearance(appearance.WithHeight(scale.Height).WithWidth(scale.Width));
    }

    private static void BindPercent(Slider slider, LineEdit edit)
    {
        edit.Text = Percent(slider.Value);
        slider.OnValueChanged += _ => edit.Text = Percent(slider.Value);
        edit.OnTextEntered += _ => Apply(slider, edit);
        edit.OnFocusExit += _ => Apply(slider, edit);
    }

    /// <summary>
    /// Sets the slider from typed text, rounded to a whole percent and clamped to its range; text that isn't a finite
    /// number is put back.
    /// </summary>
    private static void Apply(Slider slider, LineEdit edit)
    {
        var text = edit.Text.Trim().TrimEnd('%').Trim();
        if (float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var percent) && float.IsFinite(percent))
            slider.Value = Math.Clamp(MathF.Round(percent) / 100f, slider.MinValue, slider.MaxValue);

        edit.Text = Percent(slider.Value);
    }

    private static string Percent(float value)
    {
        return MathF.Round(value * 100f).ToString(CultureInfo.InvariantCulture);
    }
}
