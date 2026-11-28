using Content.Shared._WG.BodyRig;
using Content.Shared.Preferences;

namespace Content.Shared.Humanoid;

public abstract partial class SharedHumanoidAppearanceSystem
{
    /// <summary>The custom body a profile puts on a humanoid: none while the feature is off.</summary>
    protected string? ProfileBodyRig(HumanoidCharacterProfile profile)
    {
        return _cfgManager.GetCVar(BodyRigCVars.Enabled) && BodyRigRules.IsValidHash(profile.BodyRig)
            ? profile.BodyRig
            : null;
    }
}
