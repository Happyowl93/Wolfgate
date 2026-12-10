using Content.Shared.Whitelist;

namespace Content.Server._WG.Numob;

// TODO: incomplete, see the Todo section in Docs/_WG/Numob/README.md.
/// <summary>Makes a calm mob wander between spots that pass the whitelist.</summary>
[RegisterComponent]
public sealed partial class MobHauntComponent : Component
{
    /// <summary>Which entities count as spots to haunt.</summary>
    [DataField(required: true)]
    public EntityWhitelist Whitelist = new();

    /// <summary>How far from the mob a spot may be.</summary>
    [DataField]
    public float Range = 12f;

    /// <summary>How long after last seeing a hostile the mob starts haunting again.</summary>
    [DataField]
    public TimeSpan CalmTime = TimeSpan.FromSeconds(60);
}
