using Content.Shared.DoAfter;
using Robust.Shared.Serialization;

namespace Content.Shared._WG.Contracts;

/// <summary>Finish extracting a token from a held PDA.</summary>
[Serializable, NetSerializable]
public sealed partial class WGSkimDoAfterEvent : SimpleDoAfterEvent;

/// <summary>Finish presenting a token to Rook.</summary>
[Serializable, NetSerializable]
public sealed partial class WGLaunderDoAfterEvent : SimpleDoAfterEvent;
