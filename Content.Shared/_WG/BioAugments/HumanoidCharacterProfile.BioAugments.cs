using System.Linq;
using Content.Shared._WG.BioAugments;

namespace Content.Shared.Preferences;

public sealed partial class HumanoidCharacterProfile
{
    /// <summary>Server-owned DNA. Serum and metabolic timers stay on the deployed body.</summary>
    [DataField] public string BioAugments { get; set; } = "";

    private int _bankedGoo;

    /// <summary>Whole doses of black goo banked for xenonid mutations.</summary>
    [DataField]
    public int BankedGoo
    {
        get => _bankedGoo;
        set => _bankedGoo = Math.Clamp(value, 0, WGBioOrder.BankCapacity);
    }

    private int _bankedIchor;
    private int _bankedExtract;

    /// <summary>Whole units of progenitor ichor held by this slot.</summary>
    [DataField]
    public int BankedIchor
    {
        get => _bankedIchor;
        set => _bankedIchor = Math.Clamp(value, 0, WGBioOrder.BankCapacity);
    }

    /// <summary>Whole units of Avatar nucleus extract held by this slot.</summary>
    [DataField]
    public int BankedExtract
    {
        get => _bankedExtract;
        set => _bankedExtract = Math.Clamp(value, 0, WGBioOrder.BankCapacity);
    }

    /// <summary>Requested stage changes on the next save. Zero removes a mutation.</summary>
    [DataField] public Dictionary<string, int> BioOrder { get; set; } = new();

    /// <summary>Copy a pending creator order without changing any saved balances.</summary>
    public HumanoidCharacterProfile WithBioOrder(Dictionary<string, int> order) =>
        new(this) { BioOrder = new(order) };

    /// <summary>Replace the settled state and discard the pending order.</summary>
    public HumanoidCharacterProfile WithBioAugments(string state, int? bank = null,
        int? ichor = null, int? extract = null) =>
        new(this)
        {
            BioAugments = state,
            BankedGoo = bank ?? BankedGoo,
            BankedIchor = ichor ?? BankedIchor,
            BankedExtract = extract ?? BankedExtract,
            BioOrder = new(),
        };

    private void CopyBio(HumanoidCharacterProfile other)
    {
        BioAugments = other.BioAugments;
        BankedGoo = other.BankedGoo;
        BankedIchor = other.BankedIchor;
        BankedExtract = other.BankedExtract;
        BioOrder = new(other.BioOrder);
    }

    private bool BioEqual(HumanoidCharacterProfile other) =>
        BioAugments == other.BioAugments && BankedGoo == other.BankedGoo
        && BankedIchor == other.BankedIchor && BankedExtract == other.BankedExtract
        && BioOrder.Count == other.BioOrder.Count
        && BioOrder.All(p => other.BioOrder.TryGetValue(p.Key, out var value) && value == p.Value);
}
