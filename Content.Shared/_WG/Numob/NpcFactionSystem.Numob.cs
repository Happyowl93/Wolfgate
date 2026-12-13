using Content.Shared.NPC.Components;
using Content.Shared.NPC.Prototypes;
using Robust.Shared.Prototypes;

namespace Content.Shared.NPC.Systems;

public sealed partial class NpcFactionSystem
{
    /// <summary>
    /// Adds factions to the entity's own friendly and hostile lists and rebuilds its cached sets.
    /// The factions that were not listed before go into the two result lists.
    /// </summary>
    public void WgAddRelations(
        Entity<NpcFactionMemberComponent> ent,
        HashSet<ProtoId<NpcFactionPrototype>> friendly,
        HashSet<ProtoId<NpcFactionPrototype>> hostile,
        List<ProtoId<NpcFactionPrototype>> addedFriendly,
        List<ProtoId<NpcFactionPrototype>> addedHostile)
    {
        foreach (var faction in friendly)
        {
            ent.Comp.AddFriendlyFactions ??= new HashSet<ProtoId<NpcFactionPrototype>>();
            if (ent.Comp.AddFriendlyFactions.Add(faction))
                addedFriendly.Add(faction);
        }

        foreach (var faction in hostile)
        {
            ent.Comp.AddHostileFactions ??= new HashSet<ProtoId<NpcFactionPrototype>>();
            if (ent.Comp.AddHostileFactions.Add(faction))
                addedHostile.Add(faction);
        }

        RefreshFactions(ent);
    }

    /// <summary>
    /// Takes factions out of the entity's own friendly and hostile lists and rebuilds its cached sets.
    /// </summary>
    public void WgRemoveRelations(
        Entity<NpcFactionMemberComponent> ent,
        List<ProtoId<NpcFactionPrototype>> friendly,
        List<ProtoId<NpcFactionPrototype>> hostile)
    {
        foreach (var faction in friendly)
        {
            ent.Comp.AddFriendlyFactions?.Remove(faction);
        }

        foreach (var faction in hostile)
        {
            ent.Comp.AddHostileFactions?.Remove(faction);
        }

        RefreshFactions(ent);
    }
}
