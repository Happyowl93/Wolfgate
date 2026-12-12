namespace Content.Server._WG.Numob.HTN;

/// <summary>Blackboard keys numob adds to the upstream HTN planner, and the shared keys its operators read and write.</summary>
public static class NumobBlackboard
{
    /// <summary>Set while a plan shuts down because one of its own steps failed, not because a better plan cut it off.</summary>
    public const string PlanFailed = "WGPlanFailed";

    /// <summary>The mob's hostile, kept by its senses; a utility query's pick goes here too.</summary>
    public const string Target = "Target";

    /// <summary>Where <see cref="Target"/> stands.</summary>
    public const string TargetCoordinates = "TargetCoordinates";

    /// <summary>The thing an errand's find picked; apart from <see cref="Target"/>, which the senses overwrite.</summary>
    public const string ErrandTarget = "ErrandTarget";

    /// <summary>Where <see cref="ErrandTarget"/> stands.</summary>
    public const string ErrandTargetCoordinates = "ErrandTargetCoordinates";

    /// <summary>The held item a step uses, eats or reloads with.</summary>
    public const string Item = "Item";

    /// <summary>The point a point operator picked for the mob to move to.</summary>
    public const string TacticalCoordinates = "TacticalCoordinates";

    /// <summary>Where the mob's job sends it.</summary>
    public const string JobDestination = "JobDestination";

    /// <summary>Where a command sends the mob.</summary>
    public const string CommandCoordinates = "CommandCoordinates";

    /// <summary>The angle the mob faces once at its point.</summary>
    public const string RotateTarget = "RotateTarget";

    /// <summary>The seat an errand picked.</summary>
    public const string Seat = "Seat";

    /// <summary>Where <see cref="Seat"/> stands.</summary>
    public const string SeatCoordinates = "SeatCoordinates";

    /// <summary>The vending machine an errand picked.</summary>
    public const string Vendor = "Vendor";

    /// <summary>Where <see cref="Vendor"/> stands.</summary>
    public const string VendorCoordinates = "VendorCoordinates";

    /// <summary>The prototype of the item to buy from <see cref="Vendor"/>.</summary>
    public const string VendItem = "VendItem";

    /// <summary>
    /// How near the target a melee swing may plan: a little past <c>MeleeRange</c>, since the swing's range check is
    /// strict and the walk before it stops at exactly <c>MeleeRange</c>, as on the next tile centre.
    /// </summary>
    public const string MeleeSwingRange = "MobMeleeSwingRange";
}
