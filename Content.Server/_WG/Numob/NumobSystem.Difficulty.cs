using Content.Shared._WG.CCVar;
using Robust.Shared.Prototypes;

namespace Content.Server._WG.Numob;

public sealed partial class NumobSystem
{
    private static readonly TimeSpan MinSenseInterval = TimeSpan.FromSeconds(0.1);

    /// <summary>The components <see cref="ApplyDifficulty"/> scales.</summary>
    private static readonly Type[] ScaledComponents =
    {
        typeof(MobAimComponent), typeof(MobSensesComponent), typeof(MobFlankComponent), typeof(MobCoverComponent),
        typeof(MobSearchComponent), typeof(MobSquadComponent), typeof(MobKeepDistanceComponent),
        typeof(MobHeavyAttackComponent), typeof(MobMoraleComponent),
    };

    /// <summary>
    /// Puts prototype values back, in place, on scaled components the traits neither add nor replace, so scaling on a
    /// later activation or reapply starts from the prototype and not from the last scaled values.
    /// </summary>
    private void ResetScaled(EntityUid uid, TraitPlan plan, EntityPrototype? prototype)
    {
        if (prototype == null)
            return;

        foreach (var type in ScaledComponents)
        {
            var name = _factory.GetComponentName(type);
            if (!plan.Add.ContainsKey(name)
                && !plan.Replace.ContainsKey(name)
                && prototype.Components.TryGetValue(name, out var entry))
                CopyOnto(uid, name, entry);
        }
    }

    /// <summary>
    /// Scales the numbers the mob's traits just set by the difficulty on it, its grid or its map. Runs once each time the
    /// traits go on, after <see cref="ResetScaled"/>, so reapplied traits are never scaled twice. Per-mob numbers such as
    /// a skill's miss chances and morale come from traits and are not scaled here.
    /// </summary>
    private void ApplyDifficulty(EntityUid uid)
    {
        var xform = Transform(uid);
        var difficulty = CompOrNull<MobDifficultyComponent>(uid)
            ?? CompOrNull<MobDifficultyComponent>(xform.GridUid)
            ?? CompOrNull<MobDifficultyComponent>(xform.MapUid);
        var fallback = _cfg.GetCVar(NumobCVars.NumobDifficulty);
        var scale = MathF.Max(0.1f, difficulty?.Difficulty ?? fallback);
        if (scale == 1f)
            return;

        if (TryComp<MobAimComponent>(uid, out var aim))
        {
            aim.ReactionMin /= scale;
            aim.ReactionMax /= scale;
            aim.ReactionSpread /= scale;
            aim.PauseMin /= scale;
            aim.PauseMax /= scale;
            aim.RampTime /= scale;
        }

        if (TryComp<MobSensesComponent>(uid, out var senses))
        {
            senses.NoticeNear /= scale;
            senses.NoticeFar /= scale;
            senses.SenseInterval = Max(senses.SenseInterval / scale, MinSenseInterval);
            senses.ContactSenseInterval = Max(senses.ContactSenseInterval / scale, MinSenseInterval);
            senses.HostileMemory *= scale;
        }

        if (TryComp<MobFlankComponent>(uid, out var flank))
        {
            flank.CooldownMin /= scale;
            flank.CooldownMax /= scale;
        }

        if (TryComp<MobCoverComponent>(uid, out var cover))
        {
            cover.MaxPaths = Math.Max(1, (int) MathF.Round(cover.MaxPaths * scale));
            cover.Rays = Math.Max(8, (int) MathF.Round(cover.Rays * scale));
        }

        if (TryComp<MobSearchComponent>(uid, out var search))
        {
            search.DurationMin *= scale;
            search.DurationMax *= scale;
        }

        if (TryComp<MobSquadComponent>(uid, out var squad))
        {
            squad.AttackSlots = Math.Max(1, (int) MathF.Round(squad.AttackSlots * scale));
            squad.Advancers = Math.Max(1, (int) MathF.Round(squad.Advancers * scale));
        }

        if (TryComp<MobKeepDistanceComponent>(uid, out var keep))
            keep.Distance /= scale;

        if (TryComp<MobHeavyAttackComponent>(uid, out var heavy))
        {
            heavy.Chance = MathF.Min(1f, heavy.Chance * scale);
            heavy.GuardChance = MathF.Min(1f, heavy.GuardChance * scale);
        }

        if (TryComp<MobMoraleComponent>(uid, out var morale))
        {
            morale.FleeBelow /= scale;
            morale.RegroupBelow /= scale;
        }
    }

    private static TimeSpan Max(TimeSpan a, TimeSpan b)
    {
        return a > b ? a : b;
    }
}
