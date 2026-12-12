namespace Content.Server._WG.Traders;

/// <summary>
/// A killable trader's memory of who hurt him. Added when he is first hurt or frightened.
/// </summary>
[RegisterComponent]
public sealed partial class TraderFleeComponent : Component
{
    /// <summary>
    /// Everyone who has hurt him. He will not trade with any of them again.
    /// </summary>
    [ViewVariables]
    public HashSet<EntityUid> Attackers = new();

    /// <summary>
    /// Whoever last hurt or frightened him. His numob wary state says whether he is still running from them.
    /// </summary>
    [ViewVariables]
    public EntityUid? Threat;
}
