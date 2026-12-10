namespace Content.Server._WG.Numob;

// TODO: incomplete, see the Todo section in Docs/_WG/Numob/README.md.
/// <summary>Makes a patrolling mob pick the reachable area it visited longest ago.</summary>
[RegisterComponent]
public sealed partial class MobPatrolComponent : Component
{
    /// <summary>Side of a square patrol area, in tiles.</summary>
    [DataField]
    public int AreaSize = 6;

    /// <summary>Most areas remembered. The oldest is dropped past this.</summary>
    [DataField]
    public int MaxAreas = 64;

    /// <summary>When the mob last visited each area.</summary>
    [ViewVariables]
    public Dictionary<Vector2i, TimeSpan> Visited = new();
}
