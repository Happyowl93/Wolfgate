namespace Content.Server._WG.Numob.HTN;

/// <summary>Blackboard keys numob adds to the upstream HTN planner.</summary>
public static class NumobBlackboard
{
    /// <summary>Set while a plan shuts down because one of its own steps failed, not because a better plan cut it off.</summary>
    public const string PlanFailed = "WGPlanFailed";
}
