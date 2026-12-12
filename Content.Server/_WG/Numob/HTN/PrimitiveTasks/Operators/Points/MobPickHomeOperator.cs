using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Points;

/// <summary>Find a route back home.</summary>
public sealed partial class MobPickHomeOperator : MobPointOperator, INumobRequirements
{
    /// <summary>Walks home to go dormant, inside its leash or not.</summary>
    [DataField]
    public bool Returning;

    public void GetRequirements(List<Type> required)
    {
        required.Add(Returning ? typeof(MobDormantComponent) : typeof(MobLeashComponent));
    }

    protected override async Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!Returning)
        {
            var xform = EntManager.GetComponent<TransformComponent>(owner);
            if (Ai.IsInsideLeash(owner, xform.GridUid, TransformSystem.GetMapCoordinates(owner, xform)))
                return (false, null);
        }

        return await GoHome(owner, blackboard, cancelToken);
    }
}
