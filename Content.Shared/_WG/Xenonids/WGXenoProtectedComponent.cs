using Robust.Shared.GameStates;

namespace Content.Shared._WG.Xenonids;

/// <summary>Marks ship propulsion that xenonids cannot operate, corrode or damage.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class WGXenoProtectedComponent : Component;
