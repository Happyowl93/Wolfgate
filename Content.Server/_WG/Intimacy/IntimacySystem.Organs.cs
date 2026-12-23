using System.Linq;
using Content.Server._WG.MeridianTraits.Hemophage;
using Content.Server.Body.Systems;
using Content.Shared._WG.Intimacy;
using Content.Shared._WG.Wolfmed.Wounds;
using Content.Shared.Popups;
using Robust.Shared.Player;

namespace Content.Server._WG.Intimacy;

// Interactions done with organs picked in the character studio.
public sealed partial class IntimacySystem
{
    [Dependency] private IntimateOrganSystem _organs = default!;
    [Dependency] private WGHemophageSystem _hemophages = default!;
    [Dependency] private BloodstreamSystem _bloodstream = default!;

    private const float ScentPerBeat = 0.25f;

    private static readonly TimeSpan SipInterval = TimeSpan.FromSeconds(10);

    /// <summary>How much of a hemophage's bite a sip is.</summary>
    private const float SipShare = 0.25f;

    /// <summary>The shares of a donor's blood at which both are warned. Nothing stops the drinking for them.</summary>
    private static readonly float[] BloodWarnings = { 0.85f, WolfmedStepChecks.DangerousBloodLevel };

    /// <summary>The organs, further opt-ins and room for eggs an action needs, checked for as long as it runs.</summary>
    private bool OrgansMatch(EntityUid source, EntityUid target, IntimacyActionPrototype action)
    {
        return OrganReaches(source, action.Organ, action) && OrganReaches(target, action.TargetOrgan, action)
            && (action.Consent is not { } consent || _consent.HasStrictConsent(target, consent))
            && (action.TargetOrgan != InteractionOrgan.Musk || _scents.CanSmell(source, target, out _))
            && (!action.Eggs || _reproduction.CanImplant(source, target));
    }

    private bool OrganReaches(EntityUid body, InteractionOrgan organ, IntimacyActionPrototype action)
    {
        return _organs.Reaches(body, organ, action.Dose) && organ switch
        {
            InteractionOrgan.Tongue or InteractionOrgan.Fangs => Accessible(body, ContactSite.Mouth),
            // At the groin, clothes and a locked belt cover it like the rear.
            InteractionOrgan.Ovipositor => _organs.OvipositorInTail(body) || Accessible(body, ContactSite.Rear),
            _ => true,
        };
    }

    /// <summary>Leaves the scent of an action on the partner, stronger with each beat. A discreet one leaves none.</summary>
    private void LeaveScent(Session s, IntimacyActionPrototype action)
    {
        if (action.Scent is { } scent && !s.Solo && !s.Discreet)
            _scents.Add(s.Other(s.Initiator).Body, scent, ScentPerBeat);
    }

    /// <summary>Gives the one dose of an action at its first beat, so one stopped at once gives none.</summary>
    private void GiveDose(Session s, IntimacyActionPrototype action)
    {
        if (action.Dose == null || s.Dosed)
            return;

        s.Dosed = true;
        var given = _organs.TryDose(s.Initiator.Body, s.Other(s.Initiator).Body);
        Send(s, s.Initiator, given ? "wg-intimacy-gland-given" : "wg-intimacy-gland-empty");
    }

    /// <summary>Has a hemophage drink a sip every few seconds, and tells it once why there is no more.</summary>
    private void DrinkBlood(Session s, IntimacyActionPrototype action)
    {
        if (!action.Drinks || s.Solo || s.SipsOver || _time.CurTime < s.NextSip)
            return;

        var drinker = action.TargetOrgan == InteractionOrgan.Fangs ? s.Other(s.Initiator) : s.Initiator;
        var donor = s.Other(drinker);
        var first = s.NextSip == default;
        s.NextSip = _time.CurTime + SipInterval;
        var sip = _hemophages.Sip(drinker.Body, donor.Body, SipShare);
        s.SipsOver = sip != WGSip.Drank;
        switch (sip)
        {
            case WGSip.Drank when first:
                Send(s, drinker, "wg-intimacy-blood-drink");
                Send(s, donor, "wg-intimacy-blood-given");
                break;
            case WGSip.Full:
                Send(s, drinker, "wg-intimacy-blood-full");
                break;
            case WGSip.Dry:
                Send(s, drinker, "wg-intimacy-blood-dry");
                break;
            case WGSip.Refused:
                Send(s, drinker, "wg-intimacy-blood-refused");
                break;
        }

        WarnOfBloodLoss(s, drinker, donor);
    }

    /// <summary>Tells both by popup, as the panel may be closed, once at each level how much of the donor's blood is gone.</summary>
    private void WarnOfBloodLoss(Session s, Participant drinker, Participant donor)
    {
        var passed = BloodWarnings.Count(level => _bloodstream.GetBloodLevelPercentage(donor.Body) < level);
        if (passed <= s.BloodWarnings)
            return;

        s.BloodWarnings = passed;
        var type = passed == BloodWarnings.Length ? PopupType.LargeCaution : PopupType.MediumCaution;
        _popup.PopupEntity(Loc.GetString($"wg-intimacy-blood-low-{passed}"), drinker.Body, drinker.Body, type);
        _popup.PopupEntity(Loc.GetString($"wg-intimacy-blood-low-{passed}-donor"), donor.Body, donor.Body, type);
    }

    /// <summary>Ends an action that ran its full time with the clutch it was for.</summary>
    private void FinishLaying(Session s)
    {
        var lead = s.Initiator;
        if (_reproduction.Implant(lead.Body, s.Other(lead).Body))
            SetPhase(s, IntimacyPhase.Idle, lead, "wg-intimacy-eggs-given", "wg-intimacy-egg-started", keepStance: true);
        else
            SetPhase(s, IntimacyPhase.Idle, lead, "wg-intimacy-settled", "wg-intimacy-settled", keepStance: true);
    }

    /// <summary>Whether one player's body may affect another's outside a session: in reach, with no block or recent stop between them.</summary>
    internal bool MayAffect(EntityUid source, EntityUid target, float range)
    {
        return MayContact(source, target) && _interaction.InRangeUnobstructed(source, target, range, popup: false);
    }

    /// <summary>Whether two bodies have players with no block or recent stop between them.</summary>
    internal bool MayContact(EntityUid source, EntityUid target)
    {
        return TryComp<ActorComponent>(source, out var a) && TryComp<ActorComponent>(target, out var b)
            && MayContact(a.PlayerSession, b.PlayerSession);
    }
}
