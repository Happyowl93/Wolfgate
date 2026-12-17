using Robust.Shared.Serialization;

namespace Content.Shared._WG.Liquids;

/// <summary>One sparse 16 by 16 snapshot. A missing cell has reverted to ordinary terrain.</summary>
[Serializable, NetSerializable]
public sealed class WGLiquidChunkMessage : EntityEventArgs
{
    public NetEntity Grid;
    public Vector2i Chunk;
    public Dictionary<byte, WGLiquidColumn> Cells = new();
}

/// <summary>Request a new snapshot when a grid re-enters client visibility.</summary>
[Serializable, NetSerializable]
public sealed class WGLiquidResyncMessage : EntityEventArgs
{
    public NetEntity Grid;
}

/// <summary>One splash cue per hull entering open water.</summary>
[Serializable, NetSerializable]
public sealed class WGSplashdownEvent : EntityEventArgs
{
    public NetEntity Map;
    public System.Numerics.Vector2 Centre;
    public float Radius;
}
