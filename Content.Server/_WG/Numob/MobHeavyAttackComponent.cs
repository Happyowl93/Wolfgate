namespace Content.Server._WG.Numob;

/// <summary>Lets a mob in melee wind up heavy attacks.</summary>
[RegisterComponent]
public sealed partial class MobHeavyAttackComponent : Component
{
    /// <summary>Chance to start a heavy attack each time the cooldown ends with the target in reach.</summary>
    [DataField]
    public float Chance = 0.3f;

    /// <summary>The chance used against a guarding target.</summary>
    [DataField]
    public float GuardChance = 0.7f;

    /// <summary>Wait between heavy attack rolls.</summary>
    [DataField]
    public TimeSpan Cooldown = TimeSpan.FromSeconds(4);

    /// <summary>Earliest time of the next heavy attack roll.</summary>
    [ViewVariables]
    public TimeSpan NextTry;
}
