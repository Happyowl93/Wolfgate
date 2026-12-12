using Content.Shared.GameTicking;
using Content.Server.Chat.Systems;
using Content.Shared.NPC;
using Content.Shared.Chat;
using Content.Shared.Damage;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob;

/// <summary>Makes mobs say bark lines, with cooldowns per mob and per side (<see cref="MobGroupKey"/>) and delayed replies from allies.</summary>
public sealed partial class MobBarkSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private ChatSystem _chat = default!;
    [Dependency] private NumobSystem _ai = default!;
    [Dependency] private MobGroupSystem _groups = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private const int SweepAt = 64;
    private const string Prefix = "numob-bark-";

    private readonly Dictionary<(MobGroupKey Side, EntityUid Loner, MobBarkKind Kind), TimeSpan> _spoken = new();
    private readonly List<(MobGroupKey Side, EntityUid Loner, MobBarkKind Kind)> _expired = new();
    private readonly Dictionary<string, List<int>> _decks = new();
    private readonly List<(TimeSpan At, EntityUid Uid, EntityUid Caller, float Range, MobBarkKind Kind)> _replies = new();

    /// <summary>The lines each set has for an event, found once by probing the Fluent keys.</summary>
    private readonly Dictionary<(string Set, MobBarkKind Kind, bool Reply), (string Prefix, int Count)> _lines = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);

        SubscribeLocalEvent<MobBarkComponent, DamageChangedEvent>(OnDamageChanged);
    }

    private void OnDamageChanged(Entity<MobBarkComponent> ent, ref DamageChangedEvent args)
    {
        if (_ai.Running
            && args.DamageIncreased
            && _ai.Hurt(ent) is var hurt
            && hurt >= ent.Comp.HurtAbove
            && hurt < 1f)
            TryBark(ent, MobBarkKind.Hit);
    }

    /// <summary>Says a bark if the mob is awake, alive and off cooldown, and queues an ally's reply.</summary>
    public bool TryBark(EntityUid uid, MobBarkKind kind, int count = 0)
    {
        if (!TryComp<MobBarkComponent>(uid, out var bark)
            || !HasComp<ActiveNPCComponent>(uid)
            || !_mobState.IsAlive(uid)
            || FindLines(bark, kind, false) is not { } lines)
            return false;

        var timing = bark.Events.GetValueOrDefault(kind);

        var now = _timing.CurTime;
        // A kind spoken holds the speaker's own side, so one side's call never silences the other's.
        var key = _groups.TryGetKey(uid, out var side) ? (side, EntityUid.Invalid, kind) : (default(MobGroupKey), uid, kind);
        if (timing?.Urgent != true && now < bark.NextBark || _spoken.TryGetValue(key, out var until) && now < until)
            return false;

        if (_spoken.Count >= SweepAt)
        {
            _expired.Clear();
            foreach (var (spoken, expires) in _spoken)
            {
                if (now >= expires)
                    _expired.Add(spoken);
            }

            foreach (var spoken in _expired)
            {
                _spoken.Remove(spoken);
            }
        }

        _spoken[key] = now + (timing?.Cooldown ?? bark.KindCooldown);
        Speak((uid, bark), lines, count);

        if (TryComp<MobSensesComponent>(uid, out var senses)
            && senses.NearestAlly is { } ally
            && HasComp<MobBarkComponent>(ally))
        {
            var at = now + TimeSpan.FromSeconds(_random.NextFloat(bark.ReplyDelayMin, bark.ReplyDelayMax));
            _replies.Add((at, ally, uid, senses.AllyRange, kind));
        }

        return true;
    }

    /// <summary>
    /// Whether the ally may reply as it comes due: awake, alive, off its own cooldown unless the kind is urgent for it,
    /// and still within the range it was in of the caller.
    /// </summary>
    private bool CanReply(EntityUid uid, MobBarkComponent bark, EntityUid caller, float range, MobBarkKind kind, TimeSpan now)
    {
        if (!HasComp<ActiveNPCComponent>(uid) || !_mobState.IsAlive(uid))
            return false;

        if (bark.Events.GetValueOrDefault(kind)?.Urgent != true && now < bark.NextBark)
            return false;

        if (TerminatingOrDeleted(caller))
            return false;

        var own = _transform.GetMapCoordinates(uid);
        var theirs = _transform.GetMapCoordinates(caller);
        return own.MapId == theirs.MapId && (own.Position - theirs.Position).LengthSquared() <= range * range;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_replies.Count == 0)
            return;

        var now = _timing.CurTime;
        for (var i = _replies.Count - 1; i >= 0; i--)
        {
            var (at, uid, caller, range, kind) = _replies[i];
            if (now < at)
                continue;

            _replies.RemoveAt(i);
            if (TryComp<MobBarkComponent>(uid, out var bark)
                && CanReply(uid, bark, caller, range, kind, now)
                && FindLines(bark, kind, true) is { } lines)
                Speak((uid, bark), lines, 0);
        }
    }

    /// <summary>The key prefix and line count of the first of the mob's sets with lines for an event.</summary>
    private (string Prefix, int Count)? FindLines(MobBarkComponent bark, MobBarkKind kind, bool reply)
    {
        foreach (var set in bark.Sets)
        {
            var lines = SetLines(set, kind, reply);
            if (lines.Count > 0)
                return lines;
        }

        return null;
    }

    /// <summary>One set's lines for an event, counted once and cached; a count of zero when it has none.</summary>
    private (string Prefix, int Count) SetLines(string set, MobBarkKind kind, bool reply)
    {
        if (_lines.TryGetValue((set, kind, reply), out var cached))
            return cached;

        var name = Key(kind);
        var prefix = reply ? $"{Prefix}{set}-{name}-reply-" : $"{Prefix}{set}-{name}-";
        var count = 0;
        while (Loc.HasString($"{prefix}{count + 1}"))
        {
            count++;
        }

        _lines[(set, kind, reply)] = (prefix, count);
        return (prefix, count);
    }

    /// <summary>The Fluent key part of an event, kebab case.</summary>
    private static string Key(MobBarkKind kind)
    {
        return kind switch
        {
            MobBarkKind.Contact => "contact",
            MobBarkKind.Lost => "lost",
            MobBarkKind.Rushed => "rushed",
            MobBarkKind.Gun => "gun",
            MobBarkKind.ManDown => "man-down",
            MobBarkKind.LastStanding => "last-standing",
            MobBarkKind.FallBack => "fall-back",
            MobBarkKind.Flee => "flee",
            MobBarkKind.Hit => "hit",
            MobBarkKind.Grenade => "grenade",
            MobBarkKind.Flank => "flank",
            MobBarkKind.NoCover => "no-cover",
            MobBarkKind.Reload => "reload",
            MobBarkKind.Search => "search",
            MobBarkKind.Clear => "clear",
            MobBarkKind.LeaderDown => "leader-down",
            MobBarkKind.Rally => "rally",
            MobBarkKind.Radio => "radio",
            MobBarkKind.Dry => "dry",
            MobBarkKind.Surrender => "surrender",
            MobBarkKind.GroupSurrender => "group-surrender",
            MobBarkKind.Rout => "rout",
            MobBarkKind.LastStand => "last-stand",
            MobBarkKind.Surrendered => "surrendered",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };
    }

    /// <summary>Says the next line from a shuffled deck, so no line repeats until all are used.</summary>
    private void Speak(Entity<MobBarkComponent> ent, (string Prefix, int Count) lines, int count)
    {
        if (!_decks.TryGetValue(lines.Prefix, out var deck))
            _decks[lines.Prefix] = deck = new List<int>();

        if (deck.Count == 0)
        {
            for (var i = 1; i <= lines.Count; i++)
            {
                deck.Add(i);
            }

            _random.Shuffle(deck);
        }

        var line = $"{lines.Prefix}{deck[^1]}";
        deck.RemoveAt(deck.Count - 1);
        ent.Comp.NextBark = _timing.CurTime + ent.Comp.Cooldown;
        _chat.TrySendInGameICMessage(ent,
            Loc.GetString(line, ("count", count)),
            InGameICChatType.Speak,
            ent.Comp.HideChat,
            ent.Comp.HideChat,
            checkRadioPrefix: false);
    }

    private void OnRoundRestart(RoundRestartCleanupEvent args)
    {
        _spoken.Clear();
        _replies.Clear();
        _decks.Clear();
        _lines.Clear();
    }
}
