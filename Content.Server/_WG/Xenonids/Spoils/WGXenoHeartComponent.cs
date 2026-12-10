namespace Content.Server._WG.Xenonids.Spoils;

/// <summary>
/// A xeno heart for a research server. The server pays its full points for the first heart of each caste it is given
/// in a round and half as much again for every repeat (<see cref="WGXenoHeartLogComponent"/>).
/// </summary>
[RegisterComponent, Access(typeof(WGXenoHeartSystem), typeof(WGXenoSpoilsSystem))]
public sealed partial class WGXenoHeartComponent : Component
{
    [DataField(required: true)]
    public int Points;

    /// <summary>The caste it was cut from; set at dissection, the heart's own prototype when spawned loose.</summary>
    [ViewVariables]
    public string? Caste;
}

/// <summary>How many hearts of each caste a research server has taken this round.</summary>
[RegisterComponent, Access(typeof(WGXenoHeartSystem))]
public sealed partial class WGXenoHeartLogComponent : Component
{
    [ViewVariables]
    public Dictionary<string, int> Taken = new();
}
