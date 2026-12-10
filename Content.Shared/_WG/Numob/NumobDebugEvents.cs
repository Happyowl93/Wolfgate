using Robust.Shared.Serialization;

namespace Content.Shared._WG.Numob;

/// <summary>Client asks the server to start or stop sending mob AI debug text.</summary>
[Serializable, NetSerializable]
public sealed class RequestNumobDebugMessage : EntityEventArgs
{
    /// <summary>Whether the client wants the text.</summary>
    public bool Enabled;
}

/// <summary>Server sends the debug text for each mob near the client.</summary>
[Serializable, NetSerializable]
public sealed class NumobDebugMessage : EntityEventArgs
{
    /// <summary>Debug text per mob.</summary>
    public Dictionary<NetEntity, string> Text = new();
}
