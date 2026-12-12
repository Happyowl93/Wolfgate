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

    /// <summary>Gives the mob AI to members that run a convert root task.</summary>
    [DataField]
    public bool Convert;

    /// <summary>Members whose prototype is or inherits one of these keep their stock AI.</summary>
    [DataField]
    public List<string> Exclude = new();

    /// <summary>Root tasks this family may replace on top of the mobConvertRoots lists.</summary>
    [DataField]
    public List<ProtoId<HTNCompoundPrototype>> Roots = new();

    /// <summary>Traits every member gets.</summary>
    [DataField]
    public List<ProtoId<MobTraitPrototype>> Traits = new();

    /// <summary>
    /// The HTN root task members run, listing the subtrees the family uses in priority order. Null runs
    /// <c>WGNumobCompound</c>. Every branch of it must be one the family's traits can run.
    /// </summary>
    [DataField]
    public ProtoId<HTNCompoundPrototype>? Root;

    /// <summary>Members run numob even with <c>wg.npc.numob</c> off, as their root has nothing else to fight with.</summary>
    [DataField]
    public bool Always;

    /// <summary>The numob demo's mob swap leaves members in place, as another module spawns and owns them.</summary>
    [DataField]
    public bool DemoKeep;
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
