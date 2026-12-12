using System.Threading;
using System.Threading.Tasks;
using Content.Server._WG.NpcCrew.Components;
using Content.Server._WG.NpcCrew.Systems;
using Content.Server._WG.Numob.HTN;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Robust.Shared.Map;

namespace Content.Server._WG.NpcCrew.HTN;

/// <summary>Choose an available console and a spot to use it from.</summary>
[NumobRequires(typeof(WGCrewComponent))]
public sealed partial class WGPickConsoleOperator : HTNOperator, IMobPlanPurpose
{
    MobPlanPurpose IMobPlanPurpose.Purpose => Seat ? MobPlanPurpose.ConsoleSeat : MobPlanPurpose.None;

    [Dependency] private IEntityManager _entManager = default!;

    private IWGCrewConsoleDuty _duty = default!;
    private WGCrewSeatSystem _seats = default!;

    /// <summary>The console to man.</summary>
    [DataField(required: true)]
    public WGCrewConsole Console;

    /// <summary>Use the nearest console regardless of layout.</summary>
    [DataField]
    public bool Any;

    /// <summary>Require a free chair at the console.</summary>
    [DataField]
    public bool Seat;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _duty = WGCrewConsoles.Duty(sysManager, Console);
        _seats = sysManager.GetEntitySystem<WGCrewSeatSystem>();
    }

    public override async Task<(bool Valid, Dictionary<string, object>? Effects)> Plan(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        if (!TryPick(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner), out var console, out var seat, out var walkTo))
            return (false, null);

        var effects = new Dictionary<string, object>
        {
            { _duty.ConsoleKey, console },
            { _duty.CoordinatesKey, walkTo },
        };
        if (seat is { } chair)
            effects[WGCrewSeatSystem.SeatKey] = chair;

        return (true, effects);
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (Seat)
            _seats.EndMissedWalk(owner);

        if (!TryPick(owner, out var console, out var seat, out var walkTo))
            return HTNOperatorStatus.Failed;

        if (seat is { } chair && !_seats.StartWalk(owner, chair))
            return HTNOperatorStatus.Failed;

        blackboard.SetValue(_duty.ConsoleKey, console);
        blackboard.SetValue(_duty.CoordinatesKey, walkTo);
        return HTNOperatorStatus.Finished;
    }

    private bool TryPick(EntityUid owner, out EntityUid console, out EntityUid? seat, out EntityCoordinates walkTo)
    {
        seat = null;
        walkTo = default;
        if (!_duty.TryFindConsole(owner, Any, out console))
            return false;

        var target = console;
        if (Seat)
        {
            if (!_seats.TryFindSeat(owner, console, true, out var chair))
                return false;

            seat = chair;
            target = chair;
        }

        walkTo = _entManager.GetComponent<TransformComponent>(target).Coordinates;
        return true;
    }
}
