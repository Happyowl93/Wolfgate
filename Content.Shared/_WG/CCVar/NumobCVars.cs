using Robust.Shared.Configuration;

namespace Content.Shared._WG.CCVar;

/// <summary>Settings for numob.</summary>
[CVarDefs]
public sealed class NumobCVars
{
    /// <summary>
    /// Whether mobs that spawn run numob. Read as each mob spawns, so switching it changes only later spawns. Families
    /// with <c>always</c> run numob either way.
    /// </summary>
    public static readonly CVarDef<bool> NumobEnabled =
        CVarDef.Create("wg.npc.numob", true, CVar.SERVERONLY);

    /// <summary>Kill switch for converting mobs of a family marked convert as they spawn.</summary>
    public static readonly CVarDef<bool> NumobConvert =
        CVarDef.Create("wg.npc.numob_convert", true, CVar.SERVERONLY);

    /// <summary>WIP, unfinished. Difficulty of mobs with no MobDifficulty on them, their grid or their map. 1 is normal.</summary>
    public static readonly CVarDef<float> NumobDifficulty =
        CVarDef.Create("wg.npc.numob_difficulty", 1f, CVar.SERVERONLY);

    /// <summary>Whether an admin sees each nearby mob's family, state and latest decisions above its head.</summary>
    public static readonly CVarDef<bool> NumobOverlay =
        CVarDef.Create("wg.npc.numob_overlay", false, CVar.CLIENTONLY);
}
