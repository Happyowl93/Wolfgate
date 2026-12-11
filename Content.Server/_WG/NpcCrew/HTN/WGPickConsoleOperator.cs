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

/// <summary>
/// Picks the console a crewman mans for his duty, the helm or a gun console, and writes it and where to walk to the
/// blackboard. Fails at planning when there is none, so he idles instead. Picks again as it runs, in case the
/// console or chair was taken since planning; planning changes nothing.
/// </summary>
[NumobRequires(typeof(WGCrewComponent))]
public sealed partial class WGPickConsoleOperator : HTNOperator
{
    [Dependency] private IEntityManager _entManager = default!;

    private IWGCrewConsoleDuty _duty = default!;
    private WGCrewSeatSystem _seats = default!;

    /// <summary>The console to man.</summary>
    [DataField(required: true)]
    public WGCrewConsole Console;

    /// <summary>Takes the nearest console however it is laid out, for the branch tried when the right one can't be reached.</summary>
    [DataField]
    public bool Any;

    /// <summary>Walks to a free chair at the console instead, and fails at planning when there is none.</summary>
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

        if (seat is { } chair)
            _seats.StartWalk(owner, chair);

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
