using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Content.Server.Administration.Logs;
using Content.Server.Administration.Managers;
using Content.Server.Database;
using Content.Shared._WG.BodyRig;
using Content.Shared.Administration;
using Content.Shared.CCVar;
using Content.Shared.Database;
using Content.Shared.GameTicking;
using Content.Shared.Humanoid;
using Content.Shared.Verbs;
using Robust.Server.Player;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._WG.BodyRig;

/// <summary>
/// Keeps each player's library of custom bodies and the bodies behind it, and hands bodies to clients by hash.
/// Humanoids get their body from the profile (SharedHumanoidAppearanceSystem); this system fits their limbs to it
/// (<see cref="BodyRigSystem.Limbs"/>) and takes it off when an admin blocks it.
/// </summary>
public sealed partial class BodyRigSystem : EntitySystem
{
    [Dependency] private IAdminLogManager _adminLog = default!;
    [Dependency] private IAdminManager _admin = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IServerDbManager _db = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IGameTiming _timing = default!;

    private const int MaxCached = 512;

    /// <summary>The most bytes of encoded bodies kept; past it all are read anew.</summary>
    private const long MaxCachedBytes = 64 * 1024 * 1024;

    /// <summary>The most a body may take up encoded, which is what everyone who sees it downloads.</summary>
    public const int MaxEncodedBytes = 512 * 1024;

    /// <summary>How often a body is read when it changes while it is.</summary>
    private const int MaxReads = 3;
    private static readonly TimeSpan SaveCooldown = TimeSpan.FromSeconds(2);

    /// <summary>Body requests a session may have outstanding; one comes back every <see cref="RequestRefill"/>.</summary>
    private const int RequestBudget = 256;
    private static readonly TimeSpan RequestRefill = TimeSpan.FromMilliseconds(100);

    /// <summary>Kilobytes of bodies a session may be sent at once; one comes back every <see cref="ByteRefill"/>.</summary>
    private const int ByteBudget = 16 * 1024;
    private static readonly TimeSpan ByteRefill = TimeSpan.FromMilliseconds(4);

    private const int MaxRequested = 16;

    /// <summary>How many shared bodies or parts are sent at a time.</summary>
    public const int SharedPage = 12;

    public const int MaxSharedPage = 1000;

    private const int LibraryBudget = 16;
    private static readonly TimeSpan LibraryRefill = TimeSpan.FromMilliseconds(500);

    /// <summary>Encoded bodies by hash as read from the database; null where it has none to show.</summary>
    private readonly Dictionary<string, Task<byte[]?>> _data = new();

    /// <summary>The bytes read since <see cref="_data"/> was last empty.</summary>
    private long _dataBytes;

    /// <summary>Decoded bodies by hash, for fitting limbs.</summary>
    private readonly Dictionary<string, BodyRigData?> _decoded = new();

    private readonly Dictionary<ICommonSession, TimeSpan> _nextSave = new();
    private readonly Dictionary<ICommonSession, TimeSpan> _requestBudgetFull = new();
    private readonly Dictionary<ICommonSession, TimeSpan> _byteBudgetFull = new();
    private readonly Dictionary<ICommonSession, TimeSpan> _libraryBudgetFull = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeNetworkEvent<BodyRigLibraryRequestEvent>(OnLibraryRequest);
        SubscribeNetworkEvent<BodyRigSaveEvent>(OnSave);
        SubscribeNetworkEvent<BodyRigDeleteEvent>(OnDelete);
        SubscribeNetworkEvent<BodyRigScopeEvent>(OnScope);
        SubscribeNetworkEvent<BodyRigPublishEvent>(OnPublish);
        SubscribeNetworkEvent<BodyRigSharedRequestEvent>(OnSharedRequest);
        SubscribeNetworkEvent<BodyRigArtRequestEvent>(OnArtRequest);
        SubscribeLocalEvent<GetVerbsEvent<Verb>>(OnGetVerbs);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);

        _player.PlayerStatusChanged += OnPlayerStatusChanged;

        InitializeLimbs();
        PurgeUnused();
    }

    public override void Shutdown()
    {
        base.Shutdown();

        _player.PlayerStatusChanged -= OnPlayerStatusChanged;
    }

    /// <summary>Clears out bodies nothing uses any more, once as the server starts and no round is on.</summary>
    private async void PurgeUnused()
    {
        var days = _cfg.GetCVar(BodyRigCVars.UnusedDays);
        if (days <= 0)
            return;

        try
        {
            var (found, deleted) = await _db.PurgeUnusedBodyRigsAsync(TimeSpan.FromDays(days));
            if (found > 0 || deleted > 0)
                Log.Info($"Custom bodies: deleted {deleted} unused for {days} days, found {found} more that nothing uses.");
        }
        catch (Exception e)
        {
            Log.Error($"Cleaning up unused custom bodies threw: {e}");
        }
    }

    /// <summary>The id a body is stored under: a hash of its raw encoding, so the same body is stored once.</summary>
    public static string Hash(BodyRigData rig)
    {
        return Convert.ToHexString(SHA256.HashData(BodyRigCodec.Encode(rig, false))).ToLowerInvariant();
    }

    private bool Enabled => _cfg.GetCVar(BodyRigCVars.Enabled);

    /// <summary>The limits bodies are checked against, from the server's settings.</summary>
    public BodyRigRules.Limits Limits => new(
        _cfg.GetCVar(BodyRigCVars.MaxCanvas),
        _cfg.GetCVar(BodyRigCVars.MaxParts),
        _cfg.GetCVar(BodyRigCVars.MaxHolders),
        _cfg.GetCVar(BodyRigCVars.MaxMovers),
        _cfg.GetCVar(BodyRigCVars.MinPixels),
        _cfg.GetCVar(BodyRigCVars.MaxMounts),
        MaxFrames: _cfg.GetCVar(BodyRigCVars.MaxFrames),
        MaxPoses: _cfg.GetCVar(BodyRigCVars.MaxPoses),
        MaxLoops: _cfg.GetCVar(BodyRigCVars.MaxLoops),
        Budget: _cfg.GetCVar(BodyRigCVars.Budget),
        Costs: BodyRigCostPrototype.Read(_prototypes));

    private async void OnLibraryRequest(BodyRigLibraryRequestEvent msg, EntitySessionEventArgs args)
    {
        if (Spend(_libraryBudgetFull, args.SenderSession, LibraryRefill, LibraryBudget))
            await SendLibrary(args.SenderSession);
    }

    private async Task SendLibrary(ICommonSession session)
    {
        List<WolfgateBodyRigEntry> rows;
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                rows = await _db.GetBodyRigsAsync(session.UserId);
                break;
            }
            // A synchronous database refuses overlapping requests, such as another system's read at connect; retry.
            catch (InvalidOperationException) when (attempt < 60)
            {
                await Task.Delay(50);
                if (session.Status == SessionStatus.Disconnected)
                    return;
            }
            catch (Exception e)
            {
                Log.Error($"Reading the custom body library of {session.Name} threw: {e}");
                return;
            }
        }

        if (session.Status != SessionStatus.Disconnected)
            RaiseNetworkEvent(new BodyRigLibraryEvent(rows.Select(ToEntry).ToList()), session);
    }

    private static BodyRigEntry ToEntry(WolfgateBodyRigEntry row)
    {
        return new BodyRigEntry(row.Id, row.Name, row.BodyHash, row.Slot, row.Part, row.PublishedAt != null);
    }

    private async void OnSave(BodyRigSaveEvent msg, EntitySessionEventArgs args)
    {
        var session = args.SenderSession;
        var result = await Save(session, msg);
        if (session.Status == SessionStatus.Disconnected)
            return;

        BodyRigEntry? entry = result.Entry is { } row ? ToEntry(row) : null;
        RaiseNetworkEvent(new BodyRigSaveResultEvent(msg.Request, entry, result.Error), session);
        if (entry != null)
            await SendLibrary(session);
    }

    private async Task<BodyRigSaveResult> Save(ICommonSession session, BodyRigSaveEvent msg)
    {
        if (!Enabled)
            return BodyRigSaveResult.Fail("wg-body-rig-error-disabled");

        if (!ValidSlot(msg.Slot))
            return BodyRigSaveResult.Fail("wg-body-rig-error-invalid");

        var now = _timing.RealTime;
        if (_nextSave.TryGetValue(session, out var next) && now < next)
            return BodyRigSaveResult.Fail("wg-body-rig-error-cooldown");

        // Refused bodies count too: checking one is as much work as saving it.
        _nextSave[session] = now + SaveCooldown;

        string? hash = null;
        byte[]? data = null;
        if (msg.Body is { } body)
        {
            var limits = Limits with { Loose = msg.Part };
            string? error;
            try
            {
                (error, hash, data) = await Task.Run(() => Prepare(body, limits));
            }
            catch (Exception e)
            {
                Log.Error($"Checking a custom body of {session.Name} threw: {e}");
                return BodyRigSaveResult.Fail("wg-body-rig-error-invalid");
            }

            if (error != null)
                return BodyRigSaveResult.Fail(error);

            if (_mounts.UnknownMount(body) >= 0)
                return BodyRigSaveResult.Fail("wg-body-rig-error-mount");
        }

        var name = BodyRigRules.CleanName(msg.Name);
        if (name.Length == 0)
            name = Loc.GetString("wg-body-rig-default-name");

        BodyRigSaveResult result;
        try
        {
            result = await _db.SaveBodyRigAsync(session.UserId, msg.Id, name, hash, data,
                _cfg.GetCVar(msg.Part ? BodyRigCVars.PartLimit : BodyRigCVars.LibraryLimit),
                _cfg.GetCVar(BodyRigCVars.DailyLimit), msg.Slot, msg.Part, WornBodies());
        }
        catch (Exception e)
        {
            Log.Error($"Saving a custom body for {session.Name} threw: {e}");
            return BodyRigSaveResult.Fail("wg-body-rig-error-failed");
        }

        if (result.Entry != null && hash != null)
        {
            // Read anew when wanted: what was saved may have been blocked since, and before that there was none.
            _data.Remove(hash);
            _decoded.Remove(hash);
            _adminLog.Add(LogType.Identity, LogImpact.Low, $"{session:player} saved custom body \"{name}\" as {hash}");
        }

        return result;
    }

    /// <summary>A body checked, hashed and encoded, off the main thread as large ones take a while.</summary>
    private static (string? Error, string? Hash, byte[]? Data) Prepare(BodyRigData body, BodyRigRules.Limits limits)
    {
        if (BodyRigRules.Validate(body, limits) is { } error)
            return (error, null, null);

        var data = BodyRigCodec.Encode(body, true);
        return data.Length > MaxEncodedBytes ? ("wg-body-rig-error-size", null, null) : (null, Hash(body), data);
    }

    /// <summary>The bodies somebody in the round has, paused and stored ones included.</summary>
    private HashSet<string> WornBodies()
    {
        var worn = new HashSet<string>();
        var query = AllEntityQuery<HumanoidAppearanceComponent>();
        while (query.MoveNext(out _, out var humanoid))
        {
            if (humanoid.BodyRig is { } hash)
                worn.Add(hash);
        }

        return worn;
    }

    private async void OnPublish(BodyRigPublishEvent msg, EntitySessionEventArgs args)
    {
        var session = args.SenderSession;
        if (!Spend(_libraryBudgetFull, session, LibraryRefill, LibraryBudget))
            return;

        try
        {
            if (!msg.Published || Enabled && _cfg.GetCVar(BodyRigCVars.Sharing))
            {
                var (hash, error) = await _db.SetBodyRigPublishedAsync(session.UserId, msg.Id, msg.Published);
                if (hash != null)
                {
                    _adminLog.Add(LogType.Identity, LogImpact.Low,
                        $"{session:player} {(msg.Published ? "shared" : "stopped sharing")} custom body {hash}");
                }
                else if (error != null && session.Status != SessionStatus.Disconnected)
                {
                    _chat.DispatchServerMessage(session, Loc.GetString(error));
                }
            }
        }
        catch (Exception e)
        {
            Log.Error($"Sharing a custom body of {session.Name} threw: {e}");
        }

        await SendLibrary(session);
    }

    private async void OnSharedRequest(BodyRigSharedRequestEvent msg, EntitySessionEventArgs args)
    {
        var session = args.SenderSession;
        if (!Spend(_libraryBudgetFull, session, LibraryRefill, LibraryBudget))
            return;

        var entries = new List<BodyRigShared>();
        if (Enabled && _cfg.GetCVar(BodyRigCVars.Sharing) && msg.Page is >= 0 and <= MaxSharedPage)
        {
            try
            {
                // One more than a page, to tell whether there is another.
                var rows = await _db.GetSharedBodyRigsAsync(msg.Part, BodyRigRules.CleanName(msg.Search), msg.Page * SharedPage, SharedPage + 1);
                entries = rows.ConvertAll(row => new BodyRigShared(row.Name, row.Author, row.Hash));
            }
            catch (Exception e)
            {
                Log.Error($"Reading shared custom bodies for {session.Name} threw: {e}");
            }
        }

        if (session.Status == SessionStatus.Disconnected)
            return;

        var more = entries.Count > SharedPage;
        if (more)
            entries.RemoveAt(SharedPage);

        RaiseNetworkEvent(new BodyRigSharedEvent(msg.Part, msg.Search, msg.Page, entries, more), session);
    }

    private async void OnDelete(BodyRigDeleteEvent msg, EntitySessionEventArgs args)
    {
        var session = args.SenderSession;
        if (!Spend(_libraryBudgetFull, session, LibraryRefill, LibraryBudget))
            return;

        try
        {
            await _db.DeleteBodyRigAsync(session.UserId, msg.Id);
        }
        catch (Exception e)
        {
            Log.Error($"Deleting a custom body of {session.Name} threw: {e}");
        }

        await SendLibrary(session);
    }

    private async void OnScope(BodyRigScopeEvent msg, EntitySessionEventArgs args)
    {
        var session = args.SenderSession;
        if (!ValidSlot(msg.Slot) || !Spend(_libraryBudgetFull, session, LibraryRefill, LibraryBudget))
            return;

        try
        {
            await _db.SetBodyRigSlotAsync(session.UserId, msg.Id, msg.Slot);
        }
        catch (Exception e)
        {
            Log.Error($"Offering a custom body of {session.Name} to a character threw: {e}");
        }

        await SendLibrary(session);
    }

    private bool ValidSlot(int? slot)
    {
        return slot is not { } index || index >= 0 && index < _cfg.GetCVar(CCVars.GameMaxCharacterSlots);
    }

    private async void OnArtRequest(BodyRigArtRequestEvent msg, EntitySessionEventArgs args)
    {
        var session = args.SenderSession;
        if (msg.Hashes is not { Count: > 0 and <= MaxRequested } hashes)
            return;

        // A client asks again for what it got no answer to, so what is over budget only comes later.
        foreach (var hash in hashes.ToHashSet())
        {
            if (!BodyRigRules.IsValidHash(hash))
                continue;

            if (!Spend(_requestBudgetFull, session, RequestRefill, RequestBudget))
                return;

            byte[]? data = null;
            if (Enabled)
            {
                var reading = GetData(hash);
                data = await reading;

                // Blocked or saved while it was read.
                if (_data.GetValueOrDefault(hash) != reading)
                {
                    reading = GetData(hash);
                    data = await reading;
                }

                // It couldn't be read, which doesn't mean that there is none.
                if (data == null && _data.GetValueOrDefault(hash) != reading)
                    continue;
            }

            if (session.Status == SessionStatus.Disconnected)
                return;

            if (data != null && !Spend(_byteBudgetFull, session, ByteRefill, ByteBudget, data.Length / 1024 + 1))
                return;

            RaiseNetworkEvent(new BodyRigArtEvent(hash, data), session);
        }
    }

    /// <summary>Takes one request, or any other amount, out of a session's budget. False when it is spent.</summary>
    private bool Spend(Dictionary<ICommonSession, TimeSpan> full, ICommonSession session, TimeSpan refill, int budget, int amount = 1)
    {
        var now = _timing.RealTime;
        var at = full.GetValueOrDefault(session);
        if (at < now)
            at = now;

        at += refill * amount;
        if (at - now > refill * budget)
            return false;

        full[session] = at;
        return true;
    }

    /// <summary>The encoded body for a hash, read from the database the first time.</summary>
    public Task<byte[]?> GetData(string hash)
    {
        if (_data.TryGetValue(hash, out var known))
            return known;

        if (_data.Count >= MaxCached || _dataBytes >= MaxCachedBytes)
        {
            _data.Clear();
            _dataBytes = 0;
        }

        return _data[hash] = ReadData(hash);
    }

    private async Task<byte[]?> ReadData(string hash)
    {
        try
        {
            var data = await _db.GetBodyRigDataAsync(hash);
            _dataBytes += data?.Length ?? 0;
            return data;
        }
        catch (Exception e)
        {
            Log.Error($"Reading custom body {hash} threw: {e}");
            _data.Remove(hash);
            return null;
        }
    }

    /// <summary>The decoded body for a hash, without its art, or null when there is none to use.</summary>
    public async Task<BodyRigData?> GetBody(string hash)
    {
        for (var attempt = 0; attempt < MaxReads; attempt++)
        {
            if (_decoded.TryGetValue(hash, out var known))
                return known;

            var reading = GetData(hash);
            var data = await reading;
            var rig = await Task.Run(() => Decode(data));

            // Saved or blocked while it was read, so what was read may be out of date.
            if (_data.GetValueOrDefault(hash) != reading)
                continue;

            if (_decoded.Count >= MaxCached)
                _decoded.Clear();

            return _decoded[hash] = rig;
        }

        return null;
    }

    private static BodyRigData? Decode(byte[]? data)
    {
        var rig = BodyRigCodec.Decode(data, BodyRigPixels.Read);
        if (rig == null || BodyRigRules.Validate(rig, BodyRigRules.Limits.Widest) != null)
            return null;

        // Only clients draw it, and the art of many bodies is a lot to keep.
        foreach (var part in rig.Parts)
        {
            part.Area = BodyRigRules.OpaquePixels(part);
            part.Pixels = Array.Empty<byte>();
        }

        foreach (var part in rig.Animations.SelectMany(animation => animation.Frames).SelectMany(frame => frame.Parts))
        {
            if (part.Pixels != null)
                part.Pixels = Array.Empty<byte>();
        }

        return rig;
    }

    /// <summary>As <see cref="SetBlocked"/>, for callers nothing waits for; what goes wrong is logged. Null when something did.</summary>
    public async Task<bool?> TrySetBlocked(string hash, bool blocked, string actor)
    {
        try
        {
            return await SetBlocked(hash, blocked, actor);
        }
        catch (Exception e)
        {
            Log.Error($"{(blocked ? "Blocking" : "Unblocking")} custom body {hash} threw: {e}");
            return null;
        }
    }

    /// <summary>
    /// Blocks a body, or lifts a block. A blocked body comes off every humanoid, is no longer sent to anyone and
    /// can't be saved again. Returns false when the server has no body with this hash.
    /// </summary>
    public async Task<bool> SetBlocked(string hash, bool blocked, string actor)
    {
        if (!BodyRigRules.IsValidHash(hash) || await _db.SetBodyRigBlockedAsync(hash, blocked) is not { } stored)
            return false;

        _data.Remove(hash);
        _decoded.Remove(hash);
        _adminLog.Add(LogType.Identity, LogImpact.Medium,
            $"{actor} {(blocked ? "blocked" : "unblocked")} custom body {hash}, first saved by {stored.Uploader}");

        if (!blocked)
        {
            // Clients that were told there is none ask again.
            RaiseNetworkEvent(new BodyRigArtEvent(hash, null, true));
            await SendLibraries(stored.Owners);
            return true;
        }

        var query = AllEntityQuery<HumanoidAppearanceComponent>();
        while (query.MoveNext(out var uid, out var humanoid))
        {
            if (humanoid.BodyRig == hash)
                TakeOff((uid, humanoid));
        }

        RaiseNetworkEvent(new BodyRigArtEvent(hash, null));
        await SendLibraries(stored.Owners);
        return true;
    }

    /// <summary>Takes a humanoid's custom body off; its limbs stay as they are.</summary>
    public void TakeOff(Entity<HumanoidAppearanceComponent> ent)
    {
        ent.Comp.BodyRig = null;
        ent.Comp.BodyRigPresent = ulong.MaxValue;
        GiveUpBody(ent);
        Dirty(ent);
    }

    private void OnGetVerbs(GetVerbsEvent<Verb> args)
    {
        if (!TryComp<HumanoidAppearanceComponent>(args.Target, out var humanoid)
            || humanoid.BodyRig is not { } hash
            || !TryComp<ActorComponent>(args.User, out var actor)
            || !_admin.HasAdminFlag(actor.PlayerSession, AdminFlags.Admin))
            return;

        var user = args.User;
        var target = args.Target;
        var admin = actor.PlayerSession.Name;

        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString("wg-body-rig-admin-remove"),
            Category = VerbCategory.Admin,
            Impact = LogImpact.Medium,
            ConfirmationPopup = true,
            Act = () =>
            {
                if (!TryComp<HumanoidAppearanceComponent>(target, out var body))
                    return;

                _adminLog.Add(LogType.Identity, LogImpact.Medium,
                    $"{ToPrettyString(user):actor} removed the custom body {hash} from {ToPrettyString(target):target}");
                TakeOff((target, body));
            },
        });

        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString("wg-body-rig-admin-block"),
            Category = VerbCategory.Admin,
            Impact = LogImpact.High,
            ConfirmationPopup = true,
            Act = async () => await TrySetBlocked(hash, true, admin),
        });
    }

    private void OnRoundRestart(RoundRestartCleanupEvent ev)
    {
        _data.Clear();
        _dataBytes = 0;
        _decoded.Clear();
    }

    private void OnPlayerStatusChanged(object? sender, SessionStatusEventArgs args)
    {
        if (args.NewStatus != SessionStatus.Disconnected)
            return;

        _nextSave.Remove(args.Session);
        _requestBudgetFull.Remove(args.Session);
        _byteBudgetFull.Remove(args.Session);
        _libraryBudgetFull.Remove(args.Session);
    }
}
