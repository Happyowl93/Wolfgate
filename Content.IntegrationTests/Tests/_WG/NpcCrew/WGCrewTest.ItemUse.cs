#nullable enable
using System.Numerics;
using Content.Server._WG.NpcCrew.Systems;
using Content.Server._WG.Numob;
using Content.Server.Damage.Systems;
using Content.Server.NPC.HTN;
using Content.Shared._WG.NpcCrew;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._WG.NpcCrew;

public sealed partial class WGCrewTest
{
    /// <summary>A crewman with nothing in hand or slot to fight with picks up a loaded gun lying near.</summary>
    [Test]
    public async Task UnarmedCrewPickUpLoadedGun()
    {
        var deck = await CreateDeck(new Vector2(60, 60), 11, gravity: true);
        EntityUid crew = default, loose = default;
        await Server.WaitAssertion(() =>
        {
            crew = DisarmedDeckhand(deck, "pickup");
            loose = SEntMan.SpawnAtPosition("WeaponPistolMk58", new EntityCoordinates(deck, new Vector2(3.5f, 2.5f)));
            SpawnGodmodeHostile(deck, new Vector2(7.5f, 2.5f));
        });

        var hands = Server.System<SharedHandsSystem>();
        await WaitUntil(() => hands.IsHolding(crew, loose, out _), 600, () => Describe(crew));
    }

    /// <summary>A crewman whose gun is empty, with no spare on him, reloads it from a magazine lying near.</summary>
    [Test]
    public async Task CrewReloadFromAmmoOnTheFloor()
    {
        var deck = await CreateDeck(new Vector2(60, 80), 11, gravity: true);
        EntityUid crew = default, gun = default;
        await Server.WaitAssertion(() =>
        {
            crew = DisarmedDeckhand(deck, "floorammo");
            gun = SEntMan.SpawnAtPosition("WeaponPistolMk58", new EntityCoordinates(deck, new Vector2(2.5f)));
            var slots = Server.System<ItemSlotsSystem>();
            Assert.That(slots.TryEject(gun, "gun_magazine", null, out var magazine), Is.True, "Precondition: the pistol has a magazine");
            if (slots.TryEject(gun, "gun_chamber", null, out var round))
                SEntMan.DeleteEntity(round.Value);
            Server.System<SharedTransformSystem>().SetCoordinates(magazine!.Value, new EntityCoordinates(deck, new Vector2(3.5f, 2.5f)));
            Assert.That(Server.System<SharedHandsSystem>().TryPickupAnyHand(crew, gun), Is.True);
            Assert.That(Server.System<MobInventorySystem>().GetAmmo(gun), Is.Zero, "Precondition: the pistol is empty");
            SpawnGodmodeHostile(deck, new Vector2(7.5f, 2.5f));
        });

        var inventory = Server.System<MobInventorySystem>();
        await WaitUntil(() => inventory.GetAmmo(gun) > 0, 600, () => Describe(crew));
    }

    /// <summary>A godmoded, wakeful deckhand with his weapons and spare ammunition taken off him.</summary>
    private EntityUid DisarmedDeckhand(EntityUid deck, string group)
    {
        var crew = Server.System<WGCrewSystem>().SpawnCrewman(WGCrewRoles.Deckhand,
            new EntityCoordinates(deck, new Vector2(2.5f)), group)!.Value;
        var inventory = Server.System<InventorySystem>();
        // His tank in suit storage stays: he breathes from it.
        foreach (var name in new[] { "back", "belt", "pocket1", "pocket2" })
        {
            if (inventory.TryGetSlotEntity(crew, name, out var item))
                SEntMan.DeleteEntity(item.Value);
        }

        Server.System<GodmodeSystem>().EnableGodmode(crew);
        // The deck is past the 32 tiles from the test player inside which NPCs stay awake.
        SEntMan.GetComponent<HTNComponent>(crew).SleepPlayerCheckRangeOverride = 1000f;
        Assert.That(Server.System<Content.Server._WG.Numob.MobInventorySystem>().HasWeapon(crew), Is.False, "Precondition: the deckhand has nothing to fight with");
        return crew;
    }

    private void SpawnGodmodeHostile(EntityUid deck, Vector2 position)
    {
        var hostile = SEntMan.SpawnAtPosition(Hostile, new EntityCoordinates(deck, position));
        Server.System<GodmodeSystem>().EnableGodmode(hostile);
    }
}
