namespace Content.Server._WG.Numob;

/// <summary>WIP. How hard numob mobs are: from the mob, its grid or its map, else the difficulty cvar.</summary>
[RegisterComponent]
public sealed partial class MobDifficultyComponent : Component
{
    /// <summary>Scales the mob's settings toward harder. 1 is normal, higher is harder.</summary>
    [DataField]
    public float Difficulty = 1f;
}
