using Content.Server.NPC.HTN;
using Robust.Shared.Prototypes;

namespace Content.Server._WG.Numob;

/// <summary>
/// Puts the subtrees traits list under <see cref="MobTraitPrototype.Slots"/> into the slot compounds of the shared
/// layers, so a trait adds behaviour without a family writing its own root. A slot branch runs only for a mob whose
/// components its nodes require, which a trait's own components give.
/// </summary>
public sealed class MobTraitSlotSystem : EntitySystem
{
    [Dependency] private IPrototypeManager _proto = default!;

    /// <summary>The branches put into each slot compound, so a reload can take them out again.</summary>
    private readonly Dictionary<HTNCompoundPrototype, List<HTNBranch>> _added = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<PrototypesReloadedEventArgs>(OnPrototypesReloaded);
        Fill();
    }

    private void OnPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
        if (args.WasModified<MobTraitPrototype>() || args.WasModified<HTNCompoundPrototype>())
            Fill();
    }

    /// <summary>Rebuilds every slot compound from the traits.</summary>
    public void Fill()
    {
        foreach (var (compound, branches) in _added)
        {
            foreach (var branch in branches)
            {
                compound.Branches.Remove(branch);
            }
        }

        _added.Clear();

        var traits = new List<MobTraitPrototype>();
        foreach (var trait in _proto.EnumeratePrototypes<MobTraitPrototype>())
        {
            if (!trait.Abstract && trait.Slots.Count > 0)
                traits.Add(trait);
        }

        traits.Sort((a, b) => a.Layer != b.Layer ? a.Layer.CompareTo(b.Layer) : string.CompareOrdinal(a.ID, b.ID));

        foreach (var trait in traits)
        {
            foreach (var (slot, subtrees) in trait.Slots)
            {
                if (!_proto.TryIndex<HTNCompoundPrototype>(slot, out var compound))
                {
                    Log.Error($"Mob trait {trait.ID} fills the slot {slot}, which is not an htnCompound.");
                    continue;
                }

                foreach (var subtree in subtrees)
                {
                    if (!_proto.HasIndex<HTNCompoundPrototype>(subtree))
                    {
                        Log.Error($"Mob trait {trait.ID} puts {subtree} in the slot {slot}, which is not an htnCompound.");
                        continue;
                    }

                    if (HasSubtree(compound, subtree))
                        continue;

                    var branch = new HTNBranch { Tasks = new List<HTNTask> { new HTNCompoundTask { Task = subtree } } };
                    compound.Branches.Add(branch);
                    if (!_added.TryGetValue(compound, out var list))
                        _added[compound] = list = new List<HTNBranch>();
                    list.Add(branch);
                }
            }
        }
    }

    /// <summary>Whether the compound already has a branch that only runs the subtree.</summary>
    private static bool HasSubtree(HTNCompoundPrototype compound, string subtree)
    {
        foreach (var branch in compound.Branches)
        {
            if (branch.Preconditions.Count == 0
                && branch.Tasks.Count == 1
                && branch.Tasks[0] is HTNCompoundTask task
                && task.Task == subtree)
                return true;
        }

        return false;
    }
}
