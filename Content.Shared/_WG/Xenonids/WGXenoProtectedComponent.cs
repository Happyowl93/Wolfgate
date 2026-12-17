using Robust.Shared.GameStates;

namespace Content.Shared._WG.Xenonids;

/// <summary>Marks ship propulsion that xenonids cannot operate, corrode or damage.</summary>
[RegisterComponent, NetworkedComponent, UnsavedComponent]
public sealed partial class WGXenoProtectedComponent : Component;

/// <summary>Marks a shuttle with anchored propulsion, including engines outside the client's view.</summary>
[RegisterComponent, NetworkedComponent, UnsavedComponent]
public sealed partial class WGXenoShipPropulsionComponent : Component;
