using System.Linq;
using Content.Shared._WG.CCVar;
using Content.Shared._WG.Genitals;
using Content.Shared._WG.Genitals.Components;
using Content.Shared._WG.Intimacy;
using Content.Shared.Tag;
using Robust.Shared.Prototypes;

namespace Content.Server._WG.Intimacy;

public sealed partial class IntimacySystem
{
    [Dependency] private TagSystem _tags = default!;
    private static readonly ProtoId<TagPrototype> Wall = "Wall";
    private bool Pairing => _cfg.GetCVar(WolfgateCVars.IntimacyPairing)
        && _cfg.GetCVar(WolfgateCVars.IntimacyPositions);
    private bool Continuity => _cfg.GetCVar(WolfgateCVars.IntimacyContinuity);

    /// <summary>Stances describe consensual presentation only. Real seats and surfaces remain authoritative.</summary>
    internal bool Fits(EntityUid actor, EntityUid target, PairPose pose)
    {
        if (pose == PairPose.Free)
            return true;
        if (!Pairing || actor == target)
            return false;
        var a = Posture(actor);
        var b = Posture(target);
        var standing = a == InteractionPosture.Standing;
        var resting = a is InteractionPosture.Lying or InteractionPosture.Reclining;
        var otherResting = b is InteractionPosture.Lying or InteractionPosture.Reclining;
        return pose switch
        {
            PairPose.Facing or PairPose.Embrace => standing && b == InteractionPosture.Standing,
            PairPose.Behind => standing && b is InteractionPosture.Standing or InteractionPosture.Seated,
            PairPose.Alongside => standing && b == InteractionPosture.Standing || resting && otherResting,
            PairPose.Lap => standing && b == InteractionPosture.Seated,
            PairPose.Kneeling => standing && b is InteractionPosture.Standing or InteractionPosture.Seated,
            PairPose.Reclining => resting || otherResting,
            PairPose.Spooning => resting && otherResting,
            PairPose.Leaning => a == InteractionPosture.Elevated || standing && NearWall(actor),
            PairPose.AllFours => a == InteractionPosture.Lying || a == InteractionPosture.Reclining,
            _ => false,
        };
    }

    private bool NearWall(EntityUid body)
    {
        foreach (var wall in _lookup.GetEntitiesInRange<TagComponent>(Transform(body).Coordinates, 1.15f))
        {
            if (Transform(wall).Anchored && _tags.HasTag(wall.Comp, Wall))
                return true;
        }
        return false;
    }

    private static bool CanHold(Session s, PairPose pose) => !s.Solo
        && !s.First.Blocked.Contains(IntimacyGroup.Affection) && !s.Second.Blocked.Contains(IntimacyGroup.Affection)
        && pose is PairPose.Free or PairPose.Facing or PairPose.Behind or PairPose.Alongside
            or PairPose.Embrace or PairPose.Lap or PairPose.Reclining or PairPose.Spooning;

    private bool CanArrange(Session s, PairPose pose, bool hold)
    {
        var lead = s.Initiator.Body;
        return Pairing && !s.Solo && s.Action != null && (s.Action.Stance == PairPose.Free || s.Action.Stance == pose)
            && Fits(lead, s.Other(s.Initiator).Body, pose)
            && (!hold && pose != PairPose.Embrace || CanHold(s, pose));
    }

    private void Arrange(Session s, Participant who, IntimacyRequest ev)
    {
        if (ev.Command == IntimacyCommand.Arrange)
        {
            var hold = ev.Embrace || ev.Stance == PairPose.Embrace;
            if (s.Arranging != null || s.Tuning != null || s.Paused || _time.CurTime < s.NextTune
                || s.Stance == ev.Stance && s.Embrace == hold || !CanArrange(s, ev.Stance, hold))
                return;
            s.Arranging = who;
            s.ProposedStance = ev.Stance;
            s.ProposedEmbrace = hold;
            s.TuneUntil = _time.CurTime + TimeSpan.FromSeconds(15);
            s.NextTune = _time.CurTime + TimeSpan.FromSeconds(1);
        }
        else
        {
            if (s.Arranging == null || ev.Command == IntimacyCommand.AgreePose && s.Arranging == who)
                return;
            if (ev.Command == IntimacyCommand.AgreePose && _time.CurTime < s.TuneUntil
                && CanArrange(s, s.ProposedStance, s.ProposedEmbrace))
            {
                s.Stance = s.ProposedStance;
                s.Embrace = s.ProposedEmbrace;
            }
            s.Arranging = null;
        }
        Refresh(s);
    }

    private void CheckThreshold(Participant who, byte before)
    {
        var threshold = Preferences(who.Body).PauseAt;
        if (before < threshold && Comp<GenitalsComponent>(who.Body).Arousal >= threshold)
            who.Paused = true;
    }

    /// <summary>No accumulated gains on resume. A participant may clear only their own pause.</summary>
    private void InterruptRhythm(Session s)
    {
        s.Tuning = s.Arranging = null;
        s.Started = _time.CurTime;
        s.NextEffect = s.Started + s.Period;
        s.NextCue = s.NextEffect;
        s.NextReaction = s.Started + TimeSpan.FromSeconds(4);
        s.Revision = ++_revision;
        var key = s.Paused ? "wg-intimacy-paused" : "wg-intimacy-resumed";
        Publish(s, s.First, key, key);
    }

    private void DescribeSession(Session s, Participant who, IntimacyView view)
    {
        view.Continuity = Continuity;
        view.Stance = s.Stance;
        view.Embrace = s.Embrace;
        view.Paused = s.Paused;
        view.MyPause = who.Paused;
        if (s.Phase != IntimacyPhase.Active)
            return;

        if (s.Arranging != null)
        {
            view.ProposedStance = s.ProposedStance;
            view.ProposedEmbrace = s.ProposedEmbrace;
            view.MyPose = s.Arranging == who;
        }
        else if (!s.Solo && Pairing && s.Tuning == null && !s.Paused)
        {
            view.Stances = Enum.GetValues<PairPose>().Where(p => CanArrange(s, p, false)).ToArray();
            view.AllowEmbrace = CanHold(s, PairPose.Free);
        }
        if (!Continuity || s.Arranging != null || s.Tuning != null || s.Paused)
            return;
        view.OfferDelay = MathF.Round(Math.Max(0, (float) (s.NextInput - _time.CurTime).TotalSeconds), 2);
        view.Choices = Choices(s, who).Where(id => id != s.Action?.ID).ToArray();
        if (view.Choices.Any(id => _proto.Index<IntimacyActionPrototype>(id).Source == ContactSite.Groin
            || s.Solo && _proto.Index<IntimacyActionPrototype>(id).Target == ContactSite.Groin))
            view.NextFocus = FocusOptions(who.Body);
        if (!s.Solo && view.Choices.Any(id => _proto.Index<IntimacyActionPrototype>(id).Target == ContactSite.Groin))
            view.NextPartnerFocus = FocusOptions(s.Other(who).Body);
    }

    private IEnumerable<string> Choices(Session s, Participant who) =>
        _proto.EnumeratePrototypes<IntimacyActionPrototype>()
            .Where(a => MayPropose(s, who, a))
            .OrderBy(a => a.Group).ThenBy(a => a.Gain).ThenBy(a => a.ID).Select(a => a.ID);
}
