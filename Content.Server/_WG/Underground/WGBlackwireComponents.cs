namespace Content.Server._WG.Underground;

/// <summary>Single-use reader sold by Rook.</summary>
[RegisterComponent]
public sealed partial class WGBlackwireSkimmerComponent : Component;

/// <summary>Only the original token can release its matching reserve.</summary>
[RegisterComponent]
public sealed partial class WGBlackwireTokenComponent : Component;
