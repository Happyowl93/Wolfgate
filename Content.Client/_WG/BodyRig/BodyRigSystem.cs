using System.Diagnostics.CodeAnalysis;
using Content.Client.Clickable;
using Content.Shared._WG.BodyRig;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Prototypes;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Shared.Configuration;
using Robust.Shared.ContentPack;
using Robust.Shared.Utility;

namespace Content.Client._WG.BodyRig;

/// <summary>
/// Draws custom bodies. A body is fetched from the server once per hash, baked (composites, masks, clothing maps
/// and wound overlays, <see cref="BodyRigBaker"/>) once per set of parts still attached, and kept as RSIs in
/// <see cref="BodyRigResources"/>. Bodies whose data hasn't arrived yet are drawn when it does.
/// </summary>
public sealed partial class BodyRigSystem : EntitySystem
{
    [Dependency] private IResourceCache _resCache = default!;
    [Dependency] private IResourceManager _resManager = default!;
    [Dependency] private IClickMapManager _clickMaps = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private IConfigurationManager _cfg = default!;

    /// <summary>The species layers a template is made of, in <see cref="BodyRigHuman.States"/> order.</summary>
    private static readonly HumanoidVisualLayers[] TemplateLayers =
    {
        HumanoidVisualLayers.Chest, HumanoidVisualLayers.Head, HumanoidVisualLayers.RArm, HumanoidVisualLayers.LArm,
        HumanoidVisualLayers.RLeg, HumanoidVisualLayers.LLeg, HumanoidVisualLayers.LFoot, HumanoidVisualLayers.RFoot,
        HumanoidVisualLayers.LHand, HumanoidVisualLayers.RHand,
    };

    /// <summary>The stored RSI of identity maps that displacement layers load before they get a body's own.</summary>
    public const string PlaceholderMaps = "maps";

    /// <summary>Most baked variants kept; the least recently used goes first.</summary>
    private const int MaxVariants = 64;

    private const int MaxRequested = 16;

    /// <summary>Prefix of a body made in the builder and not saved, which only this client knows.</summary>
    public const string LocalPrefix = "local-";

    private BodyRigResources _resources = default!;
    private BodyRigHuman? _human;
    private List<byte[]>? _humanSheets;
    private bool _humanFailed;

    /// <summary>Wound textures that tile, brute then burn; null where they didn't load.</summary>
    private byte[]?[]? _woundTextures;

    private const int WoundSize = 64;

    private static readonly string[] WoundTypes = { "brute", "burn" };

    private readonly Dictionary<string, BodyRigData?> _bodies = new();
    private readonly HashSet<string> _requested = new();
    private readonly List<string> _toRequest = new();
    private readonly Dictionary<(string Key, ulong Present, uint Skin), BodyRigVariant> _variants = new();
    private int _localCount;
    private int _variantCount;
    private long _useClock;

    /// <summary>Raised when a body's data arrives, by hash.</summary>
    public event Action<string>? BodyLoaded;

    public override void Initialize()
    {
        base.Initialize();

        _resources = BodyRigResources.For(_resManager);
        StorePlaceholderMaps();
        SubscribeNetworkEvent<BodyRigArtEvent>(OnArt);
        InitializeSprite();
        InitializeClothing();
        InitializeLibrary();
    }

    /// <summary>Keeps a body made in the builder under a key only this client knows, for the preview doll to wear.</summary>
    public string RegisterLocal(BodyRigData rig)
    {
        var key = $"{LocalPrefix}{++_localCount}";
        _bodies[key] = rig.Clone();
        return key;
    }

    /// <summary>Forgets a body registered with <see cref="RegisterLocal"/>.</summary>
    public void ForgetLocal(string key)
    {
        if (!key.StartsWith(LocalPrefix))
            return;

        _bodies.Remove(key);
        foreach (var variant in new List<(string, ulong, uint)>(_variants.Keys))
        {
            if (variant.Item1 == key)
                Evict(variant);
        }
    }

    /// <summary>Keeps a body the player just saved under its hash, so it shows without a trip to fetch it.</summary>
    public void Remember(string hash, BodyRigData rig)
    {
        if (!BodyRigRules.IsValidHash(hash) || _bodies.TryGetValue(hash, out var known) && known != null)
            return;

        _bodies[hash] = rig.Clone();
        BodyLoaded?.Invoke(hash);
        RefreshWearers(hash);
    }

    /// <summary>A body by hash or local key if it is here. Otherwise asks the server for it, once.</summary>
    public bool TryGetBody(string key, [NotNullWhen(true)] out BodyRigData? rig)
    {
        if (_bodies.TryGetValue(key, out rig))
            return rig != null;

        if (!BodyRigRules.IsValidHash(key))
            return false;

        if (_requested.Add(key))
            _toRequest.Add(key);

        return false;
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        while (_toRequest.Count > 0)
        {
            var count = Math.Min(_toRequest.Count, MaxRequested);
            RaiseNetworkEvent(new BodyRigArtRequestEvent(_toRequest.GetRange(0, count)));
            _toRequest.RemoveRange(0, count);
        }

        UpdateSprites();
    }

    private void OnArt(BodyRigArtEvent ev)
    {
        if (!BodyRigRules.IsValidHash(ev.Hash))
            return;

        var asked = _requested.Remove(ev.Hash);
        if (ev.Data == null)
        {
            // Also sent unasked when an admin blocks a body, so anything already here is dropped.
            _bodies[ev.Hash] = null;
            foreach (var variant in new List<(string, ulong, uint)>(_variants.Keys))
            {
                if (variant.Item1 == ev.Hash)
                    Evict(variant);
            }

            RefreshWearers(ev.Hash);
            return;
        }

        if (!asked)
            return;

        var rig = BodyRigCodec.Decode(ev.Data, BodyRigPixels.Read);
        if (rig != null && BodyRigRules.Validate(rig, BodyRigRules.Limits.Default with { MinPixels = 0 }) != null)
            rig = null;

        _bodies[ev.Hash] = rig;
        if (rig == null)
        {
            Log.Error($"Custom body {ev.Hash} didn't decode.");
            return;
        }

        BodyLoaded?.Invoke(ev.Hash);
        RefreshWearers(ev.Hash);
    }

    /// <summary>The human reference, read from the shipped human sprites the first time it is needed.</summary>
    private BodyRigHuman? GetHuman()
    {
        if (_human != null || _humanFailed)
            return _human;

        var sheets = new List<byte[]>();
        foreach (var state in BodyRigHuman.States)
        {
            var path = new ResPath($"/Textures/{BodyRigHuman.Rsi}/{state}.png");
            if (!_resManager.TryContentFileRead(path, out var stream))
            {
                Log.Error($"Custom bodies need {path}, which is missing.");
                _humanFailed = true;
                return null;
            }

            using (stream)
            {
                if (BodyRigCodec.FromPng(stream.CopyToArray(), BodyRigRules.FrameSize, BodyRigPixels.Read) is not { } sheet)
                {
                    Log.Error($"Custom bodies couldn't read {path}.");
                    _humanFailed = true;
                    return null;
                }

                sheets.Add(sheet);
            }
        }

        _humanSheets = sheets;
        return _human = new BodyRigHuman(sheets);
    }

    /// <summary>
    /// A body of a species' own base parts as it draws them, to start a custom body from. A species whose ten base
    /// parts aren't all 32x32 sheets gets the human parts instead. Parts that take the skin colour keep doing so.
    /// </summary>
    public BodyRigData? Template(ProtoId<SpeciesPrototype> species, Sex sex)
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

        var sheets = new List<byte[]>();
        for (var p = 0; p < BodyRigHuman.Parts; p++)
        {
            var layer = TemplateLayers[p];
            if (!baseSprites.Sprites.TryGetValue(layer, out var id)
                || !_proto.TryIndex<HumanoidSpeciesSpriteLayer>(HumanoidVisualLayersExtension.GetSexMorph(layer, sex, id), out var sprite)
                || sprite.BaseSprite is not SpriteSpecifier.Rsi rsi)
            {
                return null;
            }

            var path = SpriteSpecifierSerializer.TextureRoot / rsi.RsiPath / $"{rsi.RsiState}.png";
            if (!_resManager.TryContentFileRead(path, out var stream))
                return null;

            using (stream)
            {
                if (BodyRigCodec.FromPng(stream.CopyToArray(), BodyRigRules.FrameSize, BodyRigPixels.Read) is not { } sheet)
                    return null;

                sheets.Add(sheet);
            }

            skin[p] = sprite.MatchSkin;
        }

        return sheets;
    }

    /// <summary>The tiling wound textures, read once from the shipped wound sprites.</summary>
    private byte[]?[] GetWoundTextures()
    {
        if (_woundTextures != null)
            return _woundTextures;

        _woundTextures = new byte[]?[WoundTypes.Length];
        for (var i = 0; i < WoundTypes.Length; i++)
        {
            var path = new ResPath($"/Textures/_WG/BodyRig/wounds.rsi/{WoundTypes[i]}.png");
            if (!_resManager.TryContentFileRead(path, out var stream))
                continue;

            using (stream)
            {
                // A one-facing state is one square image; read it as the south facing of a half-size sheet.
                var png = stream.CopyToArray();
                if (BodyRigCodec.HasSize(png, WoundSize, WoundSize))
                    _woundTextures[i] = BodyRigCodec.FromPng(png, WoundSize / 2, BodyRigPixels.Read);
            }
        }

        return _woundTextures;
    }

    /// <summary>
    /// A body baked for a set of attached parts and a skin colour, loading it the first time; false while it isn't
    /// here.
    /// </summary>
    public bool TryGetVariant(string key, ulong present, Color skin, [NotNullWhen(true)] out BodyRigVariant? variant)
    {
        variant = null;
        if (!TryGetBody(key, out var rig) || GetHuman() is not { } human)
            return false;

        present &= BodyRigRules.AllPresent(rig);
        var tinted = rig.Parts.Exists(p => p.Skin);
        var skinKey = tinted ? (uint) skin.ToArgb() : 0u;
        if (_variants.TryGetValue((key, present, skinKey), out variant))
        {
            variant.LastUsed = ++_useClock;
            return true;
        }

        if (tinted)
            rig = BodyRigRules.Tint(rig, skin.R, skin.G, skin.B);

        var baked = BodyRigBaker.Bake(rig, human, present);
        var name = $"v{++_variantCount}";
        var bodyStates = new List<(string, byte[])>
        {
            (BodyRigVariant.BehindState, baked.Behind),
            (BodyRigVariant.BodyState, baked.Body),
            (BodyRigVariant.FrontState, baked.Front),
        };

        var textures = GetWoundTextures();
        foreach (var (part, mask) in baked.Masks)
        {
            for (var t = 0; t < WoundTypes.Length; t++)
            {
                if (textures[t] is { } texture)
                    bodyStates.Add((BodyRigVariant.WoundState(part, t), Wound(mask, texture, rig.Canvas)));
            }
        }

        var mapStates = new List<(string, byte[])>();
        for (var s = 0; s < BodyRigRules.WarpedSlots.Length; s++)
        {
            mapStates.Add((BodyRigRules.WarpedSlots[s], baked.Maps[s]));
        }

        _resources.Store($"{name}-body", rig.Canvas, bodyStates, true);
        _resources.Store($"{name}-maps", rig.Canvas, mapStates, false);

        try
        {
            variant = new BodyRigVariant
            {
                Name = name,
                Key = key,
                Present = present,
                Rig = rig,
                Baked = baked,
                Body = LoadRsi($"{name}-body"),
                Maps = LoadRsi($"{name}-maps"),
                BodyStates = bodyStates.ConvertAll(s => s.Item1),
                LastUsed = ++_useClock,
            };
        }
        catch (Exception e)
        {
            Log.Error($"Custom body {key} didn't load: {e.Message}");
            _bodies[key] = null;
            return false;
        }

        _variants[(key, present, skinKey)] = variant;
        if (_variants.Count > MaxVariants)
            EvictOldest();

        return true;
    }

    /// <summary>
    /// Loads a stored RSI outside the resource cache, which can't drop RSIs, so an evicted variant is freed once
    /// nothing draws it.
    /// </summary>
    private RSI LoadRsi(string name)
    {
        var resource = new RSIResource();
        resource.Load(IoCManager.Instance!, BodyRigResources.PathFor(name));
        return resource.RSI;
    }

    /// <summary>Stores the stand-in map that displacement layers load by path before they get a body's own maps.</summary>
    private void StorePlaceholderMaps()
    {
        var sheet = new byte[BodyRigRules.SheetBytes(BodyRigRules.FrameSize)];
        for (var i = 0; i < sheet.Length; i += 4)
        {
            sheet[i] = 128;
            sheet[i + 1] = 128;
            sheet[i + 3] = 255;
        }

        var states = new List<(string, byte[])>();
        foreach (var slot in BodyRigRules.WarpedSlots)
        {
            states.Add((slot, sheet));
        }

        _resources.Store(PlaceholderMaps, BodyRigRules.FrameSize, states, false);
    }

    /// <summary>A tiling texture cut to a part's mask, every facing taking a different part of the tile.</summary>
    private static byte[] Wound(byte[] mask, byte[] texture, int canvas)
    {
        var sheet = new byte[mask.Length];
        var half = WoundSize / 2;
        for (var f = 0; f < BodyRigRules.Facings; f++)
        {
            for (var y = 0; y < canvas; y++)
            {
                for (var x = 0; x < canvas; x++)
                {
                    var at = BodyRigRules.PixelIndex(canvas, f, x, y);
                    if (mask[at + 3] == 0)
                        continue;

                    var tx = (x + f * 17) % WoundSize;
                    var ty = (y + f * 23) % WoundSize;
                    var from = BodyRigRules.PixelIndex(half, tx / half + ty / half * 2, tx % half, ty % half);
                    for (var c = 0; c < 4; c++)
                    {
                        sheet[at + c] = texture[from + c];
                    }
                }
            }
        }

        return sheet;
    }

    private void EvictOldest()
    {
        (string, ulong, uint)? oldest = null;
        long time = long.MaxValue;
        foreach (var (key, variant) in _variants)
        {
            if (variant.LastUsed >= time || IsWorn(variant))
                continue;

            time = variant.LastUsed;
            oldest = key;
        }

        if (oldest is { } evict)
            Evict(evict);
    }

    private void Evict((string, ulong, uint) key)
    {
        if (!_variants.Remove(key, out var variant))
            return;

        if (_clickMaps is ClickMapManager clickMaps)
        {
            clickMaps.Forget(variant.Body);
            clickMaps.Forget(variant.Maps);
        }

        _resources.Remove($"{variant.Name}-body", variant.BodyStates);
        _resources.Remove($"{variant.Name}-maps", BodyRigRules.WarpedSlots);
    }

    private void RefreshWearers(string key)
    {
        var query = EntityQueryEnumerator<HumanoidAppearanceComponent>();
        while (query.MoveNext(out var uid, out var humanoid))
        {
            if (humanoid.BodyRig == key)
                Refresh(uid);
        }
    }
}

/// <summary>A custom body baked for one set of attached parts, as RSIs a sprite can draw.</summary>
public sealed class BodyRigVariant
{
    public const string BehindState = "behind";
    public const string BodyState = "body";
    public const string FrontState = "front";

    public static string WoundState(int part, int type)
    {
        return $"wound-{part}-{type}";
    }

    public string Name = "";
    public string Key = "";
    public ulong Present;
    public BodyRigData Rig = default!;
    public BodyRigBaked Baked = default!;
    public RSI Body = default!;
    public RSI Maps = default!;
    public List<string> BodyStates = new();
    public long LastUsed;

    public int Canvas => Rig.Canvas;
}
