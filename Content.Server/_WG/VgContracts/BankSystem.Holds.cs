using Robust.Shared.Network;

namespace Content.Server._NF.Bank;

/// <summary>V.NET holds stay in the account until settlement and expire with the round.</summary>
public sealed partial class BankSystem
{
    private readonly Dictionary<(NetUserId, string), int> _viperHolds = new();

    internal int ViperHold(NetUserId user, string name) => _viperHolds.GetValueOrDefault((user, name));

    internal void ChangeViperHold(NetUserId user, string name, int delta)
    {
        var held = ViperHold(user, name) + delta;
        if (held == 0)
            _viperHolds.Remove((user, name));
        else
            _viperHolds[(user, name)] = held;
    }

    internal void ClearViperHolds() => _viperHolds.Clear();
}
