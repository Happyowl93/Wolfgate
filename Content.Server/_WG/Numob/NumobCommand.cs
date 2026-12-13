using Content.Server.Administration;
using Content.Server.NPC.HTN;
using Content.Shared.Administration;
using Content.Shared.NPC;
using Robust.Shared.Console;

namespace Content.Server._WG.Numob;

/// <summary>
/// Prints a mob's family, traits, root task, wary state, recent decisions and decision counts. With <c>stats</c> or
/// <c>barks</c> it prints those counters and resets them.
/// </summary>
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

        if (args[0] == "stats")
        {
            var numob = EntityManager.System<NumobSystem>();
            shell.WriteLine(Loc.GetString("cmd-numob-stats",
                ("seconds", $"{numob.StatSeconds:F1}"),
                ("awake", numob.Awake)));
            for (var stat = (NumobStat) 0; stat < NumobStat.Count; stat++)
            {
                shell.WriteLine(Loc.GetString("cmd-numob-count", ("kind", stat.ToString()),
                    ("count", numob.GetStat(stat))));
            }

            foreach (var (family, counts) in numob.MeleeStats)
            {
                for (var stat = (MobMeleeStat) 0; stat < MobMeleeStat.Count; stat++)
                {
                    var count = counts[(int) stat];
                    if (count > 0f)
                        shell.WriteLine(Loc.GetString("cmd-numob-count", ("kind", $"{family} {stat}"),
                            ("count", $"{count:F0}")));
                }
            }

            numob.ResetStats();
            return;
        }

        if (args[0] == "barks")
        {
            var bark = EntityManager.System<MobBarkSystem>();
            foreach (var kind in Enum.GetValues<MobBarkKind>())
            {
                var fired = bark.Fired(kind);
                if (fired > 0)
                    shell.WriteLine(Loc.GetString("cmd-numob-count", ("kind", kind.ToString()), ("count", fired)));

                for (var reason = (MobBarkDrop) 0; reason < MobBarkDrop.Count; reason++)
                {
                    var dropped = bark.Dropped(kind, reason);
                    if (dropped > 0)
                        shell.WriteLine(Loc.GetString("cmd-numob-count", ("kind", $"{kind} {reason}"),
                            ("count", dropped)));
                }
            }

            bark.ResetStats();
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
            ("traits",
                ai.ActiveTraits.Count == 0 ? Loc.GetString("cmd-numob-none") : string.Join(", ", ai.ActiveTraits)),
            ("root", root),
            ("asleep", !EntityManager.HasComponent<ActiveNPCComponent>(uid))));

        if (EntityManager.TryGetComponent<MobWaryComponent>(uid, out var wary))
        {
            shell.WriteLine(Loc.GetString("cmd-numob-wary",
                ("state", wary.State.ToString()),
                ("reaction", wary.Reaction.ToString()),
                ("threat", wary.Threat?.ToString() ?? Loc.GetString("cmd-numob-none"))));
        }

        for (var i = 0; i < ai.Log.Length; i++)
        {
            var decision = ai.Log[(ai.LogNext + i) % ai.Log.Length];
            if (decision.Kind != MobDecisionKind.None)
                shell.WriteLine(decision.ToString());
        }

        foreach (var (kind, count) in ai.Counts)
        {
            shell.WriteLine(Loc.GetString("cmd-numob-count", ("kind", kind.ToString()), ("count", count)));
        }
    }
}
