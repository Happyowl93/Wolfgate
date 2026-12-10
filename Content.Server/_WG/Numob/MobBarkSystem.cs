using Content.Shared.GameTicking;
using Content.Server.Chat.Systems;
using Content.Shared.NPC;
using Content.Shared.Chat;
using Content.Shared.Damage;
using Content.Shared.Dataset;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob;

/// <summary>Makes mobs say bark lines, with cooldowns per mob and per grid and delayed replies from allies.</summary>
public sealed partial class MobBarkSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IPrototypeManager _prototype = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private ChatSystem _chat = default!;
    [Dependency] private NumobSystem _ai = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private MobThresholdSystem _thresholds = default!;

    private const int SweepAt = 64;

    private readonly Dictionary<(EntityUid Area, MobBarkKind Kind), TimeSpan> _spoken = new();
    private readonly List<(EntityUid Area, MobBarkKind Kind)> _expired = new();
    private readonly Dictionary<string, List<int>> _decks = new();
    private readonly List<(TimeSpan At, EntityUid Uid, ProtoId<LocalizedDatasetPrototype> Lines)> _replies = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);

        SubscribeLocalEvent<MobBarkComponent, DamageChangedEvent>(OnDamageChanged);
        SubscribeLocalEvent<PrototypesReloadedEventArgs>(OnPrototypesReloaded);
    }

    private void OnPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
        _decks.Clear();
    }

    private void OnDamageChanged(Entity<MobBarkComponent> ent, ref DamageChangedEvent args)
    {
        if (_ai.Enabled
            && args.DamageIncreased
            && _thresholds.TryGetIncapPercentage(ent, args.Damageable.TotalDamage, out var hurt)
            && hurt.Value.Float() >= ent.Comp.HurtAbove
            && hurt.Value.Float() < 1f)
            TryBark(ent, MobBarkKind.Hit);
    }

    /// <summary>Says a bark if the mob is awake, alive and off cooldown, and queues an ally's reply.</summary>
    public bool TryBark(EntityUid uid, MobBarkKind kind, int count = 0)
    {
        if (!TryComp<MobBarkComponent>(uid, out var bark)
            || !bark.Lines.TryGetValue(kind, out var lines)
            || !HasComp<ActiveNPCComponent>(uid)
            || !_mobState.IsAlive(uid))
            return false;

        var now = _timing.CurTime;
        var xform = Transform(uid);
        var key = (xform.GridUid ?? xform.MapUid ?? uid, kind);
        if (!lines.Urgent && now < bark.NextBark || _spoken.TryGetValue(key, out var until) && now < until)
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

        _spoken[key] = now + (lines.Cooldown ?? bark.KindCooldown);
        Speak((uid, bark), lines.Call, count);

        if (lines.Reply is { } reply
            && TryComp<MobSensesComponent>(uid, out var senses)
            && senses.NearestAlly is { } ally
            && HasComp<MobBarkComponent>(ally))
            _replies.Add((now + TimeSpan.FromSeconds(_random.NextFloat(bark.ReplyDelayMin, bark.ReplyDelayMax)), ally, reply));

        return true;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_replies.Count == 0)
            return;

        var now = _timing.CurTime;
        for (var i = _replies.Count - 1; i >= 0; i--)
        {
            var (at, uid, lines) = _replies[i];
            if (now < at)
                continue;

            _replies.RemoveAt(i);
            if (TryComp<MobBarkComponent>(uid, out var bark) && HasComp<ActiveNPCComponent>(uid) && _mobState.IsAlive(uid))
                Speak((uid, bark), lines, 0);
        }
    }

    /// <summary>Says the next line from a shuffled deck, so no line repeats until all are used.</summary>
    private void Speak(Entity<MobBarkComponent> ent, ProtoId<LocalizedDatasetPrototype> lines, int count)
    {
        if (!_prototype.TryIndex(lines, out var dataset) || dataset.Values.Count == 0)
            return;

        if (!_decks.TryGetValue(lines, out var deck))
            _decks[lines] = deck = new List<int>();

        if (deck.Count == 0)
        {
            for (var i = 0; i < dataset.Values.Count; i++)
            {
                deck.Add(i);
            }

            _random.Shuffle(deck);
        }

        var line = dataset.Values[deck[^1]];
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
    }
}
