namespace Content.Server._WG.Numob;

/// <summary>
/// Marks a mob another module runs numob for, such as NpcCrew. That module drives the mob's walk input and owns its
/// spawning, so numob's search walk and the numob demo's mob swap leave it alone.
/// </summary>
[RegisterComponent]
public sealed partial class NumobHostedComponent : Component;
