using System.Linq;
using Content.Server.Administration;
using Content.Server.Administration.Logs;
using Content.Server.Database;
using Content.Shared._WG.FactionLock;
using Content.Shared.Administration;
using Content.Shared.Database;
using Robust.Shared.Console;
using Robust.Shared.Prototypes;

namespace Content.Server._WG.FactionLock;

/// <summary>Shows a player's per-character faction locks.</summary>
[AdminCommand(AdminFlags.Moderator)]
public sealed class WGFactionLockGetCommand : LocalizedEntityCommands
{
    [Dependency] private IPlayerLocator _locator = default!;
    [Dependency] private IServerDbManager _db = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;

    public override string Command => "factionlock_get";
    public override string Description => Loc.GetString("wg-faction-lock-cmd-get-desc");
    public override string Help => Loc.GetString("wg-faction-lock-cmd-get-help");

    public override async void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length is < 1 or > 2)
        {
            shell.WriteError(Help);
            return;
        }
        int? filterSlot = null;
        if (args.Length == 2)
        {
            if (!int.TryParse(args[1], out var parsed) || parsed < 0)
            {
                shell.WriteError(Loc.GetString("wg-faction-lock-cmd-invalid-slot", ("slot", args[1])));
                return;
            }
            filterSlot = parsed;
        }
        var target = await _locator.LookupIdByNameOrIdAsync(args[0]);
        if (target == null)
        {
            shell.WriteError(Loc.GetString("wg-faction-lock-cmd-player-not-found", ("player", args[0])));
            return;
        }
        var details = await _db.GetCharacterFactionLockDetailsAsync(target.UserId.UserId);
        if (filterSlot != null)
        {
            var entry = details.FirstOrDefault(d => d.Slot == filterSlot.Value);
            if (entry == null)
            {
                shell.WriteError(Loc.GetString("wg-faction-lock-cmd-slot-not-found", ("slot", filterSlot.Value)));
                return;
            }
            WriteEntry(shell, entry);
            return;
        }
        if (details.Count == 0)
        {
            shell.WriteLine(Loc.GetString("wg-faction-lock-cmd-none", ("player", target.Username)));
            return;
        }
        foreach (var entry in details)
            WriteEntry(shell, entry);
    }

    private void WriteEntry(IConsoleShell shell, WGStoredCharacterFaction entry)
    {
        if (entry.Faction == null)
        {
            shell.WriteLine(Loc.GetString("wg-faction-lock-cmd-unlocked", ("slot", entry.Slot), ("name", entry.CharacterName)));
            return;
        }
        var display = WGFactionLockPolicy.DisplayName(entry.Faction, _prototypes);
        shell.WriteLine(Loc.GetString("wg-faction-lock-cmd-entry", ("slot", entry.Slot), ("name", entry.CharacterName),
            ("faction", $"{display} ({entry.Faction})")));
    }
}

/// <summary>Clears a character's faction lock so they can join another faction.</summary>
[AdminCommand(AdminFlags.Admin)]
public sealed class WGFactionLockResetCommand : LocalizedEntityCommands
{
    [Dependency] private IPlayerLocator _locator = default!;
    [Dependency] private WGFactionLockSystem _locks = default!;
    [Dependency] private IAdminLogManager _adminLog = default!;

    public override string Command => "factionlock_reset";
    public override string Description => Loc.GetString("wg-faction-lock-cmd-reset-desc");
    public override string Help => Loc.GetString("wg-faction-lock-cmd-reset-help");

    public override async void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length != 2)
        {
            shell.WriteError(Help);
            return;
        }
        if (!int.TryParse(args[1], out var slot) || slot < 0)
        {
            shell.WriteError(Loc.GetString("wg-faction-lock-cmd-invalid-slot", ("slot", args[1])));
            return;
        }
        var target = await _locator.LookupIdByNameOrIdAsync(args[0]);
        if (target == null)
        {
            shell.WriteError(Loc.GetString("wg-faction-lock-cmd-player-not-found", ("player", args[0])));
            return;
        }
        var cleared = await _locks.ClearLockAsync(target.UserId, slot);
        if (cleared == null)
        {
            shell.WriteError(Loc.GetString("wg-faction-lock-cmd-slot-not-found", ("slot", slot)));
            return;
        }
        _adminLog.Add(LogType.AdminCommands, LogImpact.Medium,
            $"{shell.Player?.Name ?? "Server"} cleared faction lock for {target.Username} slot {slot} ({cleared.CharacterName})");
        shell.WriteLine(Loc.GetString("wg-faction-lock-cmd-cleared", ("player", target.Username), ("slot", slot), ("name", cleared.CharacterName)));
    }
}

/// <summary>Sets a character's faction lock to a non-civilian faction id.</summary>
[AdminCommand(AdminFlags.Admin)]
public sealed class WGFactionLockSetCommand : LocalizedEntityCommands
{
    [Dependency] private IPlayerLocator _locator = default!;
    [Dependency] private WGFactionLockSystem _locks = default!;
    [Dependency] private IAdminLogManager _adminLog = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;

    public override string Command => "factionlock_set";
    public override string Description => Loc.GetString("wg-faction-lock-cmd-set-desc");
    public override string Help => Loc.GetString("wg-faction-lock-cmd-set-help");

    public override async void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length != 3)
        {
            shell.WriteError(Help);
            return;
        }
        if (!int.TryParse(args[1], out var slot) || slot < 0)
        {
            shell.WriteError(Loc.GetString("wg-faction-lock-cmd-invalid-slot", ("slot", args[1])));
            return;
        }
        var canonical = WGFactionLockPolicy.LockedFactionOf(args[2]);
        if (canonical == null || !_locks.IsLockableFaction(canonical))
        {
            shell.WriteError(Loc.GetString("wg-faction-lock-cmd-invalid-faction", ("faction", args[2])));
            return;
        }
        var target = await _locator.LookupIdByNameOrIdAsync(args[0]);
        if (target == null)
        {
            shell.WriteError(Loc.GetString("wg-faction-lock-cmd-player-not-found", ("player", args[0])));
            return;
        }
        var updated = await _locks.SetLockAsync(target.UserId, slot, canonical);
        if (updated == null)
        {
            shell.WriteError(Loc.GetString("wg-faction-lock-cmd-slot-not-found", ("slot", slot)));
            return;
        }
        var display = WGFactionLockPolicy.DisplayName(canonical, _prototypes);
        _adminLog.Add(LogType.AdminCommands, LogImpact.Medium,
            $"{shell.Player?.Name ?? "Server"} set faction lock for {target.Username} slot {slot} ({updated.CharacterName}) to {canonical}");
        shell.WriteLine(Loc.GetString("wg-faction-lock-cmd-set", ("player", target.Username), ("slot", slot),
            ("name", updated.CharacterName), ("faction", $"{display} ({canonical})")));
    }
}
