using System.Threading.Tasks;
using Content.Shared._WG.BioAugments;
using Content.Shared.Preferences;
using Robust.Shared.Network;

namespace Content.Server.Preferences.Managers;

public sealed partial class ServerPreferencesManager
{
    private readonly Dictionary<(NetUserId, int), TaskCompletionSource> _chemicalWrites = new();

    /// <summary>Publish a transfer only after the database accepts it, preserving concurrent profile edits.</summary>
    public async Task<bool> TryChangeChemicalBalance(NetUserId user, int slot, HumanoidCharacterProfile expected,
        WGBankedChemical chemical, int delta)
    {
        var balance = chemical.Balance(expected);
        if (delta == 0 || delta < -balance || delta > WGBioOrder.BankCapacity - balance
            || !_cachedPlayerPrefs.TryGetValue(user, out var data) || !data.PrefsLoaded
            || !ReferenceEquals(data.Prefs?.Characters.GetValueOrDefault(slot), expected)
            || !_playerManager.TryGetSessionById(user, out var session))
            return false;

        var done = new TaskCompletionSource();
        if (!_chemicalWrites.TryAdd((user, slot), done))
            return false;

        try
        {
            var total = balance + delta;
            if (ShouldStorePrefs(session.Channel.AuthType))
                await _db.SaveCharacterSlotAsync(user, chemical.WithBalance(expected, total), slot);

            // The profile may have changed while the write was in flight. Only merge the new balance.
            if (data.Prefs is { } prefs && prefs.Characters.GetValueOrDefault(slot) is HumanoidCharacterProfile latest
                && chemical.Balance(latest) == balance)
            {
                var profiles = new Dictionary<int, ICharacterProfile>(prefs.Characters)
                {
                    [slot] = chemical.WithBalance(latest, total),
                };
                data.Prefs = new PlayerPreferences(profiles, prefs.SelectedCharacterIndex, prefs.AdminOOCColor);
            }
            return true;
        }
        finally
        {
            _chemicalWrites.Remove((user, slot));
            done.SetResult();
        }
    }
}
