using Content.Server.NPC.HTN;
using Content.Shared.NPC.Prototypes;
using Content.Shared.Whitelist;
using Robust.Shared.Prototypes;

namespace Content.Server._WG.Numob;

/// <summary>A group of mobs, matched by faction, parent prototype or whitelist, that shares a set of traits.</summary>
[Prototype]
public sealed partial class MobFamilyPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    /// <summary>What the family covers, for people reading the prototypes. No code reads it.</summary>
    [DataField(required: true)]
    public string Desc = string.Empty;

    /// <summary>When several families match a mob, the highest priority wins.</summary>
    [DataField]
    public int Priority;

    /// <summary>Matches mobs in any of these factions.</summary>
    [DataField]
    public List<ProtoId<NpcFactionPrototype>> Factions = new();

    /// <summary>Matches mobs whose prototype is or inherits one of these.</summary>
    [DataField]
    public List<string> Parents = new();

    /// <summary>Matches mobs that pass this whitelist.</summary>
    [DataField]
    public EntityWhitelist? Whitelist;

    /// <summary>Gives numob to members that run a convert root task.</summary>
    [DataField]
    public bool Convert;

    /// <summary>Members whose prototype is or inherits one of these keep their original root task.</summary>
    [DataField]
    public List<string> Exclude = new();

    /// <summary>Root tasks this family may replace on top of the mobConvertRoots lists.</summary>
    [DataField]
    public List<ProtoId<HTNCompoundPrototype>> Roots = new();

    /// <summary>Traits every member gets.</summary>
    [DataField]
    public List<ProtoId<MobTraitPrototype>> Traits = new();

    /// <summary>Families whose factions every member fights. One-way, and a friendly faction stays friendly.</summary>
    [DataField]
    public List<ProtoId<MobFamilyPrototype>> HostileTo = new();

    /// <summary>
    /// Families whose factions every member treats as allies, even when the factions are hostile. One-way.
    /// </summary>
    [DataField]
    public List<ProtoId<MobFamilyPrototype>> AlliedTo = new();
}

/// <summary>A list of root tasks that any converting family may replace.</summary>
[Prototype]
public sealed partial class MobConvertRootsPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    /// <summary>The HTN root tasks a converting family may replace.</summary>
    [DataField(required: true)]
    public List<ProtoId<HTNCompoundPrototype>> Roots = new();
}
