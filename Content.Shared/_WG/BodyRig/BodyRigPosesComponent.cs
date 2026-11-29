using Content.Shared.Actions;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._WG.BodyRig;

/// <summary>On a humanoid whose custom body has poses: what they are, the actions that strike them and the one held.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(BodyRigPoseSystem))]
public sealed partial class BodyRigPosesComponent : Component
{
    /// <summary>The body's poses, in order.</summary>
    [AutoNetworkedField]
    public List<BodyRigPoseInfo> Poses = new();

    /// <summary>The actions that strike them, in the same order.</summary>
    [AutoNetworkedField]
    public List<EntityUid> Actions = new();

    /// <summary>The place of the pose held among <see cref="Poses"/>, or -1 for none.</summary>
    [AutoNetworkedField]
    public int Pose = -1;

    /// <summary>When it was struck.</summary>
    [AutoNetworkedField]
    public TimeSpan Start;
}

/// <summary>What the game needs to know of a pose without its art.</summary>
/// <param name="Name">What its player calls it, without what would be markup.</param>
/// <param name="Stays">Whether it is kept while the body moves or falls.</param>
/// <param name="Ends">How long after it was struck the body stands again by itself; null for never.</param>
[Serializable, NetSerializable]
public readonly record struct BodyRigPoseInfo(string Name, bool Stays, TimeSpan? Ends);

/// <summary>Strikes a pose of the body, or drops it if it is held already.</summary>
public sealed partial class BodyRigPoseActionEvent : InstantActionEvent
{
    /// <summary>The pose's place among the body's.</summary>
    [DataField(required: true)]
    public int Pose;
}
