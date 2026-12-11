using Content.Shared.NPC.Prototypes;
using Robust.Shared.Audio;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Server._WG.Numob;

/// <summary>Makes the mob grow uneasy, hold, flee or fight as hostiles or feared mobs come near.</summary>
[RegisterComponent]
public sealed partial class MobWaryComponent : Component
{
    /// <summary>Whether the mob flees or fights when a threat comes too close.</summary>
    [DataField]
    public MobWaryReaction Reaction;

    /// <summary>Factions whose members the mob treats as threats.</summary>
    [DataField]
    public List<ProtoId<NpcFactionPrototype>> Fears = new();

    /// <summary>The mob notices threats within this range.</summary>
    [DataField]
    public float NoticeRange = 10f;

    /// <summary>The mob reacts to a threat within this range.</summary>
    [DataField]
    public float ReactRange = 5f;

    /// <summary>A cornered mob with a melee weapon fights a threat within this range, else it holds.</summary>
    [DataField]
    public float PanicRange = 2f;

    /// <summary>A fleeing mob holds once it is this far from the threat.</summary>
    [DataField]
    public float RunDistance = 10f;

    /// <summary>How long the mob holds, keeps an unseen threat in mind, and stays provoked after a hit.</summary>
    [DataField]
    public TimeSpan HoldTime = TimeSpan.FromSeconds(12);

    /// <summary>How long an uneasy fighter waits before it attacks a threat outside react range.</summary>
    [DataField]
    public TimeSpan Patience = TimeSpan.FromSeconds(6);

    /// <summary>How long a fleeing mob fights or stays cornered before it flees again.</summary>
    [DataField]
    public TimeSpan FightTime = TimeSpan.FromSeconds(6);

    /// <summary>React range multiplier while the threat charges the mob.</summary>
    [DataField]
    public float RushScale = 1.5f;

    /// <summary>Played when the mob grows uneasy and alerts allies. Null uses its interaction popup sound.</summary>
    [DataField]
    public SoundSpecifier? NoticeSound;

    /// <summary>The mob's wary state.</summary>
    [ViewVariables]
    public MobWaryState State;

    /// <summary>When the mob entered its wary state.</summary>
    [ViewVariables]
    public TimeSpan StateSince;

    /// <summary>The threat the mob is wary of.</summary>
    [ViewVariables]
    public EntityUid? Threat;

    /// <summary>Where the threat was last seen.</summary>
    [ViewVariables]
    public EntityCoordinates ThreatPosition = EntityCoordinates.Invalid;

    /// <summary>When the threat was last seen.</summary>
    [ViewVariables]
    public TimeSpan LastSeen;

    /// <summary>Threat distance at the last sample, to tell whether it charges.</summary>
    [ViewVariables]
    public float SampleDistance;

    /// <summary>When <see cref="SampleDistance"/> was taken.</summary>
    [ViewVariables]
    public TimeSpan SampleAt;

    /// <summary>The threat the mob fights, claimed as aggro under <see cref="MobWarySystem.WaryAggro"/>.</summary>
    [ViewVariables]
    public EntityUid? Aggroed;

    /// <summary>Until then a cornered mob holds instead of fleeing.</summary>
    [ViewVariables]
    public TimeSpan CorneredUntil;

    /// <summary>Until then, after a hit, a mob without a hard leash reacts to threats outside its leash.</summary>
    [ViewVariables]
    public TimeSpan ProvokedUntil;

    /// <summary>When the mob is next checked.</summary>
    [ViewVariables]
    public TimeSpan NextCheck;
}

/// <summary>What a wary mob does when a threat comes too close.</summary>
public enum MobWaryReaction : byte
{
    Flee,
    Fight,
}

/// <summary>A wary mob's state.</summary>
public enum MobWaryState : byte
{
    Calm,
    Uneasy,
    Hold,
    Flee,
    Fight,
}
