using Content.Shared._WG.BodyRig;

namespace Content.Tests._WG.BodyRig;

/// <summary>Tests aren't sandboxed, so they read pixels by index, as the server does.</summary>
public static class BodyRigTestPixels
{
    public static readonly BodyRigCodec.PixelReader Read = Content.Server._WG.BodyRig.BodyRigPixels.Read;
}
