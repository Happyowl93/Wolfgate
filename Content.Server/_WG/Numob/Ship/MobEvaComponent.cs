using Content.Shared._WG.NpcCrew;
using Robust.Shared.Prototypes;

namespace Content.Server._WG.Numob.Ship;

/// <summary>A piece of gear a crewman wears to live and move where the ship has lost its air or gravity.</summary>
public enum MobEvaPiece : byte
{
    Suit,
    Helmet,
    Mask,
    Tank,
    Magboots,
    Jetpack,
}

/// <summary>Lets a ship's crewman fetch and wear the pressure gear aboard, and put it back after.</summary>
[RegisterComponent]
public sealed partial class MobEvaComponent : Component
{
    /// <summary>The pieces he wants, in the order he puts them on.</summary>
    [DataField]
    public List<MobEvaPiece> Pieces = new()
    {
        MobEvaPiece.Suit,
        MobEvaPiece.Helmet,
        MobEvaPiece.Mask,
        MobEvaPiece.Tank,
        MobEvaPiece.Magboots,
        MobEvaPiece.Jetpack,
    };

    /// <summary>The slots each piece may be worn in, tried in order.</summary>
    [DataField]
    public Dictionary<MobEvaPiece, List<string>> Slots = new()
    {
        { MobEvaPiece.Suit, new() { "outerClothing" } },
        { MobEvaPiece.Helmet, new() { "head" } },
        { MobEvaPiece.Mask, new() { "mask" } },
        { MobEvaPiece.Tank, new() { "suitstorage", "belt", "pocket1", "pocket2" } },
        { MobEvaPiece.Magboots, new() { "shoes" } },
        { MobEvaPiece.Jetpack, new() { "back", "suitstorage" } },
    };

    /// <summary>
    /// The pieces that take the place of what is already worn in their slot. The rest need an empty slot.
    /// </summary>
    [DataField]
    public HashSet<MobEvaPiece> Displaces = new()
    {
        MobEvaPiece.Suit,
        MobEvaPiece.Helmet,
        MobEvaPiece.Mask,
        MobEvaPiece.Magboots,
    };

    /// <summary>
    /// The pieces that move what is worn in their slot into the crewman's hand, such as the rifle where the tank goes.
    /// </summary>
    [DataField]
    public HashSet<MobEvaPiece> ToHand = new() { MobEvaPiece.Tank };

    /// <summary>
    /// The pieces only a crewman in a suit fetches, so a ship's few kits end up whole on a few crewmen and not spread
    /// one piece each over the crew.
    /// </summary>
    [DataField]
    public HashSet<MobEvaPiece> AfterSuit = new()
    {
        MobEvaPiece.Helmet,
        MobEvaPiece.Tank,
        MobEvaPiece.Magboots,
        MobEvaPiece.Jetpack,
    };

    /// <summary>
    /// The crew roles that get the suits first. Others take one only once each of these aboard has his.
    /// </summary>
    [DataField]
    public HashSet<ProtoId<WGCrewRolePrototype>> SuitFirst = new() { WGCrewRoles.Deckhand, WGCrewRoles.Engineer };

    /// <summary>The low pressure protection a suit or helmet needs to count.</summary>
    [DataField]
    public float MinProtection = 100f;

    /// <summary>Other gases, in kPa, the air may hold and still count as breathable.</summary>
    [DataField]
    public float Contaminants = 1f;

    /// <summary>Dresses when the crew is alerted to a hostile ship.</summary>
    [DataField]
    public bool DressOnAlert = true;

    /// <summary>Dresses when the ship is at battle readiness.</summary>
    [DataField]
    public bool DressOnBattle = true;

    /// <summary>Dresses when the ship has damage to repair.</summary>
    [DataField]
    public bool DressOnDamage = true;

    /// <summary>
    /// The helmsman, gunner, captain and radio officer dress ahead of a fight only while every hostile ship is
    /// farther than this. Closer, they stay at their posts until the post itself loses its air.
    /// </summary>
    [DataField]
    public float StationRange = 250f;

    /// <summary>Seconds between two searches that found nothing.</summary>
    [DataField]
    public float SearchCooldown = 5f;

    /// <summary>Seconds the ship's list of gear is kept before it is read again.</summary>
    [DataField]
    public float GearRefresh = 20f;

    /// <summary>Seconds a piece stays reserved for the crewman walking to it.</summary>
    [DataField]
    public float ClaimTime = 30f;

    /// <summary>Seconds between checks of his magboots and jetpack.</summary>
    [DataField]
    public float ToggleInterval = 1f;

    /// <summary>Puts gear taken from storage back once the ship is safe.</summary>
    [DataField]
    public bool ReturnGear = true;

    /// <summary>Seconds the ship has to stay safe before gear goes back.</summary>
    [DataField]
    public float ReturnDelay = 60f;

    /// <summary>Gear he took, with the storage it came from.</summary>
    [ViewVariables]
    public Dictionary<EntityUid, EntityUid> Taken = new();

    /// <summary>What he took off to make room, with the slot it came from.</summary>
    [ViewVariables]
    public Dictionary<EntityUid, string> Dropped = new();

    [ViewVariables]
    public TimeSpan NextSearch;

    [ViewVariables]
    public TimeSpan NextToggle;

    /// <summary>When he last had a reason to be dressed.</summary>
    [ViewVariables]
    public TimeSpan LastWanted;
}
