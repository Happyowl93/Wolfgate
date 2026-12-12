using Content.Server.Administration;
using Content.Shared.Administration;
using Robust.Shared.Console;

namespace Content.Server._WG.Numob;

/// <summary>Prints a mob's AI readout (<see cref="NumobDebugSystem.Describe"/>) with its whole decision log and counts.</summary>
[AdminCommand(AdminFlags.Debug)]
public sealed class NumobCommand : LocalizedEntityCommands
{
    public override string Command => "numob";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length != 1)
        {
            shell.WriteError(Loc.GetString("cmd-numob-help"));
            return;
        }

        if (!NetEntity.TryParse(args[0], out var net) || !EntityManager.TryGetEntity(net, out var uid))
        {
            shell.WriteError(Loc.GetString("cmd-numob-bad-entity", ("entity", args[0])));
            return;
        }

        if (!EntityManager.TryGetComponent<NumobComponent>(uid, out var ai))
        {
            shell.WriteError(Loc.GetString("cmd-numob-not-mob", ("entity", args[0])));
            return;
        }

        shell.WriteLine(EntityManager.System<NumobDebugSystem>().Describe((uid.Value, ai), ai.Log.Length));
        foreach (var (kind, count) in ai.Counts)
        {
            shell.WriteLine(Loc.GetString("cmd-numob-count", ("kind", kind), ("count", count)));
        }
    }
}
