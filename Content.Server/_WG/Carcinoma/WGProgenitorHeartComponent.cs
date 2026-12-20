using Content.Shared._WG.Contracts;
using Content.Shared.FixedPoint;
using Robust.Shared.Prototypes;

namespace Content.Server._WG.Carcinoma;

/// <summary>A finite supply of progenitor ichor defended by the Gut's immune system.</summary>
[RegisterComponent]
public sealed partial class WGProgenitorHeartComponent : Component
{
    /// <summary>One response per half minute of attended pumping.</summary>
    [DataField(required: true)]
    public List<WGHeartWave> Waves = new();

    /// <summary>Public orders posted once, when this heart first yields ichor.</summary>
    [DataField]
    public List<ProtoId<WGContractPrototype>> Orders = new();

    /// <summary>Maximum simultaneous defenders from this heart.</summary>
    [DataField]
    public int MaxAlive = 10;

    /// <summary>Survivors count against later waves even after a container swap.</summary>
    public readonly HashSet<EntityUid> Defenders = new();

    /// <summary>Hatch after the death event, even when the collector is detached.</summary>
    public readonly List<(Vector2i Tile, int Count)> Broods = new();

    /// <summary>Accelerated heartbeat attached to the heart after the first tenth is drawn.</summary>
    public EntityUid? Heartbeat;

    /// <summary>Number of waves started.</summary>
    public int NextWave;

    /// <summary>Whole seconds pumped across all containers.</summary>
    public int Seconds;

    /// <summary>Actual volume collected, including partially filled containers.</summary>
    public FixedPoint2 Delivered;
}

/// <summary>Defenders and cumulative yield at the end of one interval.</summary>
[DataDefinition]
public sealed partial class WGHeartWave
{
    /// <summary>Units available by the end of this wave.</summary>
    [DataField(required: true)]
    public int Yield;

    /// <summary>Spawn order, highest priority first.</summary>
    [DataField(required: true)]
    public List<EntProtoId> Guards = new();
}

/// <summary>Separates each heart's Numob coordination from the surrounding wildlife.</summary>
[RegisterComponent]
public sealed partial class WGHeartDefenderComponent : Component
{
    /// <summary>Quicken nearby pack members from this heart.</summary>
    [DataField]
    public bool Conductor;

    /// <summary>Number of swarmers released once on death, subject to the live defender cap.</summary>
    [DataField]
    public int BroodSize;

    /// <summary>Intact specimen shed once by a specialist raised by the heart.</summary>
    [DataField]
    public EntProtoId? Specimen;

    /// <summary>Whether a conductor is currently in sight.</summary>
    public bool Quickened;

    /// <summary>Heart that raised this defender.</summary>
    public EntityUid? Heart;
}
