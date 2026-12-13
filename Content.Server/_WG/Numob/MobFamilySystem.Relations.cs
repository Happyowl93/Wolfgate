using Content.Shared.NPC.Components;
using Content.Shared.NPC.Prototypes;
using Robust.Shared.Prototypes;

namespace Content.Server._WG.Numob;

public sealed partial class MobFamilySystem
{
    private readonly Dictionary<string, MobRelations> _relations = new();

    /// <summary>
    /// Turns each family's hostileTo and alliedTo into faction lists, and logs the ones that can't work.
    /// </summary>
    private void LoadRelations()
    {
        _relations.Clear();

        foreach (var family in _families)
        {
            if (family.HostileTo.Count == 0 && family.AlliedTo.Count == 0)
                continue;

            var relations = new MobRelations();
            Collect(family, family.AlliedTo, relations.Friendly);
            Collect(family, family.HostileTo, relations.Hostile);

            foreach (var faction in relations.Hostile)
            {
                if (relations.Friendly.Contains(faction))
                    Log.Error($"Mob family {family.ID} is both hostile and allied to the faction {faction}. It is treated as allied.");
                else if (IsFriendlyTo(family, faction))
                    Log.Error($"Mob family {family.ID} is hostile to the faction {faction}, which its own factions are friendly to. It stays friendly.");
            }

            _relations[family.ID] = relations;
        }
    }

    /// <summary>Adds the factions of the listed families to a set.</summary>
    private void Collect(
        MobFamilyPrototype family,
        List<ProtoId<MobFamilyPrototype>> listed,
        HashSet<ProtoId<NpcFactionPrototype>> factions)
    {
        foreach (var id in listed)
        {
            if (!_proto.TryIndex(id, out var other))
            {
                Log.Error($"Mob family {family.ID} names the family {id}, which does not exist.");
                continue;
            }

            if (other.Factions.Count == 0)
            {
                Log.Error($"Mob family {family.ID} names the family {id}, which lists no factions, so the relation does nothing.");
                continue;
            }

            factions.UnionWith(other.Factions);
        }
    }

    /// <summary>Whether one of the family's own factions is the given faction or friendly to it.</summary>
    private bool IsFriendlyTo(MobFamilyPrototype family, ProtoId<NpcFactionPrototype> faction)
    {
        foreach (var own in family.Factions)
        {
            if (own == faction || _proto.TryIndex(own, out var data) && data.Friendly.Contains(faction))
                return true;
        }

        return false;
    }

    /// <summary>Writes the family's relations into the mob's own friendly and hostile factions.</summary>
    public void ApplyRelations(Entity<NumobComponent> ent, MobFamilyPrototype? family)
    {
        if (family == null
            || !_relations.TryGetValue(family.ID, out var relations)
            || !TryComp<NpcFactionMemberComponent>(ent, out var member))
        {
            return;
        }

        _faction.WgAddRelations(
            (ent.Owner, member),
            relations.Friendly,
            relations.Hostile,
            ent.Comp.RelationFriendly,
            ent.Comp.RelationHostile);
    }

    /// <summary>Takes the family's relations out of the mob's own friendly and hostile factions.</summary>
    public void RemoveRelations(Entity<NumobComponent> ent)
    {
        if (ent.Comp.RelationFriendly.Count == 0 && ent.Comp.RelationHostile.Count == 0)
            return;

        if (TryComp<NpcFactionMemberComponent>(ent, out var member))
            _faction.WgRemoveRelations((ent.Owner, member), ent.Comp.RelationFriendly, ent.Comp.RelationHostile);

        ent.Comp.RelationFriendly.Clear();
        ent.Comp.RelationHostile.Clear();
    }

    private sealed class MobRelations
    {
        public readonly HashSet<ProtoId<NpcFactionPrototype>> Friendly = new();
        public readonly HashSet<ProtoId<NpcFactionPrototype>> Hostile = new();
    }
}
