using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Shared.ActionBlocker;
using Content.Shared.Buckle;
using Content.Shared.Buckle.Components;
using Content.Shared.Movement.Events;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;
using Robust.Server.Containers;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators;

/// <summary>Attempt one legal release when the mob needs to move. A denied attempt backs off.</summary>
[NumobRequires]
public sealed partial class MobFreeOperator : MobOperator
{
    [Dependency] private IEntityManager _entities = default!;

    /// <summary>Also respond to a visible opponent when the tree permits combat.</summary>
    [DataField]
    public bool Combat;

    protected override object RetryKey => typeof(MobFreeOperator);

    private bool Needed(EntityUid owner)
    {
        var seat = _entities.GetComponentOrNull<BuckleComponent>(owner)?.BuckledTo;
        if (seat == null && _entities.GetComponentOrNull<PullableComponent>(owner)?.BeingPulled != true
            && !_entities.System<ContainerSystem>().IsEntityInContainer(owner))
            return false;

        var claims = _entities.System<MobErrandSystem>();
        var morale = _entities.System<MobMoraleSystem>().GetActingState(owner);
        if (morale == MobMoraleState.Surrender || claims.Claimant(owner, MobClaimPurpose.Treatment) != null
            || !_entities.System<ActionBlockerSystem>().CanInteract(owner, owner))
            return false;

        if (_entities.System<MobHazardSystem>().InHazard(owner) || morale == MobMoraleState.Flee
            || _entities.System<MobWarySystem>().GetActingState(owner) == MobWaryState.Flee)
            return true;

        var commands = _entities.System<MobCommandSystem>();
        if (commands.TryGetGoal(owner, out _, out _) && !commands.AtGoal(owner))
            return true;

        return Combat && _entities.GetComponentOrNull<MobSensesComponent>(owner)?.HostileVisible == true
            && !(seat is { } post && claims.TryGetClaim(post, out var user, out _, out var priority)
                && user == owner && priority > 0);
    }

    protected override Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken) =>
        Task.FromResult<(bool, Dictionary<string, object>?)>((Needed(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)), null));

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!Needed(owner))
            return HTNOperatorStatus.Finished;

        if (_entities.GetComponentOrNull<BuckleComponent>(owner)?.BuckledTo != null)
            _entities.System<SharedBuckleSystem>().TryUnbuckle(owner, owner, popup: false);
        else if (_entities.TryGetComponent<PullableComponent>(owner, out var pull) && pull.BeingPulled)
            _entities.System<PullingSystem>().TryStopPull(owner, pull, owner);
        else if (_entities.System<ContainerSystem>().TryGetContainingContainer(owner, out var container))
        {
            // Use the same movement request as a player. The immediate container decides whether it opens.
            var move = new ContainerRelayMovementEntityEvent(owner);
            _entities.EventBus.RaiseLocalEvent(container.Owner, ref move);
        }

        if (Needed(owner))
            HoldRetry(owner, TimeSpan.FromSeconds(3));

        return HTNOperatorStatus.Finished;
    }
}
