using Content.Shared._WG.Intimacy;
using Robust.Shared.Player;

namespace Content.Server._WG.Intimacy;

// Interactions done with organs picked in the character studio.
public sealed partial class IntimacySystem
{
    [Dependency] private IntimateOrganSystem _organs = default!;

    private const float ScentPerBeat = 0.25f;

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
            InteractionOrgan.Tongue => Accessible(body, ContactSite.Mouth),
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
