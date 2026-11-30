using Content.Shared._WG.CustomMarkings;
using Content.Shared.Preferences;
using Robust.Client;
using Robust.Client.UserInterface.Controllers;

namespace Content.Client._WG.CharacterStudio.UI;

/// <summary>Opens the character studio, one at a time, for everything in the character creator that leads to it.</summary>
public sealed partial class CharacterStudioUIController : UIController
{
    [Dependency] private IBaseClient _client = default!;

    private CharacterStudioWindow? _studio;

    /// <summary>The studio open now, if any.</summary>
    public CharacterStudioWindow? Studio => _studio is { IsOpen: true } ? _studio : null;

    /// <summary>Whether the studio is open on a slot's character, and hasn't been left by the creator since.</summary>
    public bool IsOn(int? slot)
    {
        return slot != null && Studio is { Released: false } studio && studio.Slot == slot;
    }

    public override void Initialize()
    {
        base.Initialize();
        // Before the systems the studio saves through shut down.
        _client.PlayerLeaveServer += (_, _) => Studio?.Abandon();
    }

    /// <summary>Opens the studio on the character's body, or brings the one open to the front.</summary>
    /// <param name="profile">The character being edited, as it is now.</param>
    /// <param name="wornChanged">Takes the character's new worn list when saving changes it.</param>
    /// <param name="bodyChanged">Takes the character's new custom body, or null for its species' own.</param>
    /// <param name="slot">The character slot what is new is offered to, or null for every character.</param>
    public void OpenBody(
        Func<HumanoidCharacterProfile?> profile,
        Action<List<CustomMarking>> wornChanged,
        Action<string?> bodyChanged,
        int? slot = null)
    {
        Open(profile, wornChanged, bodyChanged, slot);
    }

    /// <summary>
    /// Opens the studio on a marking. A studio already open on the character takes it in beside what is open there;
    /// one left open on another character asks about its edits first and stays, and false is returned.
    /// </summary>
    /// <param name="replacing">A worn marking with no library entry that the art comes from.</param>
    public bool OpenMarking(
        CustomMarkingEntry? entry,
        CustomMarkingArt art,
        string name,
        Func<HumanoidCharacterProfile?> profile,
        Action<List<CustomMarking>> wornChanged,
        Action<string?>? bodyChanged = null,
        CustomMarking? replacing = null,
        int? slot = null)
    {
        if (Open(profile, wornChanged, bodyChanged, slot) is not { } studio)
            return false;

        studio.OpenMarking(entry, art, name, replacing);
        return true;
    }

    private CharacterStudioWindow? Open(
        Func<HumanoidCharacterProfile?> profile,
        Action<List<CustomMarking>> wornChanged,
        Action<string?>? bodyChanged,
        int? slot)
    {
        if (Studio is { Released: true } left)
        {
            left.Close();
            if (left.IsOpen)
                return null;
        }

        if (Studio is { } open)
        {
            open.MoveToFront();
            return open;
        }

        var studio = new CharacterStudioWindow(profile, slot) { OnWornChanged = wornChanged, OnBodyChanged = bodyChanged };
        studio.OnClose += () =>
        {
            if (_studio == studio)
                _studio = null;
        };

        _studio = studio;
        studio.OpenCentered();
        return studio;
    }

    /// <summary>
    /// Closes the studio, asking first about unsaved edits. One left open by that question no longer belongs to the
    /// character it was opened for.
    /// </summary>
    public void Close()
    {
        Studio?.Close();
        Studio?.Release();
    }
}
