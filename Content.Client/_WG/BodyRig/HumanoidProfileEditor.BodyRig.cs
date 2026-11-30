using Content.Client._WG.BodyRig;
using Content.Client._WG.CharacterStudio.UI;
using Content.Shared._WG.BodyRig;
using Robust.Shared.Utility;

namespace Content.Client.Lobby.UI;

/// <summary>The Custom body button in the Body card, which opens the character studio for the character being edited.</summary>
public sealed partial class HumanoidProfileEditor
{
    private void InitializeBodyRig()
    {
        BodyRigButton.OnPressed += _ => OpenBodyRig();
        BodyRigMarkingsNote.SetMessage(FormattedMessage.FromUnformatted(Loc.GetString("wg-body-rig-creator-markings")));
    }

    /// <summary>Syncs the button with the loaded profile.</summary>
    private void UpdateBodyRig()
    {
        BodyRigButton.Visible = _cfgManager.GetCVar(BodyRigCVars.Enabled);
        UpdateBodyRigButton();
    }

    private void UpdateBodyRigButton()
    {
        BodyRigButton.Text = Loc.GetString(Profile?.BodyRig == null
            ? "wg-body-rig-creator-button-none"
            : "wg-body-rig-creator-button-worn");
        BodyRigMarkingsNote.Visible = Profile?.BodyRig != null && BodyRigButton.Visible;
    }

    private void OpenBodyRig()
    {
        if (Profile == null)
            return;

        UserInterfaceManager.GetUIController<CharacterStudioUIController>()
            .OpenBody(() => Profile, SetCustomMarkings, SetBodyRig, CharacterSlot);
    }

    private void SetBodyRig(string? hash)
    {
        if (Profile == null || Profile.BodyRig == hash)
            return;

        Profile = Profile.WithBodyRig(hash);
        UpdateBodyRigButton();
        UpdateAugments();
        SetDirty();
        ReloadPreview();
    }

    /// <summary>Turns a preview dummy that wears a custom body to the preview's facing, so its anchors follow.</summary>
    private void SetBodyRigDirection()
    {
        _entManager.System<BodyRigSystem>().SetFacing(PreviewDummy, SpriteView.OverrideDirection ?? Direction.South);
    }
}
