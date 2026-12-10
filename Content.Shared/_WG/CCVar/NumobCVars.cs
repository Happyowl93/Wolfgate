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

    /// <summary>WIP, unfinished. Difficulty of mobs with no MobDifficulty on them, their grid or their map. 1 is normal.</summary>
    public static readonly CVarDef<float> NumobDifficulty =
        CVarDef.Create("wg.npc.numob_difficulty", 1f, CVar.SERVERONLY);

    /// <summary>Whether an admin sees each nearby mob's family, state and latest decisions above its head.</summary>
    public static readonly CVarDef<bool> NumobOverlay =
        CVarDef.Create("wg.npc.numob_overlay", false, CVar.CLIENTONLY);
}
