using Content.Shared._WG.CCVar;
using Content.Shared._WG.Genitals;
using Content.Shared._WG.Genitals.Components;
using Content.Shared._WG.Intimacy;

namespace Content.Server._WG.Intimacy;

public sealed partial class IntimacySystem
{
    /// <summary>Session-local stimulation in hundredths of a point. Only its owner gets the meter.</summary>
    internal sealed class PleasureMeter
    {
        private int _hundredths;
        public byte Value => (byte) (_hundredths / 100);

        public void Adjust(int hundredths) => _hundredths = Math.Clamp(_hundredths + hundredths, 0, 10000);

        /// <summary>Readiness scales the contact gain from half to full strength.</summary>
        public void Build(int gain, byte arousal, int sensitivity) =>
            Adjust((gain * sensitivity * (100 + arousal) + 100) / 200);
    }

    internal PleasureMeter? Pleasure(EntityUid body) => _sessions.TryGetValue(body, out var s)
        ? (s.First.Body == body ? s.First : s.Second).Pleasure : null;

    /// <summary>Only uninterrupted time at maximum during an eligible action counts.</summary>
    private void UpdateDeadline(Session s, Participant who)
    {
        var seconds = _cfg.GetCVar(WolfgateCVars.AutomaticClimaxSeconds);
        if (seconds <= 0 || s.Phase != IntimacyPhase.Active || s.Paused || !CanClimax(s, who))
            who.ClimaxAt = null;
        else
            who.ClimaxAt ??= _time.CurTime + TimeSpan.FromSeconds(seconds);
    }

    /// <summary>Only the penetrating role can default to the active route. A different route always needs a manual choice.</summary>
    private (bool Partner, ConceptionRoute Route) AutomaticTarget(Session s, Participant who)
    {
        var action = s.Action!;
        if (s.Solo)
            return default;

        if (action.Route != ConceptionRoute.None)
            return (who == s.Initiator) != action.Reverse && CanFinishInside(s, who, action.Route)
                ? (true, action.Route) : default;

        static bool Genital(ContactSite site) => site is ContactSite.Groin or ContactSite.Penis or ContactSite.Vagina;
        return Genital(action.Source) && Genital(action.Target) && CanExternal(s, who)
            ? (true, ConceptionRoute.None) : default;
    }

    /// <summary>Check both deadlines before changing phase so simultaneous peaks resolve together.</summary>
    private bool TryAutomaticFinish(Session s, TimeSpan now)
    {
        if (s.Phase != IntimacyPhase.Active || s.Paused)
            return false;

        var lead = s.Action!.Reverse ? s.Other(s.Initiator) : s.Initiator;
        var other = s.Other(lead);
        UpdateDeadline(s, lead);
        if (!s.Solo)
            UpdateDeadline(s, other);
        var firstDue = lead.ClimaxAt <= now;
        var secondDue = !s.Solo && other.ClimaxAt <= now;
        if (!firstDue && !secondDue)
            return false;

        var who = firstDue ? lead : other;
        var (partner, route) = AutomaticTarget(s, who);
        var conceive = route != ConceptionRoute.None && (Routes(s, who) & route) != 0
            && _reproduction.AllowsRoute(who.Body, s.Other(who).Body, route);
        if (firstDue && secondDue)
            Finish(s, other, partner: AutomaticTarget(s, other).Partner, deferPhase: true);
        Finish(s, who, route, partner: partner, conceive: conceive);
        return true;
    }

    /// <summary>Resolve once, after a fresh check of the actor and any requested outcome.</summary>
    private void Finish(Session s, Participant who, ConceptionRoute route = ConceptionRoute.None,
        EntityUid? vessel = null, int transferred = 0, bool floor = false, bool partner = false, bool conceive = false,
        bool deferPhase = false)
    {
        var body = who.Body;
        var anatomy = Comp<GenitalsComponent>(body);
        var ejaculated = Ejaculates(body);
        var target = s.Other(who).Body;
        var inside = route != ConceptionRoute.None;
        if (!_arousal.SetArousal((body, anatomy), (byte) (anatomy.Arousal / 2)))
            return;

        _recoverUntil[body] = _time.CurTime + TimeSpan.FromSeconds(Settings(body).RecoverySeconds);
        who.GainRemainder = 0;
        who.Pleasure.Adjust(-10000);
        who.Released = true;
        var outcome = "wg-intimacy-complete";
        if (conceive && ejaculated)
            outcome = _reproduction.Conceive(body, target, route)
                ? _reproduction.Plan(target).Count > 0 ? "wg-intimacy-egg-started" : "wg-intimacy-conceived"
                : "wg-intimacy-missed";

        var destination = vessel ?? (partner ? target : body);
        if (transferred == 0 && ejaculated && (!partner || CanDeposit(s, who)))
            transferred = _fluids.DepositUnits(body, destination, inside, route, s.Face, s.Discreet);
        var effect = transferred <= 0 ? InteractionEffect.Finish
            : inside ? InteractionEffect.Dribble : InteractionEffect.Pour;
        Cue(s, body, destination, effect, transferred, route, floor);

        if (inside && WantsKnot(s, who))
        {
            s.Finisher = body;
            s.KnotSeconds = KnotDuration(body, target);
            s.Joint = Attach(body, target);
        }

        if (deferPhase)
            return;

        SetPhase(s, s.Joint == null ? IntimacyPhase.Idle : IntimacyPhase.Attached,
            who, floor ? "wg-intimacy-floor-finished" : vessel != null ? "wg-intimacy-vessel-filled" :
                ejaculated ? "wg-intimacy-ejaculation" : "wg-intimacy-finished", outcome, keepStance: true);
    }
}
