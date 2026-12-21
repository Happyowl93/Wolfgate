using Content.Shared._Common.Consent;
using Content.Shared._WG.CCVar;
using Content.Shared._WG.Genitals;
using Content.Shared._WG.Genitals.Components;
using Content.Shared._WG.Genitals.Systems;
using Robust.Shared.Configuration;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._WG.Intimacy;

/// <summary>Private, round-local pregnancy. No profile writes, public markings or inherited state on a new body.</summary>
public sealed partial class ReproductionSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IGameTiming _time = default!;
    [Dependency] private GenitalConsentSystem _consent = default!;
    [Dependency] private SharedGenitalsSystem _genitals = default!;

    private static readonly ProtoId<ConsentTogglePrototype> Toggle = "WGReproduction";
    private TimeSpan _nextCheck;

    private bool Enabled => _genitals.AnatomyEnabled && _cfg.GetCVar(WolfgateCVars.IntimacyEnabled)
        && _cfg.GetCVar(WolfgateCVars.ClimaxEnabled) && _cfg.GetCVar(WolfgateCVars.ReproductionEnabled);

    private bool OptedIn(EntityUid body)
    {
        return Enabled && _genitals.IsAdult(body) && _consent.HasMaster(body)
            && _consent.HasStrictConsent(body, IntimacySystem.Toggle) && _consent.HasStrictConsent(body, Toggle);
    }

    private bool CanCarry(EntityUid body)
    {
        return OptedIn(body) && TryComp<GenitalsComponent>(body, out var anatomy)
            && anatomy.Womb && (anatomy.Lost & GenitalSlotFlags.Womb) == 0;
    }

    /// <summary>Check both current organ sets and both independent reproduction preferences.</summary>
    public bool CanConceive(EntityUid source, EntityUid recipient)
    {
        return source != recipient && OptedIn(source) && CanCarry(recipient)
            && !HasComp<PrivatePregnancyComponent>(recipient)
            && Comp<GenitalsComponent>(recipient).HasExternalOrgan(GenitalSlot.Vagina)
            && TryComp<GenitalsComponent>(source, out var anatomy) && anatomy.HasExternalOrgan(GenitalSlot.Penis)
            && anatomy.Testicles != null && (anatomy.Lost & GenitalSlotFlags.Testicles) == 0;
    }

    /// <summary>Called only for an accepted, eligible pregnancy proposal.</summary>
    internal void Conceive(EntityUid source, EntityUid recipient)
    {
        if (!CanConceive(source, recipient) || !TryComp<ActorComponent>(recipient, out var actor))
            return;

        var pregnancy = EnsureComp<PrivatePregnancyComponent>(recipient);
        pregnancy.Started = _time.CurTime;
        pregnancy.Player = actor.PlayerSession.UserId;
    }

    /// <summary>Advance by one stage every fifteen minutes, stopping at stage four.</summary>
    public int Stage(EntityUid body)
    {
        return TryComp<PrivatePregnancyComponent>(body, out var pregnancy) && Retain(body, pregnancy)
            ? Math.Clamp(1 + (int) ((_time.CurTime - pregnancy.Started).TotalMinutes / 15), 1, 4)
            : 0;
    }

    private bool Retain(EntityUid body, PrivatePregnancyComponent pregnancy)
    {
        return CanCarry(body) && (!TryComp<ActorComponent>(body, out var actor)
            || actor.PlayerSession.UserId == pregnancy.Player);
    }

    /// <summary>Clear a pregnancy immediately at the owner's request.</summary>
    internal bool Clear(EntityUid body) => RemComp<PrivatePregnancyComponent>(body);

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_time.CurTime < _nextCheck)
            return;

        _nextCheck = _time.CurTime + TimeSpan.FromSeconds(1);
        var query = EntityQueryEnumerator<PrivatePregnancyComponent>();
        while (query.MoveNext(out var uid, out var pregnancy))
        {
            if (!Retain(uid, pregnancy))
                RemCompDeferred<PrivatePregnancyComponent>(uid);
        }
    }
}

/// <summary>Server-only state belonging to one player on one body.</summary>
[RegisterComponent]
public sealed partial class PrivatePregnancyComponent : Component
{
    public TimeSpan Started;
    public Robust.Shared.Network.NetUserId Player;
}
