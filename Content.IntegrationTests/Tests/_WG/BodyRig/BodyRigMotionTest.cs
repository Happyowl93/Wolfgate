using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client._WG.CustomMarkings;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared._WG.BodyRig;
using Content.Shared._WG.CustomMarkings;
using Content.Shared.Humanoid;
using Content.Shared.Inventory;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Maths;
using SixLabors.ImageSharp.PixelFormats;
using ClientBodyRigSystem = Content.Client._WG.BodyRig.BodyRigSystem;
using ServerBodyRigSystem = Content.Server._WG.BodyRig.BodyRigSystem;

namespace Content.IntegrationTests.Tests._WG.BodyRig;

/// <summary>A body with a walking animation shows it while it walks, with its clothing, its items and its markings.</summary>
[TestOf(typeof(ClientBodyRigSystem))]
public sealed class BodyRigMotionTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    // Art stays cached by hash on a pooled client, so no other fixture may use it.
    private const string Marking = "3a1b0d933a1b0d933a1b0d933a1b0d933a1b0d933a1b0d933a1b0d933a1b0d93";

    private BodyRigData _rig = default!;
    private ClientBodyRigSystem _bodies = default!;
    private SpriteSystem _sprites = default!;
    private int _head;
    private int _leg;

    public override async Task Setup()
    {
        await base.Setup();
        _bodies = CEntMan.System<ClientBodyRigSystem>();
        _sprites = CEntMan.System<SpriteSystem>();
        await Client.WaitPost(() => _rig = _bodies.Template("Human", Sex.Male)!);
        Assert.That(_rig, Is.Not.Null, "The client couldn't read the human art.");
        _rig = _rig.Clone();
        _head = _rig.Parts.FindIndex(p => p.Kind == BodyRigKind.Head);
        _leg = _rig.Parts.FindIndex(p => p.Kind == BodyRigKind.Leg && p.Side == BodyRigSide.Left);

        // The head bobs down in the first frame, and a leg is lifted in the second.
        var walk = new BodyRigAnimation();
        walk.Frames.Add(new BodyRigFrame { Parts = { new BodyRigFramePart { Part = _head, X = new[] { 1, 1, 1, 1 }, Y = new[] { 2, 2, 2, 2 } } } });
        walk.Frames.Add(new BodyRigFrame { Parts = { new BodyRigFramePart { Part = _leg, Y = new[] { -3, -3, -3, -3 } } } });
        _rig.Animations.Add(walk);
        Assert.That(BodyRigRules.Validate(_rig, BodyRigRules.Limits.Default), Is.Null);

        var hash = ServerBodyRigSystem.Hash(_rig);
        await Client.WaitPost(() =>
        {
            CustomMarkingResources.For(Client.ResolveDependency<IResourceCache>()).Store(Marking, Covering().ToPng());
            _bodies.Remember(hash, _rig);
        });
        await Server.WaitAssertion(() =>
        {
            var inventory = SEntMan.System<InventorySystem>();
            foreach (var (item, slot) in new[] { ("ClothingUniformJumpsuitColorGrey", "jumpsuit"), ("ClothingHeadHatWelding", "head") })
            {
                var worn = SEntMan.SpawnEntity(item, SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates);
                Assert.That(inventory.TryEquip(SPlayer, worn, slot, true, true), Is.True, item);
            }

            var humanoid = SEntMan.GetComponent<HumanoidAppearanceComponent>(SPlayer);
            humanoid.BodyRig = hash;
            humanoid.CustomMarkings = new List<CustomMarking> { new(Marking, CustomMarkingPlacement.Skin) };
            SEntMan.Dirty(SPlayer, humanoid);
        });
        await AddGravity();
        await RunTicks(20);
        await Client.WaitAssertion(() => Assert.That(_bodies.IsWorn(CPlayer), Is.True));
    }

    private SpriteComponent Sprite => CEntMan.GetComponent<SpriteComponent>(CPlayer);

    private SpriteComponent.Layer Layer(string key)
    {
        Assert.That(_sprites.LayerMapTryGet((CPlayer, Sprite), key, out var index, false), Is.True, key);
        return (SpriteComponent.Layer) Sprite[index];
    }

    /// <summary>The layers of what is worn in a slot, without those that only bend others.</summary>
    private List<string> Worn(string slot, bool displacement)
    {
        return CEntMan.GetComponent<Content.Client.Inventory.InventorySlotsComponent>(CPlayer)
            .VisualLayerKeys[slot].Where(key => key.EndsWith("-displacement") == displacement).ToList();
    }

    [Test]
    public async Task FramesSwapTheArt()
    {
        RSI standing = default!;
        RSI marking = default!;
        Vector2 hat = default;
        await Client.WaitPost(() =>
        {
            standing = Layer(ClientBodyRigSystem.BodyKey).ActualRsi!;
            marking = Layer(CustomMarkingSystem.LayerKey(0)).ActualRsi!;
            hat = Layer(Worn("head", false)[0]).Offset;
            Assert.That(Worn("jumpsuit", true), Is.Not.Empty, "The uniform is refitted.");
            _bodies.ShowFrames(CPlayer, BodyRigTrigger.Walk, 0);
        });
        await RunTicks(10);
        await Client.WaitAssertion(() =>
        {
            var posed = _bodies.PoseOf(CPlayer);
            Assert.That(posed?.Index, Is.Zero);
            Assert.Multiple(() =>
            {
                Assert.That(posed!.Body, Is.Not.Null.And.Not.SameAs(standing));
                foreach (var key in new[] { ClientBodyRigSystem.BehindKey, ClientBodyRigSystem.BodyKey, ClientBodyRigSystem.FrontKey })
                {
                    Assert.That(Layer(key).ActualRsi, Is.SameAs(posed.Body), key);
                }

                foreach (var key in Worn("jumpsuit", true))
                {
                    Assert.That(Layer(key).ActualRsi, Is.SameAs(posed.Maps), key);
                }

                foreach (var key in Worn("head", false))
                {
                    Assert.That((Layer(key).Offset - hat - new Vector2(1, -2) / 32).Length(), Is.LessThan(0.001f), "The hat goes with the head.");
                }

                Assert.That(Layer(CustomMarkingSystem.LayerKey(0)).ActualRsi, Is.Not.SameAs(marking), "The marking goes with the head.");
            });

            _bodies.ShowFrames(CPlayer, BodyRigTrigger.Walk, 1);
        });
        await RunTicks(10);
        await Client.WaitAssertion(() =>
        {
            Assert.That(_bodies.PoseOf(CPlayer)?.Index, Is.EqualTo(1));
            Assert.That((Layer(Worn("head", false)[0]).Offset - hat).Length(), Is.LessThan(0.001f), "The head doesn't move here.");
        });

        // Put on while a frame shows, a garment is fitted to that frame.
        await Server.WaitAssertion(() =>
        {
            var coat = SEntMan.SpawnEntity("ClothingOuterCoatLab", SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates);
            Assert.That(SEntMan.System<InventorySystem>().TryEquip(SPlayer, coat, "outerClothing", true, true), Is.True);
        });
        await RunTicks(10);
        await Client.WaitAssertion(() =>
        {
            Assert.That(Worn("outerClothing", true), Is.Not.Empty);
            foreach (var key in Worn("outerClothing", true))
            {
                Assert.That(Layer(key).ActualRsi, Is.SameAs(_bodies.PoseOf(CPlayer)!.Maps));
            }

            _bodies.Stand(CPlayer);
        });
        await RunTicks(10);
        await Client.WaitAssertion(() =>
        {
            Assert.That(_bodies.TryGetWorn(CPlayer, out var variant), Is.True);
            Assert.Multiple(() =>
            {
                Assert.That(_bodies.PoseOf(CPlayer), Is.Null);
                Assert.That(Layer(ClientBodyRigSystem.BodyKey).ActualRsi, Is.SameAs(standing));
                Assert.That(Layer(CustomMarkingSystem.LayerKey(0)).ActualRsi, Is.SameAs(marking));
                foreach (var key in Worn("jumpsuit", true).Concat(Worn("outerClothing", true)))
                {
                    Assert.That(Layer(key).ActualRsi, Is.SameAs(variant!.Maps), key);
                }
            });
        });
    }

    [Test]
    public async Task PlaysWhileMoving()
    {
        var seen = new HashSet<int>();

        async Task Watch(int ticks)
        {
            seen.Clear();
            for (var i = 0; i < ticks; i++)
            {
                await RunTicks(1);
                await Client.WaitPost(() => seen.Add(_bodies.PoseOf(CPlayer)?.Index ?? -1));
            }
        }

        await Watch(20);
        Assert.That(seen, Is.EquivalentTo(new[] { -1 }), "It stands still.");

        await SetMovementKey(DirectionFlag.East, BoundKeyState.Down);
        await Watch(60);
        Assert.That(seen, Does.Contain(0).And.Contain(1), "It walks through all of its frames.");

        await SetMovementKey(DirectionFlag.East, BoundKeyState.Up);
        await RunTicks(5);
        await Watch(20);
        Assert.That(seen, Is.EquivalentTo(new[] { -1 }), "It stands again.");
    }

    [Test]
    public async Task MarkingsMoveWithTheirParts()
    {
        await Client.WaitAssertion(() =>
        {
            var art = new CustomMarkingArt();
            art.SetPixel(0, 0, 3, 4, Red);
            art.SetGlow(0, 0, 3, 4, true);
            art.SetPixel(0, 0, 3, 6, Blue);
            art.SetPixel(0, 1, 0, 0, Red);

            // Two pixels that end in one place: the one of the higher rank stays, whichever is moved first.
            var moved = art.Moved((facing, _, y) => facing == 1 ? (new Vector2i(-1, 0), 0) : y == 4 ? (new Vector2i(0, 2), 5) : (Vector2i.Zero, 1));
            Assert.Multiple(() =>
            {
                Assert.That(moved.GetPixel(0, 0, 3, 6), Is.EqualTo(Red));
                Assert.That(moved.IsGlowing(0, 0, 3, 6), Is.True);
                Assert.That(moved.GetPixel(0, 0, 3, 4).A, Is.Zero);
                Assert.That(moved.GetPixel(0, 1, 0, 0).A, Is.Zero, "It left the canvas.");
                Assert.That(art.GetPixel(0, 0, 3, 4), Is.EqualTo(Red), "What it was made from stays.");
            });
        });
    }

    private static readonly Rgba32 Red = new(255, 0, 0, 255);
    private static readonly Rgba32 Blue = new(0, 0, 255, 255);

    private static CustomMarkingArt Covering()
    {
        var art = new CustomMarkingArt();
        for (var facing = 0; facing < CustomMarkingRules.Facings; facing++)
        {
            for (var y = 0; y < art.Size; y++)
            {
                for (var x = 0; x < art.Size; x++)
                {
                    art.SetPixel(0, facing, x, y, Red);
                }
            }
        }

        return art;
    }
}
