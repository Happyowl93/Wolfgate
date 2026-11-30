using System.Diagnostics.CodeAnalysis;
using Content.Client.Clickable;
using Content.Shared._WG.BodyRig;
using Content.Shared.Humanoid;
using Robust.Shared.Prototypes;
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

    /// <summary>The stored RSI of identity maps that displacement layers load before they get a body's own.</summary>
    public const string PlaceholderMaps = "maps";

    /// <summary>Most baked variants kept; the least recently used goes first.</summary>
    private const int MaxVariants = 64;

    private const int MaxRequested = 16;

    /// <summary>Prefix of a body made in the builder and not saved, which only this client knows.</summary>
    public const string LocalPrefix = "local-";

    private BodyRigResources _resources = default!;
    /// <summary>Wound textures that tile, brute then burn; null where they didn't load.</summary>
    private byte[]?[]? _woundTextures;

    private static readonly ResPath WoundsRsi = new("/Textures/_WG/BodyRig/wounds.rsi");

    private const int WoundSize = 64;

    private static readonly string[] WoundTypes = { "brute", "burn" };

    private readonly Dictionary<string, BodyRigData?> _bodies = new();

    /// <summary>Parts kept to add to bodies, by hash, which can't be worn as they are.</summary>
    private readonly Dictionary<string, BodyRigData> _loose = new();

    private readonly HashSet<string> _requested = new();
    private readonly List<string> _toRequest = new();
    private readonly Dictionary<(string Key, ulong Present, ulong Tint), BodyRigVariant> _variants = new();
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
        InitializeMotion();
        InitializeLibrary();
    }

    public override void Shutdown()
    {
        base.Shutdown();

        // Click maps are kept for the whole run of the game, and would keep the bodies of this server with them.
        foreach (var key in new List<(string, ulong, ulong)>(_variants.Keys))
        {
            Evict(key);
        }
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
        foreach (var variant in new List<(string, ulong, ulong)>(_variants.Keys))
        {
            if (variant.Item1 == key)
                Evict(variant);
        }
    }

    /// <summary>Keeps a body or part the player just saved under its hash, so it shows without a trip to fetch it.</summary>
    public void Remember(string hash, BodyRigData rig)
    {
        if (!BodyRigRules.IsValidHash(hash) || _bodies.TryGetValue(hash, out var known) && known != null)
            return;

        Keep(hash, rig.Clone());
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

    /// <summary>A body or a part by hash, to add to another, if it is here. Otherwise asks the server for it, once.</summary>
    public bool TryGetLoose(string hash, [NotNullWhen(true)] out BodyRigData? rig)
    {
        return _loose.TryGetValue(hash, out rig) || TryGetBody(hash, out rig);
    }

    /// <summary>Files a body under its hash, or a part among those. False for one that is neither.</summary>
    private bool Keep(string hash, BodyRigData rig)
    {
        var limits = BodyRigRules.Limits.Widest;
        if (BodyRigRules.Validate(rig, limits) == null)
        {
            _bodies[hash] = rig;
            return true;
        }

        if (BodyRigRules.Validate(rig, limits with { Loose = true }) != null)
            return false;

        _bodies[hash] = null;
        _loose[hash] = rig;
        return true;
    }

    /// <summary>Lets go of bodies and parts that were only looked at; they are asked for again when needed.</summary>
    public void Drop(IEnumerable<string> hashes)
    {
        var gone = new HashSet<string>(hashes);
        foreach (var (key, _, _) in _variants.Keys)
        {
            gone.Remove(key);
        }

        foreach (var hash in gone)
        {
            _bodies.Remove(hash);
            _loose.Remove(hash);
        }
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

        _bakedPose = false;
        UpdateSprites(frameTime);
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
            _loose.Remove(ev.Hash);
            foreach (var variant in new List<(string, ulong, ulong)>(_variants.Keys))
            {
                if (variant.Item1 == ev.Hash)
                    Evict(variant);
            }

            RefreshWearers(ev.Hash);
            return;
        }

        if (!asked)
            return;

        if (BodyRigCodec.Decode(ev.Data, BodyRigPixels.Read) is not { } rig || !Keep(ev.Hash, rig))
        {
            _bodies[ev.Hash] = null;
            Log.Error($"Custom body {ev.Hash} didn't decode.");
            return;
        }

        BodyLoaded?.Invoke(ev.Hash);
        RefreshWearers(ev.Hash);
    }

    /// <summary>The tiling wound textures, read once from the shipped wound sprites.</summary>
    private byte[]?[] GetWoundTextures()
    {
        if (_woundTextures != null)
            return _woundTextures;

        _woundTextures = new byte[]?[WoundTypes.Length];
        var art = ReadStates(WoundsRsi, WoundTypes);
        for (var i = 0; i < WoundTypes.Length; i++)
        {
            if (art.TryGetValue(WoundTypes[i], out var texture) && texture.Size == new Vector2i(WoundSize, WoundSize))
                _woundTextures[i] = BodyRigCodec.Tidy(texture.Facing(0));
        }

        return _woundTextures;
    }

    /// <summary>
    /// A body baked for a set of attached parts and the wearer's colours, loading it the first time; false while it
    /// isn't here.
    /// </summary>
    public bool TryGetVariant(string key, ulong present, Color skin, Color eyes, [NotNullWhen(true)] out BodyRigVariant? variant)
    {
        variant = null;
        if (!TryGetBody(key, out var rig) || GetHuman() is not { } human)
            return false;

        present &= BodyRigRules.AllPresent(rig);
        // Only the colours some part takes tell variants apart.
        var tint = 0UL;
        if (BodyRigRules.Takes(rig, BodyRigTint.Skin))
            tint |= (uint) skin.ToArgb();

        if (BodyRigRules.Takes(rig, BodyRigTint.Eyes))
            tint |= (ulong) (uint) eyes.ToArgb() << 32;

        if (_variants.TryGetValue((key, present, tint), out variant))
        {
            variant.LastUsed = ++_useClock;
            return true;
        }

        if (tint != 0)
            rig = BodyRigRules.Tint(rig, skin, eyes);

        var baked = BodyRigBaker.Bake(rig, human, present);
        var name = $"v{++_variantCount}";
        var bodyStates = BodyStates(baked);
        var textures = GetWoundTextures();
        foreach (var (part, mask) in baked.Masks)
        {
            for (var t = 0; t < WoundTypes.Length; t++)
            {
                if (textures[t] is { } texture)
                    bodyStates.Add((BodyRigVariant.WoundState(part, t), Wound(mask, texture, rig.Canvas)));
            }
        }

        var mapStates = MapStates(baked);
        _resources.Store($"{name}-body", rig.Canvas, bodyStates, true);
        _resources.Store($"{name}-maps", rig.Canvas, mapStates, false);

        RSI? body = null;
        try
        {
            body = LoadRsi($"{name}-body");
            variant = new BodyRigVariant
            {
                Name = name,
                Key = key,
                Present = present,
                Rig = rig,
                Baked = baked,
                Body = body,
                Maps = LoadRsi($"{name}-maps"),
                BodyStates = bodyStates.ConvertAll(s => s.Item1),
                LastUsed = ++_useClock,
            };
        }
        catch (Exception e)
        {
            Log.Error($"Custom body {key} didn't load: {e.Message}");
            Forget(body);
            _bodies[key] = null;
            return false;
        }
        finally
        {
            // The loaded sprites don't read them again.
            _resources.Remove($"{name}-body", bodyStates.ConvertAll(s => s.Item1));
            _resources.Remove($"{name}-maps", mapStates.ConvertAll(s => s.Item1));
        }

        // Nothing reads what was drawn again.
        baked.Slices.ForEach(slice => slice.Sheets.Clear());
        AddPoses(variant);
        _variants[(key, present, tint)] = variant;
        if (_variants.Count > MaxVariants)
            EvictOldest();

        return true;
    }

    /// <summary>Lists a body's frames, each to be baked when it is first shown.</summary>
    private static void AddPoses(BodyRigVariant variant)
    {
        var numbers = new Dictionary<BodyRigTrigger, int>();
        foreach (var animation in variant.Rig.Animations)
        {
            // Loops are drawn with the standing body.
            if (animation.Trigger == BodyRigTrigger.Loop)
                continue;

            var number = numbers.GetValueOrDefault(animation.Trigger);
            numbers[animation.Trigger] = number + 1;
            for (var i = 0; i < animation.Frames.Count; i++)
            {
                variant.Poses.Add(new BodyRigPosed
                {
                    Name = $"{variant.Name}-{variant.Poses.Count}",
                    Trigger = animation.Trigger,
                    Number = number,
                    Index = i,
                    Frame = animation.Frames[i],
                    Moves = BodyRigPose.Moves(variant.Rig, animation.Frames[i]),
                    Changes = variant.Baked.Looped.ConvertAll(looped => looped.IsChangedBy(animation.Frames[i])),
                });
            }
        }
    }

    private static List<(string, byte[])> BodyStates(BodyRigBaked baked)
    {
        var states = new List<(string, byte[])>
        {
            (BodyRigVariant.BehindState, baked.Behind),
            (BodyRigVariant.BodyState, baked.Body),
            (BodyRigVariant.FrontState, baked.Front),
        };

        foreach (var slice in baked.Slices)
        {
            for (var step = 0; step < slice.Sheets.Count; step++)
            {
                states.Add((BodyRigVariant.SliceState(slice, step), slice.Sheets[step]));
            }
        }

        return states;
    }

    private static List<(string, byte[])> MapStates(BodyRigBaked baked)
    {
        var states = new List<(string, byte[])>();
        for (var s = 0; s < BodyRigRules.WarpedSlots.Length; s++)
        {
            states.Add((BodyRigRules.WarpedSlots[s], baked.Maps[s]));
            if (baked.ShortMaps[s] is { } shortMap)
                states.Add((BodyRigVariant.ShortState(s), shortMap));
        }

        states.Add((BodyRigVariant.FireState, baked.Fire));

        return states;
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
        (string, ulong, ulong)? oldest = null;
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

    private void Evict((string, ulong, ulong) key)
    {
        if (!_variants.Remove(key, out var variant))
            return;

        Forget(variant.Body);
        Forget(variant.Maps);
        foreach (var posed in variant.Poses)
        {
            DropPose(posed);
        }
    }

    /// <summary>Lets go of an RSI's click maps, which would keep it.</summary>
    private void Forget(RSI? rsi)
    {
        if (rsi != null && _clickMaps is ClickMapManager clickMaps)
            clickMaps.Forget(rsi);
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

    /// <summary>The map of the flames, among those of clothing.</summary>
    public const string FireState = "fire";

    public static string WoundState(int part, int type)
    {
        return $"wound-{part}-{type}";
    }

    /// <summary>What a run of parts over a depth's composite shows in a step of what loops in it; 0 for rest.</summary>
    public static string SliceState(BodyRigSlice slice, int step)
    {
        return $"{slice.Depth}-{slice.Index}-{step}";
    }

    /// <summary>The map of a warped slot for garments too short to wrap around parts.</summary>
    public static string ShortState(int slot)
    {
        return $"{BodyRigRules.WarpedSlots[slot]}-short";
    }

    public string Name = "";
    public string Key = "";
    public ulong Present;
    public BodyRigData Rig = default!;
    public BodyRigBaked Baked = default!;
    public RSI Body = default!;
    public RSI Maps = default!;
    public List<string> BodyStates = new();

    /// <summary>The frames of its animations, one animation after another.</summary>
    public readonly List<BodyRigPosed> Poses = new();

    public long LastUsed;

    public int Canvas => Rig.Canvas;
}
