using Content.Shared.Damage.Components;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._WG.Liquids;

/// <summary>Marks a planet map where a swimmer can descend.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class WGSwimSurfaceComponent : Component;

/// <summary>Marks the underwater map, including the shallows at the foot of an island.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class WGSwimBelowComponent : Component;

/// <summary>Only the sender's own character can change levels.</summary>
[Serializable, NetSerializable]
public sealed class WGSwimRequest : EntityEventArgs
{
    public bool Ascending;
}

/// <summary>Stamina reserved just below combat paralysis so a tired swimmer can still reach shore.</summary>
public static class WGSwimming
{
    public const float MinimumDepth = 1f;
    public const float EffortPerSecond = 3f;

    /// <summary>Remaining stamina available for keeping the swimmer's face above water.</summary>
    public static float Reserve(StaminaComponent stamina) =>
        stamina.Critical ? 0f : Math.Max(0f, stamina.CritThreshold - 0.1f - stamina.StaminaDamage);
}
