using Content.Server.Administration;
using Content.Shared.Administration;
using Robust.Shared.Console;

namespace Content.Server._WG.Numob;

/// <summary>
/// Prints a mob's AI readout (<see cref="NumobDebugSystem.Describe"/>) with its whole decision log and counts. With
/// <c>why</c> it also explains the mob's branch choices and records how its next plans are chosen and end, until
/// <c>why off</c>.
/// </summary>
[AdminCommand(AdminFlags.Debug)]
public sealed class NumobCommand : LocalizedEntityCommands
{
    private const string Why = "why";
    private const string Off = "off";

    public override string Command => "numob";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length is < 1 or > 3
            || args.Length >= 2 && args[1] != Why
            || args.Length == 3 && args[2] != Off)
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

        var debug = EntityManager.System<NumobDebugSystem>();
        if (args.Length == 3)
        {
            debug.Watch(uid.Value, false);
            shell.WriteLine(Loc.GetString("cmd-numob-why-off", ("entity", args[0])));
            return;
        }

        shell.WriteLine(debug.Describe((uid.Value, ai), ai.Log.Length));
        foreach (var (kind, count) in ai.Counts)
        {
            shell.WriteLine(Loc.GetString("cmd-numob-count", ("kind", kind), ("count", count)));
        }

        if (args.Length != 2)
            return;

        var started = !debug.IsWatched(uid.Value);
        debug.Watch(uid.Value, true);
        shell.WriteLine(debug.Explain(uid.Value));
        if (started)
            shell.WriteLine(Loc.GetString("cmd-numob-why-on", ("entity", args[0])));
    }

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        return args.Length switch
        {
            1 => CompletionResult.FromHint(Loc.GetString("cmd-numob-hint-entity")),
            2 => CompletionResult.FromHintOptions(new[] { Why }, Loc.GetString("cmd-numob-hint-why")),
            3 => CompletionResult.FromHintOptions(new[] { Off }, Loc.GetString("cmd-numob-hint-off")),
            _ => CompletionResult.Empty,
        };
    }
}
