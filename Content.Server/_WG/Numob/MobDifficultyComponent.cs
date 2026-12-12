namespace Content.Server._WG.Numob;

/// <summary>
/// How hard numob mobs are: from the mob, its grid or its map, else the difficulty cvar. The one scale over every mob's
/// numbers, applied after its traits set them (a crewman's skill is a trait), so nothing else scales the same fields.
/// </summary>
[RegisterComponent]
public sealed partial class MobDifficultyComponent : Component
{
    /// <summary>Scales the mob's settings toward harder. 1 is normal, higher is harder.</summary>
    [DataField]
    public float Difficulty = 1f;
}
