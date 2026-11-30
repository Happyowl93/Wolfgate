using Content.Shared.Preferences;
using Robust.Shared.Network;

namespace Content.Server._WG.Augments;

/// <summary>On a body whose augments go in once its custom body is fitted, as that decides which limbs it has.</summary>
[RegisterComponent]
public sealed partial class WGAugmentsPendingComponent : Component
{
    /// <summary>The profile whose augments go in.</summary>
    [ViewVariables]
    public HumanoidCharacterProfile Profile = default!;

    /// <summary>The player that spawned as this body meanwhile.</summary>
    public WGAugmentSpawn? Spawn;
}

/// <summary>A player spawned as a character: the player, the profile it spawned with and, if it is the selected one, where that is.</summary>
public sealed record WGAugmentSpawn(NetUserId User, HumanoidCharacterProfile Profile, WGAugmentSpawnSlot? Slot);

/// <summary>The character slot a player spawned from, its stored profile and its mind.</summary>
public sealed record WGAugmentSpawnSlot(int Slot, HumanoidCharacterProfile Selected, EntityUid Mind);
