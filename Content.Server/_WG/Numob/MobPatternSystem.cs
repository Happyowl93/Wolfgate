using Content.Server._WG.Fauna;
using Content.Server.NPC.HTN;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob;

/// <summary>Runs a single pattern step at a time. Only execution commits a roll or advances the cursor.</summary>
public sealed class MobPatternSystem : EntitySystem
{
    [Dependency] private FaunaAbilitiesSystem _abilities = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private MobHazardSystem _hazards = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<MobPatternComponent, MobPatternSignalEvent>(OnSignal);
    }

    private void OnSignal(Entity<MobPatternComponent> ent, ref MobPatternSignalEvent args) =>
        ent.Comp.Signal = args.Signal;

    /// <summary>The last matching phase wins, even when damage crosses several thresholds.</summary>
    public int Phase(Entity<MobPatternComponent> mob)
    {
        var state = mob.Comp;
        for (var i = state.Phases.Count - 1; i > state.Phase; i--)
        {
            var phase = state.Phases[i];
            if (phase.Signal != null && state.Signal != phase.Signal
                || phase.After > TimeSpan.Zero && (state.Target == null || _timing.CurTime - state.Started < phase.After)
                || phase.InHazard is { } hazard && _hazards.InHazard(mob.Owner) != hazard
                || phase.HealthAtMost is { } threshold && _abilities.HealthLeft(mob) > threshold)
                continue;

            return i;
        }

        return state.Phase;
    }

    /// <summary>Preview the current step or perform it. Recovery survives interrupts and phase changes.</summary>
    public HTNOperatorStatus Tick(EntityUid owner, EntityUid target, bool preview)
    {
        if (!TryComp<MobPatternComponent>(owner, out var state) || state.Phases.Count == 0
            || TerminatingOrDeleted(target) || !TryComp<MobSensesComponent>(owner, out var senses)
            || senses.Hostile != target || !senses.HostileVisible)
            return HTNOperatorStatus.Failed;

        var now = _timing.CurTime;
        if (now < state.Ready)
            return HTNOperatorStatus.Continuing;

        var index = Phase((owner, state));
        var phase = state.Phases[index];
        var step = index == state.Phase && state.Target == target ? state.Step : 0;
        if (!preview)
        {
            if (state.Target == null)
                state.Started = now;
            state.Target = target;
            state.Phase = index;
            state.Step = step;
        }

        if (step >= phase.Steps.Count)
            return HTNOperatorStatus.Failed;

        var current = phase.Steps[step];
        long total = 0;
        EntProtoId? selected = null;
        foreach (var (action, weight) in current.Actions)
        {
            if (weight <= 0 || !_abilities.TryAbility(owner, target, action, preview: true))
                continue;

            if (preview)
                return HTNOperatorStatus.Continuing;

            total += weight;
            if (selected == null || _random.NextDouble() * total < weight)
                selected = action;
        }

        if (current.Actions.Count > 0 && (selected == null || !_abilities.TryAbility(owner, target, selected)))
            return HTNOperatorStatus.Failed;

        if (preview)
            return HTNOperatorStatus.Continuing;

        var hold = CompOrNull<FaunaAbilitiesComponent>(owner)?.HoldUntil ?? TimeSpan.Zero;
        state.Ready = (hold > now ? hold : now) + current.Recovery;
        state.Step = phase.Loop && step + 1 == phase.Steps.Count ? 0 : step + 1;
        return state.Ready > now ? HTNOperatorStatus.Continuing : HTNOperatorStatus.Finished;
    }
}
