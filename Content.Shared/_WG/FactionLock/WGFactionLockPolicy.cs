using Content.Shared._Mono.Company;
using Content.Shared._WG.NpcCrew;
using Robust.Shared.Prototypes;

namespace Content.Shared._WG.FactionLock;

/// <summary>Rules for per-character faction locks and Vagrant-only player company eligibility.</summary>
public static class WGFactionLockPolicy
{
    /// <summary>Non-Vagrant factions that remain freely hoppable and never lock a character.</summary>
    private static readonly HashSet<string> CivilianFactions = new(StringComparer.Ordinal)
    {
        "Colonial",
        "MMC",
    };

    /// <summary>Whether a job's assigned company is strictly Vagrant (no faction), making player companies active.</summary>
    public static bool IsVagrant(string? assignedCompany) => WGCompanyFamily.Of(assignedCompany).Length == 0;

    /// <summary>The faction id a job locks a character to, or null for civilian jobs (Vagrant, Colonial, MMC).</summary>
    public static string? LockedFactionOf(string? assignedCompany)
    {
        var faction = WGCompanyFamily.Of(assignedCompany);
        return faction.Length == 0 || CivilianFactions.Contains(faction) ? null : faction;
    }

    /// <summary>Whether a character with <paramref name="lockedFaction"/> may play a job with <paramref name="jobAssignedCompany"/>.</summary>
    public static bool IsAllowed(string? lockedFaction, string? jobAssignedCompany)
    {
        var jobFaction = LockedFactionOf(jobAssignedCompany);
        return jobFaction == null || string.IsNullOrEmpty(lockedFaction) ||
               string.Equals(lockedFaction, jobFaction, StringComparison.Ordinal);
    }

    /// <summary>Human-readable name for a faction id, falling back to the raw id.</summary>
    public static string DisplayName(string factionId, IPrototypeManager prototypes) =>
        prototypes.TryIndex<CompanyPrototype>(factionId, out var company) && company.Name.Length > 0
            ? company.Name
            : factionId;
}
