using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Whitelist;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Errands;

/// <summary>Puts a thing the mob holds that passes the whitelist on the blackboard.</summary>
[NumobRequires]
public sealed partial class MobFindHeldOperator : MobOperator
{
    [Dependency] private IEntityManager _entManager = default!;
    private SharedHandsSystem _hands = default!;
    private EntityWhitelistSystem _whitelist = default!;

    [DataField(required: true)]
    public EntityWhitelist Whitelist = new();

    /// <summary>Blackboard key the held thing goes in.</summary>
    [DataField]
    public string Key = "Item";

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _hands = sysManager.GetEntitySystem<SharedHandsSystem>();
        _whitelist = sysManager.GetEntitySystem<EntityWhitelistSystem>();
    }

    protected override Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        foreach (var held in _hands.EnumerateHeld(owner))
        {
            if (_whitelist.IsValid(Whitelist, held))
            {
                return Task.FromResult<(bool, Dictionary<string, object>?)>((true,
                    new Dictionary<string, object> { { Key, held } }));
            }
        }

        return Task.FromResult<(bool, Dictionary<string, object>?)>((false, null));
    }
}
