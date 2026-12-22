using System.Linq;
using Content.Shared._WG.InnateOrgans;
using Robust.Shared.Configuration;
using Robust.Shared.Prototypes;

namespace Content.Shared.Preferences;

public sealed partial class HumanoidCharacterProfile
{
    /// <summary>The organs picked for this character on top of or in place of its species' own. Never changed in place.</summary>
    [DataField]
    public List<WGOrganPick> InnateOrgans { get; set; } = new();

    public HumanoidCharacterProfile WithInnateOrgans(IEnumerable<WGOrganPick> organs)
    {
        return new(this) { InnateOrgans = organs.ToList() };
    }

    private void EnsureInnateOrgansValid(IPrototypeManager proto, IComponentFactory factory, IConfigurationManager cfg)
    {
        InnateOrgans = InnateOrganRules.Validate(InnateOrgans,
            InnateOrganBody.Of(this, proto, factory),
            InnateOrganRules.Limits.Of(cfg),
            proto);
    }
}
