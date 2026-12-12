using Content.Shared.Whitelist;
using Robust.Shared.Prototypes;

namespace Content.Server._WG.Numob;

/// <summary>
/// A kind of place mobs know on their grid and go to when in need, such as a seat, a vending machine, an air supply or
/// an armory. An anchored entity that passes <see cref="Whitelist"/> is one, and so is any entity marked with the kind
/// in its <see cref="MobPlaceComponent"/>.
/// </summary>
[Prototype("mobPlaceKind")]
public sealed partial class MobPlaceKindPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    /// <summary>Anchored entities that count as this kind of place without a mark. Null: only marked ones.</summary>
    [DataField]
    public EntityWhitelist? Whitelist;

    /// <summary>How long a grid's list of these places is kept before it is looked up again.</summary>
    [DataField]
    public TimeSpan Refresh = TimeSpan.FromSeconds(30);
}
