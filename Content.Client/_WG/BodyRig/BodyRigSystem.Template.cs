using System.Linq;
using Content.Shared._WG.BodyRig;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Markings;
using Content.Shared.Humanoid.Prototypes;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations;
using Robust.Shared.Utility;

namespace Content.Client._WG.BodyRig;

// The body a custom one starts from: a species' ten base parts, or all a character's doll draws, with its legs, eyes
// and markings, so that making it custom changes nothing to look at.
public sealed partial class BodyRigSystem
{
    /// <summary>The species layers a template is made of, in <see cref="BodyRigHuman.States"/> order.</summary>
    private static readonly HumanoidVisualLayers[] TemplateLayers =
    {
        HumanoidVisualLayers.Chest, HumanoidVisualLayers.Head, HumanoidVisualLayers.RArm, HumanoidVisualLayers.LArm,
        HumanoidVisualLayers.RLeg, HumanoidVisualLayers.LLeg, HumanoidVisualLayers.LFoot, HumanoidVisualLayers.RFoot,
        HumanoidVisualLayers.LHand, HumanoidVisualLayers.RHand,
    };

    /// <summary>The other layers a doll's looks are on, by the template part they are attached to.</summary>
    private static readonly Dictionary<HumanoidVisualLayers, int> LookLayers = new()
    {
        [HumanoidVisualLayers.Eyes] = Head,
        [HumanoidVisualLayers.Snout] = Head,
        [HumanoidVisualLayers.HeadSide] = Head,
        [HumanoidVisualLayers.HeadTop] = Head,
        [HumanoidVisualLayers.Special] = Head,
        [HumanoidVisualLayers.Tail] = Torso,
        [HumanoidVisualLayers.TailBehind] = Torso,
        [HumanoidVisualLayers.TailOversuit] = Torso,
        [HumanoidVisualLayers.TailExtras] = Torso,
        [HumanoidVisualLayers.Wings] = Torso,
        [HumanoidVisualLayers.UndergarmentTop] = Torso,
        [HumanoidVisualLayers.UndergarmentBottom] = Torso,
        [HumanoidVisualLayers.UndergarmentSocks] = Torso,
        [HumanoidVisualLayers.RArmExtension] = 2,
        [HumanoidVisualLayers.LArmExtension] = 3,
    };

    private const int Torso = 0;
    private const int Head = 1;

    /// <summary>Looks are gathered on a canvas this much larger than the frame on every side, as tails and wings reach out of it.</summary>
    private const int LookMargin = (BodyRigRules.MaxCanvas - BodyRigRules.FrameSize) / 2;

    private BodyRigHuman? _human;
    private List<byte[]>? _humanSheets;
    private bool _humanFailed;

    /// <summary>A sprite layer of a doll that its template keeps.</summary>
    private sealed class Look
    {
        /// <summary>The template part it is, or is attached to.</summary>
        public int Limb;

        /// <summary>Whether it is that part's own art.</summary>
        public bool Base;

        /// <summary>Whether it is a marking on that part's own layer, not on another layer attached to it.</summary>
        public bool OnLimb;

        public string Name = "";
        public int Index;
        public RSI Rsi = default!;
        public string State = "";
        public Vector2i Offset;
        public Color Colour;
        public BodyRigTint Tint;
        public BodyRigDepth Depth;

        /// <summary>The map and the outlines a marking on reshaped legs is drawn with; none on others.</summary>
        public (RSI Rsi, string State)? Map;

        public bool Cut;
    }

    /// <summary>The human reference, read from the shipped human sprites the first time it is needed.</summary>
    private BodyRigHuman? GetHuman()
    {
        if (_human != null || _humanFailed)
            return _human;

        var path = SpriteSpecifierSerializer.TextureRoot / BodyRigHuman.Rsi;
        var art = ReadStates(path, BodyRigHuman.States);
        var sheets = new List<byte[]>();
        foreach (var state in BodyRigHuman.States)
        {
            if (!art.TryGetValue(state, out var read) || ToSheet(read) is not { } sheet)
            {
                Log.Error($"Custom bodies need {state} of {path}, which is missing.");
                _humanFailed = true;
                return null;
            }

            sheets.Add(sheet);
        }

        _humanSheets = sheets;
        return _human = new BodyRigHuman(sheets);
    }

    /// <summary>
    /// A body to start a custom one from. Made of a doll's sprite, it is all the doll draws but its hair: the parts
    /// it has, its eyes and its markings as decoration on them. Without one it is the species' own base parts, or the
    /// human ones for a species whose ten aren't all 32x32 sheets. What takes the skin or eye colour keeps doing so.
    /// </summary>
    public BodyRigData? Template(ProtoId<SpeciesPrototype> species, Sex sex, EntityUid? doll = null)
    {
        if (GetHuman() == null || _humanSheets == null)
            return null;

        var rig = SpeciesSheets(species, sex, out var skin) is { } sheets
            ? BodyRigHuman.Template(sheets, skin)
            : BodyRigHuman.Template(_humanSheets, new[] { true, true, true, true, true, true, true, true, true, true });

        for (var p = 0; p < rig.Parts.Count; p++)
        {
            rig.Parts[p].Name = Loc.GetString($"wg-body-rig-human-{BodyRigHuman.States[p].Replace('_', '-')}");
        }

        if (doll is { } uid && TryComp<HumanoidAppearanceComponent>(uid, out var humanoid) && TryComp<SpriteComponent>(uid, out var sprite))
            AddLooks(rig, humanoid, (uid, sprite));

        return rig;
    }

    /// <summary>A species' base part sheets in <see cref="BodyRigHuman.States"/> order, or null if one is missing.</summary>
    private List<byte[]>? SpeciesSheets(ProtoId<SpeciesPrototype> species, Sex sex, out bool[] skin)
    {
        skin = new bool[BodyRigHuman.Parts];
        if (!_proto.TryIndex(species, out var speciesProto)
            || !_proto.TryIndex<HumanoidSpeciesBaseSpritesPrototype>(speciesProto.SpriteSet, out var baseSprites))
        {
            return null;
        }

        var states = new (ResPath Rsi, string State)[BodyRigHuman.Parts];
        for (var p = 0; p < BodyRigHuman.Parts; p++)
        {
            var layer = TemplateLayers[p];
            if (!baseSprites.Sprites.TryGetValue(layer, out var id)
                || !_proto.TryIndex<HumanoidSpeciesSpriteLayer>(HumanoidVisualLayersExtension.GetSexMorph(layer, sex, id), out var sprite)
                || sprite.BaseSprite is not SpriteSpecifier.Rsi rsi)
            {
                return null;
            }

            states[p] = (SpriteSpecifierSerializer.TextureRoot / rsi.RsiPath, rsi.RsiState);
            skin[p] = sprite.MatchSkin;
        }

        var sheets = new byte[BodyRigHuman.Parts][];
        foreach (var group in Enumerable.Range(0, BodyRigHuman.Parts).GroupBy(p => states[p].Rsi))
        {
            var art = ReadStates(group.Key, group.Select(p => states[p].State).ToList());
            foreach (var p in group)
            {
                if (!art.TryGetValue(states[p].State, out var read) || ToSheet(read) is not { } sheet)
                    return null;

                sheets[p] = sheet;
            }
        }

        return sheets.ToList();
    }

    #region Looks

    /// <summary>Gives a species' template what a doll of the character draws, if the doll draws any of the parts.</summary>
    private void AddLooks(BodyRigData rig, HumanoidAppearanceComponent humanoid, Entity<SpriteComponent> doll)
    {
        var looks = FindLooks(humanoid, doll);
        if (!looks.Exists(look => look.Base))
            return;

        var art = ReadLooks(looks);
        var large = BodyRigRules.MaxCanvas;
        var limbs = new byte[BodyRigHuman.Parts][];
        for (var p = 0; p < limbs.Length; p++)
        {
            limbs[p] = new byte[BodyRigRules.SheetBytes(large)];
            foreach (var look in looks)
            {
                if (look.Base && look.Limb == p)
                    Stamp(limbs[p], look, art, look.Tint != BodyRigTint.None, null);
            }
        }

        // A species whose own layer for a part is blank wears a marking there instead, as an IPC does: that is the part.
        var tints = new BodyRigTint[BodyRigHuman.Parts];
        for (var p = 0; p < limbs.Length; p++)
        {
            tints[p] = looks.Find(look => look.Base && look.Limb == p)?.Tint ?? BodyRigTint.None;
            if (!Blank(limbs[p]))
                continue;

            var worn = looks.FindAll(look => !look.Base && look.Limb == p && look.Depth == BodyRigDepth.Body && look.OnLimb);
            tints[p] = worn.Count > 0 && worn.TrueForAll(look => look.Tint == BodyRigTint.Skin) ? BodyRigTint.Skin : BodyRigTint.None;
            foreach (var look in worn)
            {
                Stamp(limbs[p], look, art, tints[p] != BodyRigTint.None, limbs);
                looks.Remove(look);
            }
        }

        var parts = new List<(BodyRigPart Part, int Index)>();
        for (var p = 0; p < limbs.Length; p++)
        {
            rig.Parts[p].Pixels = limbs[p];
            rig.Parts[p].Tint = tints[p];
            parts.Add((rig.Parts[p], _sprite.LayerMapTryGet(doll.AsNullable(), TemplateLayers[p], out var index, false) ? index : int.MaxValue));
        }

        looks.RemoveAll(look => look.Base);
        foreach (var group in Group(looks, Math.Min(Limits.MaxParts, BodyRigRules.MaxPartsCap) - BodyRigHuman.Parts))
        {
            var first = group[0];
            var tint = group.TrueForAll(look => look.Tint == first.Tint) ? first.Tint : BodyRigTint.None;
            var part = new BodyRigPart
            {
                Name = BodyRigRules.CleanName(first.Name),
                Pixels = new byte[BodyRigRules.SheetBytes(large)],
                Tint = tint,
                Parent = group.TrueForAll(look => look.Limb == first.Limb) ? first.Limb : Torso,
            };
            foreach (var look in group)
            {
                Stamp(part.Pixels, look, art, tint != BodyRigTint.None, limbs);
            }

            if (Blank(part.Pixels))
                continue;

            // Clothing lies over a marking as over the part it is on.
            part.WearAll(BodyRigWear.Under);
            Array.Fill(part.Depth, first.Depth);
            rig.Parts.Add(part);
            parts.Add((part, first.Index));
        }

        var order = 0;
        foreach (var (part, _) in parts.OrderBy(entry => entry.Index))
        {
            Array.Fill(part.Order, order++);
        }

        Fit(rig);
    }

    /// <summary>Every layer of a doll its template keeps, lowest drawn first. Hair stays a sprite of its own.</summary>
    private List<Look> FindLooks(HumanoidAppearanceComponent humanoid, Entity<SpriteComponent> doll)
    {
        var looks = new List<Look>();
        for (var p = 0; p < TemplateLayers.Length; p++)
        {
            if (MakeLook(doll, TemplateLayers[p], humanoid) is { } look)
            {
                look.Limb = p;
                look.Base = true;
                looks.Add(look);
            }
        }

        foreach (var (layer, limb) in LookLayers)
        {
            if (MakeLook(doll, layer, humanoid) is not { } look)
                continue;

            look.Limb = limb;
            look.Name = Loc.GetString(layer == HumanoidVisualLayers.Eyes ? "wg-body-rig-look-eyes" : "wg-body-rig-look-other");
            if (layer == HumanoidVisualLayers.Eyes && Same(look.Colour, humanoid.EyeColor))
                look.Tint = BodyRigTint.Eyes;

            looks.Add(look);
        }

        foreach (var worn in humanoid.MarkingSet.Markings.Values)
        {
            foreach (var marking in worn)
            {
                if (!_markings.TryGetMarking(marking, out var prototype)
                    || prototype.MarkingCategory is MarkingCategories.Hair or MarkingCategories.FacialHair or MarkingCategories.Genital)
                    continue;

                var limb = Array.IndexOf(TemplateLayers, prototype.BodyPart);
                var onLimb = limb >= 0;
                if (!onLimb && !LookLayers.TryGetValue(prototype.BodyPart, out limb))
                    continue;

                foreach (var sprite in prototype.Sprites)
                {
                    // The humanoid system keys each marking sprite's layer this way.
                    if (sprite is not SpriteSpecifier.Rsi rsi || MakeLook(doll, $"{prototype.ID}-{rsi.RsiState}", humanoid) is not { } look)
                        continue;

                    look.Limb = limb;
                    look.OnLimb = onLimb;
                    look.Name = Loc.GetString($"marking-{prototype.ID}");
                    looks.Add(look);
                }
            }
        }

        // Placed among the clothing layers as the sprite has them.
        var chest = _sprite.LayerMapTryGet(doll.AsNullable(), HumanoidVisualLayers.Chest, out var at, false) ? at : int.MinValue;
        var suit = _sprite.LayerMapTryGet(doll.AsNullable(), "outerClothing", out at, false) ? at : int.MaxValue;
        foreach (var look in looks)
        {
            if (!look.Base)
                look.Depth = look.Index < chest ? BodyRigDepth.Behind : look.Index > suit ? BodyRigDepth.Front : BodyRigDepth.Body;
        }

        looks.Sort((a, b) => a.Index.CompareTo(b.Index));
        return looks;
    }

    /// <summary>A layer of a doll as it is drawn, or null when it isn't.</summary>
    private Look? MakeLook(Entity<SpriteComponent> doll, object key, HumanoidAppearanceComponent humanoid)
    {
        var sprite = doll.AsNullable();
        var found = key is Enum layerKey
            ? _sprite.LayerMapTryGet(sprite, layerKey, out var index, false)
            : _sprite.LayerMapTryGet(sprite, (string) key, out index, false);

        if (!found
            || doll.Comp[index] is not SpriteComponent.Layer { Visible: true, State.Name: { } state } layer
            || _sprite.LayerGetEffectiveRsi(sprite, index) is not { } rsi)
            return null;

        var look = new Look
        {
            Index = index,
            Rsi = rsi,
            State = state,
            Offset = new Vector2i((int) MathF.Round(layer.Offset.X * EyeManager.PixelsPerMeter),
                -(int) MathF.Round(layer.Offset.Y * EyeManager.PixelsPerMeter)),
            Colour = layer.Color,
            Tint = Same(layer.Color, humanoid.SkinColor) ? BodyRigTint.Skin : BodyRigTint.None,
        };

        if (key is string name && _sprite.LayerMapTryGet(sprite, $"{name}-displacement", out var map, false)
            && doll.Comp[map] is SpriteComponent.Layer { State.Name: { } mapState }
            && _sprite.LayerGetEffectiveRsi(sprite, map) is { } mapRsi)
        {
            look.Map = (mapRsi, mapState);
            look.Cut = _sprite.LayerMapTryGet(sprite, $"{name}-legmask", out _, false);
        }

        return look;
    }

    private static bool Same(Color a, Color b)
    {
        return a.WithAlpha(1f).ToArgb() == b.WithAlpha(1f).ToArgb();
    }

    private Dictionary<(ResPath, string), StateArt> ReadLooks(List<Look> looks)
    {
        var wanted = new Dictionary<ResPath, HashSet<string>>();
        foreach (var look in looks)
        {
            wanted.GetOrNew(look.Rsi.Path).Add(look.State);
            if (look.Map is { } map)
                wanted.GetOrNew(map.Rsi.Path).Add(map.State);
        }

        var art = new Dictionary<(ResPath, string), StateArt>();
        foreach (var (path, states) in wanted)
        {
            foreach (var (state, read) in ReadStates(path, states))
            {
                art[(path, state)] = read;
            }
        }

        return art;
    }

    /// <summary>
    /// Draws a look over a sheet of the large canvas, its frame in the middle.
    /// </summary>
    /// <param name="own">Whether the part takes the look's colour itself, so it isn't drawn in.</param>
    /// <param name="limbs">What a marking on reshaped legs is cut to.</param>
    private static void Stamp(byte[] sheet, Look look, Dictionary<(ResPath, string), StateArt> art, bool own, byte[][]? limbs)
    {
        if (!art.TryGetValue((look.Rsi.Path, look.State), out var state))
            return;

        StateArt? map = null;
        if (look.Map is { } reshaped)
            art.TryGetValue((reshaped.Rsi.Path, reshaped.State), out map);

        if (map?.Size != state.Size)
            map = null;

        const int canvas = BodyRigRules.MaxCanvas;
        var colour = own ? Color.White.WithAlpha(look.Colour.A) : look.Colour;
        var cornerX = canvas / 2 - state.Size.X / 2 + look.Offset.X;
        var cornerY = canvas / 2 - state.Size.Y / 2 + look.Offset.Y;
        for (var f = 0; f < BodyRigRules.Facings; f++)
        {
            var pixels = state.Facing(f);
            var shifts = map?.Facing(f);
            for (var y = 0; y < state.Size.Y; y++)
            {
                for (var x = 0; x < state.Size.X; x++)
                {
                    int fromX = x, fromY = y;
                    var here = (y * state.Size.X + x) * 4;
                    if (shifts != null)
                    {
                        fromX += shifts[here] - 128;
                        fromY += shifts[here + 1] - 128;
                        if (shifts[here + 3] == 0 || fromX < 0 || fromY < 0 || fromX >= state.Size.X || fromY >= state.Size.Y)
                            continue;
                    }

                    var from = (fromY * state.Size.X + fromX) * 4;
                    int toX = cornerX + x, toY = cornerY + y;
                    if (pixels[from + 3] == 0 || toX < 0 || toY < 0 || toX >= canvas || toY >= canvas)
                        continue;

                    var to = BodyRigRules.PixelIndex(canvas, f, toX, toY);
                    if (look.Cut && limbs != null && !OnLeg(limbs, look.Limb, to))
                        continue;

                    Blend(sheet, to, pixels[from] * colour.R, pixels[from + 1] * colour.G, pixels[from + 2] * colour.B,
                        pixels[from + 3] * colour.A / byte.MaxValue);
                }
            }
        }
    }

    /// <summary>Whether a pixel is on a leg or the foot that goes with it.</summary>
    private static bool OnLeg(byte[][] limbs, int limb, int pixel)
    {
        var right = TemplateLayers[limb] is HumanoidVisualLayers.RLeg or HumanoidVisualLayers.RFoot;
        var leg = Array.IndexOf(TemplateLayers, right ? HumanoidVisualLayers.RLeg : HumanoidVisualLayers.LLeg);
        var foot = Array.IndexOf(TemplateLayers, right ? HumanoidVisualLayers.RFoot : HumanoidVisualLayers.LFoot);
        return limbs[leg][pixel + 3] != 0 || limbs[foot][pixel + 3] != 0;
    }

    /// <summary>Draws one colour over a pixel, straight alpha.</summary>
    private static void Blend(byte[] sheet, int at, float r, float g, float b, float alpha)
    {
        var below = sheet[at + 3] / (float) byte.MaxValue;
        var sum = alpha + below * (1 - alpha);
        if (sum <= 0)
            return;

        sheet[at] = (byte) Math.Clamp((r * alpha + sheet[at] * below * (1 - alpha)) / sum + 0.5f, 0, byte.MaxValue);
        sheet[at + 1] = (byte) Math.Clamp((g * alpha + sheet[at + 1] * below * (1 - alpha)) / sum + 0.5f, 0, byte.MaxValue);
        sheet[at + 2] = (byte) Math.Clamp((b * alpha + sheet[at + 2] * below * (1 - alpha)) / sum + 0.5f, 0, byte.MaxValue);
        sheet[at + 3] = (byte) Math.Clamp(sum * byte.MaxValue + 0.5f, 0, byte.MaxValue);
    }

    private static bool Blank(byte[] sheet)
    {
        for (var i = 3; i < sheet.Length; i += 4)
        {
            if (sheet[i] != 0)
                return false;
        }

        return true;
    }

    /// <summary>
    /// The looks that become a part together: those of one marking in one colour, unless that makes more parts than
    /// there is room for; then whatever lies on the same part, and in the end whatever draws at the same depth.
    /// </summary>
    private static List<List<Look>> Group(List<Look> looks, int room)
    {
        for (var level = 0; ; level++)
        {
            var groups = looks.GroupBy(look => level switch
            {
                0 => (look.Name, look.Limb, look.Depth, look.Tint),
                1 => ("", look.Limb, look.Depth, look.Tint),
                2 => ("", look.Limb, look.Depth, BodyRigTint.None),
                _ => ("", Torso, look.Depth, BodyRigTint.None),
            }).Select(group => group.ToList()).ToList();

            if (groups.Count <= room)
                return groups;

            if (level >= 3)
                return groups.GetRange(0, Math.Max(0, room));
        }
    }

    /// <summary>Cuts a large template down to the frame, unless something in it reaches out of that.</summary>
    private void Fit(BodyRigData rig)
    {
        const int size = BodyRigRules.FrameSize;
        rig.Canvas = BodyRigRules.MaxCanvas;
        rig.FrameX = rig.FrameY = LookMargin;
        var reaches = rig.Parts.Exists(part => Enumerable.Range(0, part.Pixels.Length / 4).Any(i =>
        {
            int x = i % (rig.Canvas * 2) % rig.Canvas, y = i / (rig.Canvas * 2) % rig.Canvas;
            return part.Pixels[i * 4 + 3] != 0
                   && (x < LookMargin || y < LookMargin || x >= LookMargin + size || y >= LookMargin + size);
        }));

        if (reaches && Limits.MaxCanvas >= BodyRigRules.MaxCanvas)
            return;

        foreach (var part in rig.Parts)
        {
            var cut = new byte[BodyRigRules.SheetBytes(size)];
            for (var f = 0; f < BodyRigRules.Facings; f++)
            {
                for (var y = 0; y < size; y++)
                {
                    Array.Copy(part.Pixels, BodyRigRules.PixelIndex(rig.Canvas, f, LookMargin, LookMargin + y),
                        cut, BodyRigRules.PixelIndex(size, f, 0, y), size * 4);
                }
            }

            part.Pixels = cut;
        }

        rig.Canvas = size;
        rig.FrameX = rig.FrameY = 0;
    }

    #endregion
}
