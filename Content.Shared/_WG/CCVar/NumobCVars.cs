using Robust.Shared.Configuration;

namespace Content.Shared._WG.CCVar;

/// <summary>Settings for numob.</summary>
[CVarDefs]
public sealed class NumobCVars
{
    /// <summary>Whether mobs with Numob run numob's root task. Off, they go back to their original root task.</summary>
    public static readonly CVarDef<bool> NumobEnabled =
        CVarDef.Create("wg.npc.numob", true, CVar.SERVERONLY);

    /// <summary>Whether mobs of a family marked convert are converted as they spawn.</summary>
    public static readonly CVarDef<bool> NumobConvert =
        CVarDef.Create("wg.npc.numob_convert", false, CVar.SERVERONLY);

    /// <summary>Whether ship crews are given numob as they are spawned.</summary>
    public static readonly CVarDef<bool> NumobCrews =
        CVarDef.Create("wg.npc.numob_crews", false, CVar.SERVERONLY);

    /// <summary>Path cost added per recent death in a tile's 3 by 3 block. 0 turns it off.</summary>
    public static readonly CVarDef<float> NumobPathDeathCost =
        CVarDef.Create("wg.npc.numob_path_death_cost", 2f, CVar.SERVERONLY);

    /// <summary>The most path cost deaths add to a tile.</summary>
    public static readonly CVarDef<float> NumobPathDeathCap =
        CVarDef.Create("wg.npc.numob_path_death_cap", 6f, CVar.SERVERONLY);

    /// <summary>Seconds a death keeps adding path cost, fading to none.</summary>
    public static readonly CVarDef<float> NumobPathDeathMemory =
        CVarDef.Create("wg.npc.numob_path_death_memory", 60f, CVar.SERVERONLY);

    /// <summary>Path cost added per mob past the first whose path crosses a tile soon. 0 turns it off.</summary>
    public static readonly CVarDef<float> NumobPathCrowdCost =
        CVarDef.Create("wg.npc.numob_path_crowd_cost", 0.75f, CVar.SERVERONLY);

    /// <summary>The most path cost other mobs add to a tile.</summary>
    public static readonly CVarDef<float> NumobPathCrowdCap =
        CVarDef.Create("wg.npc.numob_path_crowd_cap", 3f, CVar.SERVERONLY);

    /// <summary>How many of a mob's next path nodes count as ground it is about to walk.</summary>
    public static readonly CVarDef<int> NumobPathCrowdNodes =
        CVarDef.Create("wg.npc.numob_path_crowd_nodes", 6, CVar.SERVERONLY);

    /// <summary>Difficulty of mobs with no MobDifficulty on them, their grid or their map. 1 is normal.</summary>
    public static readonly CVarDef<float> NumobDifficulty =
        CVarDef.Create("wg.npc.numob_difficulty", 1f, CVar.SERVERONLY);

    /// <summary>
    /// Whether a mob's planner stops as soon as it lands on the branch of the plan the mob is running.
    /// </summary>
    public static readonly CVarDef<bool> NumobPlanEarlyExit =
        CVarDef.Create("wg.npc.numob_plan_early_exit", true, CVar.SERVERONLY);

    /// <summary>Whether an admin sees each nearby mob's family, state and latest decisions above its head.</summary>
    public static readonly CVarDef<bool> NumobOverlay =
        CVarDef.Create("wg.npc.numob_overlay", false, CVar.CLIENTONLY);

    /// <summary>
    /// Whether the server log gets a line each time a mob decides, or its plan, senses or state change.
    /// </summary>
    public static readonly CVarDef<bool> NumobTrace =
        CVarDef.Create("wg.npc.numob_trace", false, CVar.SERVERONLY);
}
