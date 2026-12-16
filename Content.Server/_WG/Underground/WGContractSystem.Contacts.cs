using Content.Server._WG.Underground;
using Content.Server._WG.Traders;
using Content.Shared._WG.Traders;
using Content.Shared.Database;
using Content.Shared.Stacks;

namespace Content.Server._WG.Contracts;

/// <summary>Personal replies go to the customer, away from the trader's public speech.</summary>
public sealed partial class WGContractSystem
{
    private void OnContact(Entity<WGHollowContactComponent> ent, ref TraderActionEvent args)
    {
        if (args.Handled || args.Action != TraderAction.Hollow)
            return;

        args.Handled = true;
        var mob = args.Customer;
        if (!IsIndependent(mob) || HolderOf(mob) is not { } who)
        {
            _popup.PopupEntity(Loc.GetString("wg-hollow-vagrants"), ent, mob);
            return;
        }

        if (args.Argument == "lead")
        {
            Tell(who, StationOf("Underground") is { } station && StationCentre(station) is { } at
                ? Loc.GetString("wg-hollow-coordinates", ("x", (int) at.X), ("y", (int) at.Y))
                : Loc.GetString("wg-hollow-no-lead"));
            return;
        }

        _contacts.Add(who);
        switch (args.Argument)
        {
            case "order":
                if (Standing(who, Fixer) < 6)
                {
                    Tell(who, Loc.GetString("wg-hollow-order-standing"));
                    return;
                }

                if (_hands.GetActiveItem(mob) is not { } held || !TryComp<StackComponent>(held, out var stack)
                    || stack.StackTypeId != "Telecrystal" || stack.Count < 12 || !_stacks.Use(held, 12, stack))
                {
                    Tell(who, Loc.GetString("wg-hollow-order-cost"));
                    return;
                }

                _hands.PickupOrDrop(mob, SpawnAtPosition("WGHollowCase", Transform(mob).Coordinates));
                _adminLog.Add(LogType.Action, LogImpact.Low, $"{ToPrettyString(mob):player} spent 12 TC on a travelling case at the Filthy Grail");
                break;
            default:
                Tell(who, Loc.GetString("wg-hollow-contact", ("points", Standing(who, Fixer))));
                break;
        }
    }
}
