namespace Content.Server._WG.Numob;

/// <summary>
/// Makes a calm mob walk a patrol whose points a module gives through <see cref="MobPatrolPointsEvent"/>, such as a
/// crewman's round. With no module giving points, the mob does not patrol.
/// </summary>
[RegisterComponent]
public sealed partial class MobPatrolComponent : Component;
