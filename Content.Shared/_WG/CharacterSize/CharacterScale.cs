using Content.Shared._WG.BodyRig;

namespace Content.Shared._WG.CharacterSize;

/// <summary>Profile scale limits shared by the editor, preview and server.</summary>
public static class CharacterScale
{
    /// <summary>Neither slider can shrink a sprite below its original minimum.</summary>
    public const float Minimum = 0.8f;

    /// <summary>Scale the entire frame, including transparent padding, up to 64 pixels.</summary>
    public static float Maximum(int canvas) => (float) BodyRigRules.MaxCanvas / canvas;

    /// <summary>Allow a fifth of the height setting in either direction within the frame limits.</summary>
    public static (float Min, float Max) WidthRange(float height, int canvas)
    {
        return (Math.Max(Minimum, height * 0.8f), Math.Min(Maximum(canvas), height * 1.2f));
    }

    /// <summary>Apply the height limit first so the width range is always valid.</summary>
    public static (float Width, float Height) Clamp(float width, float height, int canvas = BodyRigRules.FrameSize)
    {
        height = Math.Clamp(ValidOrDefault(height), Minimum, Maximum(canvas));
        var range = WidthRange(height, canvas);
        return (Math.Clamp(ValidOrDefault(width), range.Min, range.Max), height);
    }

    private static float ValidOrDefault(float value) => float.IsFinite(value) && value > 0.005f ? value : 1f;
}
