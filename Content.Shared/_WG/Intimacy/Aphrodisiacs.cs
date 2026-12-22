using Content.Shared._WG.CCVar;
using Content.Shared._WG.WolfChem.Narcotics;
using Robust.Shared.Prototypes;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Reaction;
using Robust.Shared.Configuration;
using Robust.Shared.Serialization;

namespace Content.Shared._WG.Intimacy;

/// <summary>One sip may offer both variants. Only one effect can be accepted.</summary>
[Flags, Serializable, NetSerializable]
public enum Aphrodisiac : byte
{
    None = 0,
    Roseglow = 1,
    Sunbright = 2,
}

/// <summary>Private offer or active effect. An empty offer closes the window.</summary>
[Serializable, NetSerializable]
public sealed class AphrodisiacView(int token, Aphrodisiac choices, bool active, TimeSpan deadline, int roseTier, int sunTier) : EntityEventArgs
{
    public static readonly ProtoId<WGDrugProfilePrototype> Profile = "WGPrivateDose";
    public readonly int Token = token;
    public readonly Aphrodisiac Choices = choices;
    public readonly bool Active = active;
    public readonly int RoseTier = roseTier;
    public readonly int SunTier = sunTier;

    /// <summary>Gain per pulse at the accepted dose.</summary>
    public static int Gain(int tier) => 4 + 2 * tier;

    /// <summary>Additional sensitivity in percent.</summary>
    public static int Bonus(int tier) => 50 + 25 * tier;
    public readonly TimeSpan Deadline = deadline;
}

/// <summary>None declines the current offer or stops the accepted effect.</summary>
[Serializable, NetSerializable]
public sealed class AphrodisiacReply(int token, Aphrodisiac choice) : EntityEventArgs
{
    public readonly int Token = token;
    public readonly Aphrodisiac Choice = choice;
}

/// <summary>Keep disabled recipes from consuming ingredients, including in predicted mixes.</summary>
public sealed partial class AphrodisiacMixingSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<SolutionComponent, ReactionAttemptEvent>(OnMix);
    }

    private void OnMix(Entity<SolutionComponent> ent, ref ReactionAttemptEvent args)
    {
        if (args.Reaction.ID is "WGRoseglow" or "WGSunbright" or "WGRoseglowExtract" or "WGSunbrightExtract"
            && !WolfgateCVars.AllowsAphrodisiacs(_cfg))
            args.Cancelled = true;
    }
}
