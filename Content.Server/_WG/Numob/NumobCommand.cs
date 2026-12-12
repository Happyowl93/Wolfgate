using Content.Server.Administration;
using Content.Server.NPC.HTN;
using Content.Shared.Administration;
using Content.Shared.NPC;
using Robust.Shared.Console;

namespace Content.Server._WG.Numob;

/// <summary>Prints a mob's family, traits, root task, wary state, recent decisions and decision counts.</summary>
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

        var root = EntityManager.TryGetComponent<HTNComponent>(uid, out var htn) ? htn.RootTask.Task : string.Empty;
        shell.WriteLine(Loc.GetString("cmd-numob-summary",
            ("family", ai.ActiveFamily?.Id ?? Loc.GetString("cmd-numob-none")),
            ("traits", ai.ActiveTraits.Count == 0 ? Loc.GetString("cmd-numob-none") : string.Join(", ", ai.ActiveTraits)),
            ("root", root),
            ("asleep", !EntityManager.HasComponent<ActiveNPCComponent>(uid))));

        if (EntityManager.TryGetComponent<MobWaryComponent>(uid, out var wary))
        {
            shell.WriteLine(Loc.GetString("cmd-numob-wary",
                ("state", wary.State.ToString()),
                ("reaction", wary.Reaction.ToString()),
                ("threat", (EntityManager.TryGetComponent<MobSensesComponent>(uid, out var senses) ? senses.Threat : null)?.ToString()
                    ?? Loc.GetString("cmd-numob-none"))));
        }

        for (var i = 0; i < ai.Log.Length; i++)
        {
            var decision = ai.Log[(ai.LogNext + i) % ai.Log.Length];
            if (decision.Kind != null)
                shell.WriteLine(decision.ToString());
        }

        foreach (var (kind, count) in ai.Counts)
        {
            shell.WriteLine(Loc.GetString("cmd-numob-count", ("kind", kind), ("count", count)));
        }
    }
}
