using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Content.Client._WG.CharacterStudio;
using Content.Client._WG.CharacterStudio.UI;
using Content.Client._WG.CustomMarkings.UI;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared._WG.BodyRig;
using Content.Shared._WG.CustomMarkings;
using Content.Shared._WG.GearMounts;
using Content.Shared.Inventory;
using Content.Shared.Preferences;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using ClientBodyRigSystem = Content.Client._WG.BodyRig.BodyRigSystem;
using ServerBodyRigSystem = Content.Server._WG.BodyRig.BodyRigSystem;

namespace Content.IntegrationTests.Tests._WG.CharacterStudio;

/// <summary>The character studio as a player uses it, through its own controls.</summary>
[TestOf(typeof(CharacterStudioWindow))]
public sealed class CharacterStudioTest : InteractionTest
{
    private HumanoidCharacterProfile _profile = default!;
    private CharacterStudioWindow _window = default!;

    public override async Task Setup()
    {
        await base.Setup();
        _profile = HumanoidCharacterProfile.DefaultWithSpecies("Human");
        await Client.WaitPost(() => _window = Open());
        await RunTicks(10);
    }

    // Not an override of TearDown(), which runs once the pair is back in the pool; this runs before it is returned.
    [TearDown]
    public async Task CloseStudio()
    {
        // Closed without its question about unsaved edits.
        await Client.WaitPost(() =>
        {
            typeof(CharacterStudioWindow).GetField("_closeConfirmed", Private)!.SetValue(_window, true);
            _window.Close();
        });
        await RunTicks(5);
    }

    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    private StudioDocument Doc => _window.Document;

    /// <summary>Opens the studio on the test's character, which wears what it is told to.</summary>
    private CharacterStudioWindow Open()
    {
        var window = new CharacterStudioWindow(() => _profile)
        {
            OnBodyChanged = hash => _profile = _profile.WithBodyRig(hash),
            OnWornChanged = worn => _profile = _profile.WithCustomMarkings(worn),
        };
        window.OpenCentered();
        return window;
    }

    private EntityUid?[] Dolls => (EntityUid?[]) typeof(CharacterStudioWindow).GetField("_dolls", Private)!.GetValue(_window)!;

    private T Control<T>(string field) where T : Control
    {
        return GetControlFromField<T>(field, _window);
    }

    private async Task Click(string field)
    {
        var control = Control<BaseButton>(field);
        Assert.That(control.Disabled, Is.False, $"{field} is disabled: {control.ToolTip}");
        await ClickControl(control);
    }

    private async Task Pick(StudioPick pick)
    {
        await Client.WaitPost(() => _window.Pick(pick));
        await RunTicks(1);
    }

    /// <summary>Drags a part's row onto another row.</summary>
    private async Task Drag(int part, StudioPick onto)
    {
        await Client.WaitPost(() =>
        {
            var tree = Control<StudioLayerTree>("_tree");
            var row = tree.Rows.Single(r => r.Layer == onto);
            var at = row.GlobalPosition + new Vector2(10, row.Height / 2);
            tree.Drag(part, at, false);
            tree.Drag(part, at, true);
        });
        await RunTicks(1);
    }

    /// <summary>How many of a part's pixels are drawn.</summary>
    private static int Opaque(BodyRigPart part)
    {
        return Enumerable.Range(0, part.Pixels.Length / 4).Count(i => part.Pixels[i * 4 + 3] != 0);
    }

    private static IEnumerable<Control> Descendants(Control control)
    {
        foreach (var child in control.Children)
        {
            yield return child;
            foreach (var deeper in Descendants(child))
            {
                yield return deeper;
            }
        }
    }

    private async Task WaitFor(Func<bool> done, int tries = 80)
    {
        for (var i = 0; i < tries && !done(); i++)
        {
            await RunTicks(5);
        }
    }

    [Test]
    public async Task BuildDrawSaveAndWear()
    {
        var bodies = CEntMan.System<ClientBodyRigSystem>();
        var server = SEntMan.System<ServerBodyRigSystem>();

        await Client.WaitAssertion(() =>
        {
            Assert.That(Doc.Body, Is.Null, "A character opens with its species' body.");
            Assert.That(Dolls, Has.All.Not.Null, "A preview doll is missing.");
            Assert.That(Control<Control>("_speciesPanel").Visible, Is.True);
        });

        await Click("_customButton");
        await RunTicks(10);
        await Client.WaitAssertion(() =>
        {
            Assert.That(Doc.Body?.Parts, Has.Count.EqualTo(BodyRigHuman.Parts), "The body starts as the species' parts.");
            Assert.That(Dolls.All(d => bodies.IsWorn(d!.Value)), Is.True, "The dolls wear the body.");
            Assert.That(Control<Control>("_partPanel").Visible, Is.True, "Its first part is picked.");
        });

        // Draw on a part: the torso, in the middle of the canvas.
        var before = Doc.Body!.Parts[0].Pixels;
        await ClickControl(Control<CustomMarkingCanvas>("_canvas"));
        var drawn = Doc.Body!.Parts[0].Pixels;
        Assert.That(drawn, Is.Not.SameAs(before));
        Assert.That(drawn, Is.Not.EqualTo(before), "The pencil drew on the part.");

        await Click("_undoButton");
        Assert.That(Doc.Body!.Parts[0].Pixels, Is.EqualTo(before), "Undo takes it back.");
        await Click("_redoButton");
        Assert.That(Doc.Body!.Parts[0].Pixels, Is.EqualTo(drawn), "Redo brings it back.");

        // A new part, drawn from nothing, given a kind and what it does.
        await Click("_addPart");
        var tail = Doc.Body!.Parts.Count - 1;
        Assert.That(_window.Picked, Is.EqualTo(StudioPick.Part(tail)));
        Assert.That(Opaque(Doc.Body.Parts[tail]), Is.Zero);
        await ClickControl(Control<CustomMarkingCanvas>("_canvas"));
        Assert.That(Opaque(Doc.Body!.Parts[tail]), Is.Positive, "An empty part can be drawn on.");

        Assert.That(Control<CheckBox>("_holds").Disabled, Is.True, "Decoration can't hold.");
        await Client.WaitPost(() =>
        {
            Doc.EditBody(body => StudioBody.SetKind(body, tail, BodyRigKind.Tail));
            _window.Pick(StudioPick.Part(tail));
        });
        await RunTicks(1);
        await Click("_holds");
        await Click("_moves");
        Assert.Multiple(() =>
        {
            Assert.That(BodyRigRules.Can(Doc.Body!.Parts[tail], BodyRigAbility.Holds), Is.True);
            Assert.That(BodyRigRules.Can(Doc.Body.Parts[tail], BodyRigAbility.Moves), Is.True);
            Assert.That(Control<Label>("_summary").Text, Does.Contain("3 hands"));
        });

        // Attached by dragging its row, but never to what hangs from it.
        Assert.That(Doc.Body!.Parts[tail].Parent, Is.EqualTo(0), "It hangs from the part that was picked.");
        await Drag(tail, StudioPick.Part(1));
        Assert.That(Doc.Body!.Parts[tail].Parent, Is.EqualTo(1));
        await Drag(1, StudioPick.Part(tail));
        Assert.That(Doc.Body!.Parts[1].Parent, Is.Not.EqualTo(tail), "A loop is refused.");

        // A marking on it, in the same studio.
        await Click("_addMarking");
        Assert.That(Doc.Markings, Has.Count.EqualTo(1));
        var key = Doc.Markings[0].Key;
        Assert.That(_window.Picked, Is.EqualTo(StudioPick.Marking(key)));
        await ClickControl(Control<CustomMarkingCanvas>("_canvas"));
        Assert.That(Doc.Marking(key)!.Art!.IsBlank(), Is.False, "The marking was drawn on.");
        await RunTicks(10);
        Assert.That(Control<Button>("_errorButton").Visible, Is.False, Control<Button>("_errorButton").Text);

        await Click("_wearButton");
        await WaitFor(() => _profile.BodyRig != null && _profile.CustomMarkings.Count > 0);
        Assert.That(_profile.BodyRig, Is.Not.Null, $"Not worn: {Control<Label>("_status").Text}");
        Assert.That(_profile.CustomMarkings, Has.Count.EqualTo(1));
        Assert.That(Doc.BodyUnsaved, Is.False);
        Assert.That(Doc.Markings[0].Unsaved, Is.False);

        Task<BodyRigData?> loading = default!;
        await Server.WaitPost(() => loading = server.GetBody(_profile.BodyRig!));
        await WaitFor(() => loading.IsCompleted);
        var stored = await loading;
        Assert.That(stored, Is.Not.Null, "The server can't load the saved body.");
        Assert.Multiple(() =>
        {
            Assert.That(stored!.Parts, Has.Count.EqualTo(BodyRigHuman.Parts + 1));
            Assert.That(stored.Parts[tail].Parent, Is.EqualTo(1));
            Assert.That(BodyRigRules.Can(stored.Parts[tail], BodyRigAbility.Moves), Is.True);
            Assert.That(stored.Parts[0].Pixels, Is.EqualTo(Doc.Body!.Parts[0].Pixels));
            Assert.That(ServerBodyRigSystem.Hash(stored), Is.EqualTo(_profile.BodyRig), "The stored body hashes differently.");
        });

        // Everything is saved, so it closes without asking and takes its dolls along.
        var dolls = Dolls.Select(d => d!.Value).ToList();
        await Client.WaitPost(() => _window.Close());
        await RunTicks(2);
        await Client.WaitAssertion(() =>
        {
            Assert.That(_window.IsOpen, Is.False, "A saved studio closes without asking.");
            Assert.That(dolls.Any(d => CEntMan.EntityExists(d)), Is.False, "A preview doll outlived the studio.");
        });

        // Opened again, the character is as it was left.
        await Client.WaitPost(() => _window = Open());
        await WaitFor(() => Doc.Body != null && Doc.Markings.All(m => m.Art != null));
        Assert.That(Doc.Body?.Parts, Has.Count.EqualTo(BodyRigHuman.Parts + 1), "The worn body opens with the studio.");
        Assert.That(Doc.Markings, Has.Count.EqualTo(1));
        Assert.That(Doc.CanUndo, Is.False, "Opening what is worn is no edit.");
        Assert.That(Doc.BodyUnsaved, Is.False);
    }

    /// <summary>
    /// Leaving the name box renames the part, which lists the layers again: the row under the cursor has to still be
    /// there for the click that did it.
    /// </summary>
    [Test]
    public async Task RenamingKeepsTheClickedRow()
    {
        await Click("_customButton");
        var name = Control<LineEdit>("_partName");
        var tree = Control<StudioLayerTree>("_tree");
        StudioLayerRow row = default!;
        await Client.WaitPost(() =>
        {
            row = tree.Rows.Single(r => r.Layer == StudioPick.Part(2));
            name.GrabKeyboardFocus();
            name.Text = "Renamed";
            name.ReleaseKeyboardFocus();
        });
        await RunTicks(1);
        Assert.That(Doc.Body!.Parts[0].Name, Is.EqualTo("Renamed"));
        Assert.That(tree.Rows.Single(r => r.Layer == StudioPick.Part(2)), Is.SameAs(row));
        await ClickControl(row);
        Assert.That(_window.Picked, Is.EqualTo(StudioPick.Part(2)));
        Assert.That(tree.Rows.Where(r => r.Pressed).Select(r => r.Layer), Is.EqualTo(new[] { StudioPick.Part(2) }));
    }

    /// <summary>Making the body custom, then editing it, can all be undone, down to the species' own body.</summary>
    [Test]
    public async Task BodyStepsUndo()
    {
        await Click("_customButton");
        await RunTicks(10);
        await Pick(StudioPick.Part(3));
        await Click("_copyPart");
        await Click("_removePart");
        await Click("_removePart");
        Assert.That(Doc.Body!.Parts, Has.Count.EqualTo(BodyRigHuman.Parts - 1));
        for (var i = 0; i < 3; i++)
        {
            await Click("_undoButton");
        }

        Assert.That(Doc.Body!.Parts, Has.Count.EqualTo(BodyRigHuman.Parts));
        await Click("_undoButton");
        await RunTicks(10);
        Assert.That(Doc.Body, Is.Null);
        Assert.That(Doc.CanUndo, Is.False);
        Assert.That(Dolls.Any(d => CEntMan.System<ClientBodyRigSystem>().IsWorn(d!.Value)), Is.False, "The dolls are back in the species' body.");
    }

    /// <summary>
    /// Clothing mode dresses a limb garment by garment: the dolls get an outfit, the others keep what they wear, and
    /// a kind's and side's own clothing follows them until it is changed.
    /// </summary>
    [Test]
    public async Task ClothingModeDressesLimbs()
    {
        await Click("_customButton");
        await RunTicks(10);
        var leg = Doc.Body!.Parts.FindIndex(p => p.Kind == BodyRigKind.Leg && p.Side == BodyRigSide.Left);
        await Pick(StudioPick.Part(leg));
        Assert.That(Control<Control>("_clothingPanel").Visible, Is.False);
        await Client.WaitPost(() => _window.SetMode(StudioMode.Clothing));
        await RunTicks(10);
        Assert.That(Control<Control>("_clothingPanel").Visible, Is.True);
        Assert.That(Control<OptionButton>("_outfit").SelectedId, Is.Not.Zero, "The dolls are dressed, so what is set is seen.");
        Assert.That(StudioBody.Dressing(Doc.Body!, leg, 0), Is.EqualTo(StudioDressing.Worn));
        Assert.That(StudioBody.Dressing(Doc.Body!, leg, 2), Is.EqualTo(StudioDressing.Uncovered), "Gloves have no legs.");

        await Click("_clothingBare");
        Assert.That(Doc.Body!.Parts[leg].Wears, Is.EqualTo(new[] { BodyRigWear.None, BodyRigWear.LLeg, BodyRigWear.LLeg, BodyRigWear.LLeg }),
            "Only the garment worked on changes.");
        Assert.That(StudioBody.Dressing(Doc.Body!, leg, 0), Is.EqualTo(StudioDressing.Bare));

        await Client.WaitPost(() => _window.SetWear(BodyRigWear.RLeg));
        await RunTicks(5);
        var other = Doc.Body!.Parts.FindIndex(p => p.Kind == BodyRigKind.Leg && p.Side == BodyRigSide.Right);
        Assert.That(StudioBody.Dressing(Doc.Body!, System.Math.Max(leg, other), 0), Is.EqualTo(StudioDressing.Near), "The earlier leg gets what hangs loose.");

        await Click("_clothingAuto");
        Assert.That(Doc.Body!.Parts[leg].Wears, Has.All.EqualTo(BodyRigWear.LLeg));
        await Click("_undoButton");
        Assert.That(Doc.Body!.Parts[leg].Wears[0], Is.EqualTo(BodyRigWear.RLeg));
        await Client.WaitAssertion(() =>
        {
            var body = StudioDocument.Copy(Doc.Body!);
            StudioBody.SetKind(body, leg, BodyRigKind.Arm);
            StudioBody.SetSide(body, leg, BodyRigSide.Right);
            Assert.That(body.Parts[leg].Wears, Is.EqualTo(new[] { BodyRigWear.RLeg, BodyRigWear.RArm, BodyRigWear.RArm, BodyRigWear.RArm }),
                "What was set by hand stays.");
            Assert.That(Doc.Body!.Parts[leg].Wears[1], Is.EqualTo(BodyRigWear.LLeg), "A copy doesn't share what it wears.");

            body.Parts[leg].Depth = new[] { BodyRigDepth.Front, BodyRigDepth.Front, BodyRigDepth.Behind, BodyRigDepth.Front };
            Assert.That(StudioBody.Dressing(body, leg, 1), Is.EqualTo(StudioDressing.Unreachable));
        });
    }

    /// <summary>A gear mount starts in the middle of its part, dressed dolls wear gear on it, and the body's cap is kept.</summary>
    [Test]
    public async Task PartsHaveGearMounts()
    {
        const string type = "WGGearMountPack";
        await Click("_customButton");
        await Client.WaitPost(() => _window.SetMode(StudioMode.Clothing));
        await Client.WaitPost(() => _window.SetMode(StudioMode.Draw));
        await RunTicks(10);

        async Task Give(int part, string mount)
        {
            await Pick(StudioPick.Part(part));
            await Client.WaitPost(() => _window.SetMount(mount));
            await RunTicks(30);
        }

        var leg = Doc.Body!.Parts.FindIndex(p => p.Kind == BodyRigKind.Leg);
        var mount = Control<OptionButton>("_mount");
        await Give(leg, type);
        var slot = WGGearMount.SlotName(leg, type);
        await Client.WaitAssertion(() =>
        {
            var inventory = CEntMan.System<InventorySystem>();
            Assert.Multiple(() =>
            {
                Assert.That(mount.SelectedId, Is.Not.Zero);
                Assert.That(Control<Button>("_placeMount").Visible, Is.True);
                Assert.That(Doc.Body!.GetAnchor(BodyRigAnchorSlot.Mount, leg)!.Y, Has.All.GreaterThan(0), "A leg is below the middle.");
                Assert.That(Control<Button>("_errorButton").Visible, Is.False);
                Assert.That(inventory.TryGetSlotEntity(Dolls[0]!.Value, slot, out _), Is.True, "The doll shows the gear.");
            });
        });

        await Click("_placeMount");
        Assert.That(Control<OptionButton>("_anchorSlot").ItemCount, Is.GreaterThan(1));

        await Client.WaitPost(() => _window.SetMode(StudioMode.Draw));
        await Give(0, "WGGearMountBand");
        await Pick(StudioPick.Part(1));
        Assert.That(mount.Disabled, Is.True, "The body has all the mounts it may.");

        await Give(leg, "");
        Assert.Multiple(() =>
        {
            Assert.That(mount.Disabled, Is.False);
            Assert.That(Doc.Body!.GetAnchor(BodyRigAnchorSlot.Mount, leg), Is.Null, "The anchor goes with the mount.");
        });
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.System<InventorySystem>().HasSlot(Dolls[0]!.Value, slot), Is.False);
        });
    }

    /// <summary>
    /// The window's parts stay inside it, and it fits a 1280x720 screen, whatever is picked. Every layout settles
    /// instead of asking for another one each frame.
    /// </summary>
    [Test]
    public async Task FitsTheScreen()
    {
        await Click("_customButton");
        await RunTicks(5);
        await Click("_addMarking");
        var marking = StudioPick.Marking(Doc.Markings[0].Key);
        foreach (var (pick, mode) in new[]
                 {
                     (StudioPick.Body, StudioMode.Draw), (StudioPick.Part(0), StudioMode.Draw), (StudioPick.Part(5), StudioMode.Draw),
                     (marking, StudioMode.Draw), (StudioPick.Part(5), StudioMode.Clothing),
                 })
        {
            await Pick(pick);
            await Client.WaitPost(() => _window.SetMode(mode));
            await RunTicks(1);
            await Client.WaitAssertion(() =>
            {
                _window.SetSize = new Vector2(1240, 690);
                _window.Measure(new Vector2(1240, 690));
                _window.Arrange(UIBox2.FromDimensions(Vector2.Zero, new Vector2(1240, 690)));
                var canvas = Control<Control>("_canvas");
                var host = canvas.Parent!;
                Assert.That(canvas.Size.X, Is.EqualTo(canvas.Size.Y), "The canvas is square.");
                Assert.That(canvas.Size.X, Is.LessThanOrEqualTo(host.Size.X));
                Assert.That(canvas.Size.Y, Is.LessThanOrEqualTo(host.Size.Y));
                Assert.That(canvas.Size.X, Is.GreaterThanOrEqualTo(256), $"The canvas has room to draw in, in {mode} with {pick} picked: {host.Size}.");
                foreach (var view in _window.Contents.Children.SelectMany(Descendants).OfType<StudioDollView>())
                {
                    Assert.That(view.Parent!.Size.Y, Is.GreaterThanOrEqualTo(128), "The dolls are shown whole.");
                }

                foreach (var field in new[] { "_undoButton", "_wearButton", "_addMarking", "_errorButton", "_status", "_partName", "_colour" })
                {
                    var control = Control<Control>(field);
                    if (!control.VisibleInTree)
                        continue;

                    var at = control.GlobalPosition - _window.GlobalPosition + control.Size;
                    Assert.That(at.X, Is.LessThanOrEqualTo(1240), $"{field} fits horizontally with {pick} picked");
                    Assert.That(at.Y, Is.LessThanOrEqualTo(690), $"{field} fits vertically with {pick} picked");
                }
            });
            await RunTicks(3);
            await Client.WaitAssertion(() =>
                Assert.That(Control<CustomMarkingCanvas>("_canvas").Parent!.IsMeasureValid, Is.True, "The canvas lays out again every frame."));
        }
    }

    /// <summary>Saving one thing after another waits out the server's cooldowns instead of failing on them.</summary>
    [Test]
    public async Task SavesOneAfterAnother()
    {
        for (var i = 0; i < 2; i++)
        {
            await Click("_addMarking");
            await ClickControl(Control<CustomMarkingCanvas>("_canvas"));
        }

        Assert.That(Doc.Markings, Has.Count.EqualTo(2));
        await Client.WaitPost(() => _window.Save(true, false));
        for (var i = 0; i < 60 && Doc.Markings.Any(m => m.Unsaved); i++)
        {
            await RunTicks(5);
            await Task.Delay(50);
        }

        Assert.That(Doc.Markings.Any(m => m.Unsaved), Is.False, Control<Label>("_status").Text);
        await RunTicks(5);
        // Both are drawn alike, so the character wears the one drawing once.
        Assert.That(_profile.CustomMarkings, Has.Count.EqualTo(1));
        Assert.That(_profile.BodyRig, Is.Null, "Drawing markings alone leaves the species' body.");
    }

    /// <summary>Once the creator moved on to another character, saving no longer puts anything on one.</summary>
    [Test]
    public async Task ReleasedSavesToTheLibraryOnly()
    {
        await Click("_addMarking");
        await ClickControl(Control<CustomMarkingCanvas>("_canvas"));
        await Client.WaitPost(() => _window.Release());
        Assert.That(Control<Button>("_wearButton").Disabled, Is.True);
        await Click("_saveButton");
        await WaitFor(() => !Doc.Markings[0].Unsaved);
        Assert.That(Doc.Markings[0].Entry, Is.Not.Null, Control<Label>("_status").Text);
        Assert.That(_profile.CustomMarkings, Is.Empty);
    }
}
