using System.Linq;
using Content.Shared._WG.Augments;
using Content.Shared._WG.InnateOrgans;
using Content.Shared._WG.Prototypes;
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

    /// <summary>
    /// Gives a character saved before some traits became organs the organs in their place, after those it picked. For a
    /// trait with one for flesh and one for a synthetic it gets both, of which validation leaves the one it can have.
    /// Moves its picks off renamed options too.
    /// </summary>
    public HumanoidCharacterProfile WithTraitsAsOrgans()
    {
        var organs = InnateOrgans
            .Select(pick => new WGOrganPick(WGLegacyPrototypeIds.Resolve(WGLegacyPrototypeIds.OrganOptions, pick.Option.Id), pick.Host, pick.Settings))
            .ToList();
        foreach (var (trait, options) in InnateOrganRules.FormerTraits)
        {
            if (_traitPreferences.Remove(trait))
                organs.AddRange(options.Select(option => new WGOrganPick(option, WGAugmentSlot.Chest)));
        }

        InnateOrgans = organs;
        return this;
    }

    private void EnsureInnateOrgansValid(IPrototypeManager proto, IComponentFactory factory, IConfigurationManager cfg)
    {
        InnateOrgans = InnateOrganRules.Validate(InnateOrgans,
            InnateOrganBody.Of(this, proto, factory),
            InnateOrganRules.Limits.Of(cfg),
            proto);
    }
}
