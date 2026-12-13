namespace Content.Server._WG.Numob;

/// <summary>Makes a patrolling mob pick the reachable area that no mob of its grid has walked for longest.</summary>
[RegisterComponent]
public sealed partial class MobPatrolComponent : Component
{
    /// <summary>Side of a square patrol area, in tiles.</summary>
    [DataField]
    public int AreaSize = 6;

    /// <summary>Most areas the grid remembers. The oldest is dropped past this.</summary>
    [DataField]
    public int MaxAreas = 64;
}
