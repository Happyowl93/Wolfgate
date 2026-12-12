namespace Content.Server._WG.Numob;

/// <summary>
/// Puts the mob's candidate hostiles through <see cref="MobJudgeHostileEvent"/> each sense pass, for a mob whose modules
/// add rules of engagement, such as NPC crew.
/// </summary>
[RegisterComponent]
public sealed partial class MobRulesComponent : Component;
