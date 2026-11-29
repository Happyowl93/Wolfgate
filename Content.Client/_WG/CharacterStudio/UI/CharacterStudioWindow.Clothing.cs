using Content.Client._WG.CustomMarkings;
using Content.Client._WG.CustomMarkings.UI;
using Content.Client._WG.Stylesheets;
using Content.Shared._WG.BodyRig;
using Content.Shared._WG.CustomMarkings;
using Content.Shared.Inventory;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Utility;

namespace Content.Client._WG.CharacterStudio.UI;

// Clothing mode: which part of each garment a limb wears. The canvas colours the limbs as the human figure's parts
// they take cloth from, and hatches those that wear nothing of the garment.
public sealed partial class CharacterStudioWindow
{
    private static readonly Color HatchColour = Color.Black.WithAlpha(0.55f);

    /// <summary>The garment worked on, an index in <see cref="BodyRigRules.WarpedSlots"/>.</summary>
    private int _garment;

    /// <summary>Per pixel of the body's canvas in the facing shown, the part on top, or -1.</summary>
    private int[] _clothingPixels = Array.Empty<int>();

    private readonly Button[] _garmentButtons = new Button[BodyRigRules.WarpedSlots.Length];
    private Control _clothingPanel = default!;
    private Control _coloursCard = default!;
    private Label _clothingLimb = default!;
    private RichTextLabel _clothingNote = default!;
    private RichTextLabel _clothingUnworn = default!;
    private StudioWearsFigure _figure = default!;
    private Button _clothingBare = default!;
    private Button _clothingUnder = default!;
    private Button _clothingAll = default!;
    private Button _clothingAuto = default!;

    private Control BuildClothingPanel()
    {
        var group = new ButtonGroup();
        var garments = Row();
        for (var s = 0; s < _garmentButtons.Length; s++)
        {
            var slot = s;
            _garmentButtons[s] = new Button
            {
                Text = Loc.GetString($"wg-character-studio-slot-{BodyRigRules.WarpedSlots[s].ToLowerInvariant()}"),
                ToggleMode = true,
                Group = group,
                Pressed = s == 0,
                HorizontalExpand = true,
                StyleClasses = { StyleWolfgate.StyleClassCreatorToggle },
            };
            _garmentButtons[s].OnPressed += _ => SetGarment(slot);
            garments.AddChild(_garmentButtons[s]);
        }

        _clothingLimb = new Label { ClipText = true, StyleClasses = { StyleWolfgate.StyleClassCreatorHeading } };
        _clothingNote = new RichTextLabel { HorizontalExpand = true };
        _clothingUnworn = new RichTextLabel { HorizontalExpand = true };
        _figure = new StudioWearsFigure { ToolTip = Loc.GetString("wg-character-studio-wears-tooltip") };
        _figure.Picked += SetWear;
        _clothingBare = TextButton("wg-character-studio-clothing-bare", () => SetWear(BodyRigWear.None));
        _clothingUnder = TextButton("wg-character-studio-clothing-under", () => SetWear(BodyRigWear.Under));
        _clothingAll = TextButton("wg-character-studio-clothing-all", () => EditPart(part => part.WearAll(part.Wears[_garment])));
        _clothingAuto = TextButton("wg-character-studio-clothing-auto",
            () => EditPart(part => part.WearAll(BodyRigRules.DefaultWear(part.Kind, part.Side))));
        foreach (var button in new[] { _clothingBare, _clothingUnder, _clothingAll, _clothingAuto })
        {
            button.HorizontalExpand = true;
        }

        return Column(
            Heading("wg-character-studio-mode-clothing"),
            garments,
            _clothingLimb,
            _figure,
            _clothingNote,
            Row(_clothingBare, _clothingUnder, _clothingAll, _clothingAuto),
            _clothingUnworn);
    }

    /// <summary>Puts the dolls in an outfit if they have none, so what is set here is seen.</summary>
    private void EnterClothing()
    {
        if (_outfit.SelectedId == 0)
            _outfit.SelectId(PlainOutfit);
    }

    /// <summary>Picks the garment the limbs are dressed in.</summary>
    public void SetGarment(int slot)
    {
        _garment = slot;
        RebuildDolls();
    }

    /// <summary>Has the picked limb wear a human part's share of the garment.</summary>
    public void SetWear(BodyRigWear wear)
    {
        var slot = _garment;
        EditPart(part => part.Wears[slot] = wear);
    }

    private void FillClothing(BodyRigData body)
    {
        for (var s = 0; s < _garmentButtons.Length; s++)
        {
            _garmentButtons[s].Pressed = s == _garment;
        }

        var slot = BodyRigRules.WarpedSlots[_garment];
        var garment = Loc.GetString($"wg-character-studio-garment-{slot.ToLowerInvariant()}");
        var part = PickedPart;
        _figure.Slot = _garment;
        _figure.Wears = part?.Wears[_garment] ?? BodyRigWear.None;
        _figure.Locked = part == null;
        var missing = part == null ? Loc.GetString("wg-character-studio-reason-pick-part") : null;
        Allow(_clothingBare, Loc.GetString("wg-character-studio-clothing-bare-tooltip"), missing);
        Allow(_clothingUnder, Loc.GetString("wg-character-studio-clothing-under-tooltip"), missing);
        Allow(_clothingAll, Loc.GetString("wg-character-studio-clothing-all-tooltip"), missing);
        Allow(_clothingAuto, Loc.GetString("wg-character-studio-clothing-auto-tooltip"), missing);
        if (part == null)
        {
            _clothingLimb.Text = Loc.GetString("wg-character-studio-clothing-pick");
            _clothingNote.SetMessage(FormattedMessage.FromUnformatted(Loc.GetString("wg-character-studio-clothing-note")));
        }
        else
        {
            _clothingLimb.Text = PartName(_pick.Id);
            var twin = StudioBody.Twin(body, _pick.Id, _garment);
            var dressing = StudioBody.Dressing(body, _pick.Id, _garment).ToString().ToLowerInvariant();
            _clothingNote.SetMessage(FormattedMessage.FromUnformatted(Loc.GetString($"wg-character-studio-dressing-{dressing}",
                ("garment", garment),
                ("area", Loc.GetString($"wg-character-studio-wear-{part.Wears[_garment].ToString().ToLowerInvariant()}")),
                ("other", twin < 0 ? string.Empty : PartName(twin)))));
        }

        // What nobody wears can't be seen on the dolls.
        var worn = _dolls[0] is { } doll && _entMan.EntityExists(doll)
                   && _entMan.System<InventorySystem>().TryGetSlotEntity(doll, slot, out _);
        _clothingUnworn.Visible = !worn;
        _clothingUnworn.SetMessage(FormattedMessage.FromUnformatted(Loc.GetString("wg-character-studio-clothing-unworn", ("garment", garment))));
    }

    /// <summary>Picks the limb drawn on top at a pixel of the canvas, past any marking.</summary>
    private void PickLimb(Vector2i pixel)
    {
        if (_doc.Body is not { } body)
            return;

        var at = Art.Size == body.Canvas ? pixel : pixel + new Vector2i(body.FrameX, body.FrameY);
        if (!CustomMarkingArt.InFrame(at.X, at.Y, body.Canvas) || _clothingPixels.Length != body.Canvas * body.Canvas)
            return;

        var part = _clothingPixels[at.Y * body.Canvas + at.X];
        if (part >= 0)
            Pick(StudioPick.Part(part));
    }

    private void UpdateClothingPixels()
    {
        if (_mode != StudioMode.Clothing || _doc.Body is not { } body)
        {
            _clothingPixels = Array.Empty<int>();
            return;
        }

        var pixels = new int[body.Canvas * body.Canvas];
        Array.Fill(pixels, -1);
        foreach (var part in CustomMarkingSystem.RigOrder(body, Facing))
        {
            if (_hidden.Contains(part))
                continue;

            for (var i = 0; i < pixels.Length; i++)
            {
                if (BodyRigRules.Opaque(body.Parts[part], body.Canvas, Facing, i % body.Canvas, i / body.Canvas))
                    pixels[i] = part;
            }
        }

        _clothingPixels = pixels;
    }

    private void DrawClothing(DrawingHandleScreen handle, BodyRigData body, float cell)
    {
        if (_clothingPixels.Length != body.Canvas * body.Canvas)
            return;

        for (var i = 0; i < _clothingPixels.Length; i++)
        {
            var index = _clothingPixels[i];
            if (index < 0 || index >= body.Parts.Count)
                continue;

            var part = body.Parts[index];
            int x = i % body.Canvas, y = i / body.Canvas;
            var at = FromBody(new Vector2i(x, y));
            var box = CustomMarkingCanvas.Cells((int) at.X, (int) at.Y, 1, cell);
            var picked = PickedPart != null && _pick.Id == index;
            if (part.Depth[Facing] == BodyRigDepth.Body && BodyRigRules.Covers(_garment, part.Wears[_garment]))
                handle.DrawRect(box, StudioWearsFigure.ColourOf(part.Wears[_garment]).WithAlpha(picked ? 0.85f : 0.5f));
            else if ((x + y) % 3 == 0 && (picked || part.Wears[_garment] != BodyRigWear.Under))
                handle.DrawRect(box, picked ? Color.White.WithAlpha(0.7f) : HatchColour);
        }
    }
}
