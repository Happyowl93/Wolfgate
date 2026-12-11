using Content.Server._WG.NpcCrew.Components;
using Content.Server._WG.NpcCrew.Systems;
using Content.Server._WG.Numob.HTN;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._WG.NpcCrew.HTN;

/// <summary>
/// Takes the console picked into the blackboard, from the chair at it when there is one, and mans it for as long as
/// he stays on it. The duty's system does the work there; this operator only owns the post.
/// </summary>
[NumobRequires(typeof(WGCrewComponent))]
public sealed partial class WGTakeConsoleOperator : HTNOperator
{
    [Dependency] private IEntityManager _entManager = default!;

    private IWGCrewConsoleDuty _duty = default!;
    private WGCrewSeatSystem _seats = default!;

    /// <summary>The console to man.</summary>
    [DataField(required: true)]
    public WGCrewConsole Console;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _duty = WGCrewConsoles.Duty(sysManager, Console);
        _seats = sysManager.GetEntitySystem<WGCrewSeatSystem>();
    }

    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);
        if (!blackboard.TryGetValue<EntityUid>(_duty.ConsoleKey, out var console, _entManager))
            return;

        // Into the chair first: buckling moves him onto it, and the console is checked for reach from there.
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        _seats.TrySeat(owner, console);
        _duty.TakeConsole(owner, console);
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);

        // A new duty isn't a better branch, so the planner would keep this plan forever; let go here.
        if (blackboard.TryGetValue<string>(WGCrewSystem.DutyKey, out var duty, _entManager) && duty != _duty.Duty)
        {
            _duty.ReleaseConsole(owner);
            return HTNOperatorStatus.Failed;
        }

        return _duty.AtConsole(owner) ? HTNOperatorStatus.Continuing : HTNOperatorStatus.Failed;
    }

    public override void TaskShutdown(NPCBlackboard blackboard, HTNOperatorStatus status)
    {
        base.TaskShutdown(blackboard, status);

        // A plain failure is also how an NPC is put to sleep when no player is near; the duty's system then decides.
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (status == HTNOperatorStatus.Failed && _duty.KeepsOnFailure(owner))
            return;

        _duty.ReleaseConsole(owner);
    }
}
