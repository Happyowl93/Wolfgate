using System.Linq;
using Content.Shared._WG.BioAugments;

namespace Content.Shared.Preferences;

public sealed partial class HumanoidCharacterProfile
{
    /// <summary>Genetic mutations and internal reserve as last saved by the server.</summary>
    [DataField] public string BioAugments { get; set; } = "";

    private int _bankedGoo;

    /// <summary>Whole doses banked separately from the internal reserve, with the same cap.</summary>
    [DataField]
    public int BankedGoo
    {
        get => _bankedGoo;
        set => _bankedGoo = Math.Clamp(value, 0, WGBioReserve.MaxDoses);
    }

    /// <summary>Requested stage changes on the next save. Zero removes a mutation.</summary>
    [DataField] public Dictionary<string, int> BioOrder { get; set; } = new();

    /// <summary>Whole doses to transfer after the stage changes.</summary>
    [DataField] public int BioRefill { get; set; }

    /// <summary>Copy a pending creator order without changing any saved balances.</summary>
    public HumanoidCharacterProfile WithBioOrder(Dictionary<string, int> order, int refill) =>
        new(this) { BioOrder = new(order), BioRefill = refill };

    /// <summary>Replace the settled state and discard the pending order.</summary>
    public HumanoidCharacterProfile WithBioAugments(string state, int? bank = null) =>
        new(this) { BioAugments = state, BankedGoo = bank ?? BankedGoo, BioOrder = new(), BioRefill = 0 };

    private void CopyBio(HumanoidCharacterProfile other)
    {
        BioAugments = other.BioAugments;
        BankedGoo = other.BankedGoo;
        BioOrder = new(other.BioOrder);
        BioRefill = other.BioRefill;
    }

    private bool BioEqual(HumanoidCharacterProfile other) =>
        BioAugments == other.BioAugments && BankedGoo == other.BankedGoo && BioRefill == other.BioRefill
        && BioOrder.Count == other.BioOrder.Count
        && BioOrder.All(p => other.BioOrder.TryGetValue(p.Key, out var value) && value == p.Value);
}
