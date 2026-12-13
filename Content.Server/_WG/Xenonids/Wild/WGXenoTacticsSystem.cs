using Content.Server.NPC.HTN;
using Content.Shared._WG.Xenonids;
using Content.Shared._WG.Xenonids.Construction.Nest;
using Content.Shared._WG.Xenonids.Crest;
using Content.Shared._WG.Xenonids.Wild;
using Content.Shared.Actions;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._WG.Xenonids.Wild;

/// <summary>Lets active wild guards use the actions of their caste on their current HTN target.</summary>
public sealed partial class WGXenoTacticsSystem : EntitySystem
{
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private MobStateSystem _mobs = default!;
    [Dependency] private IGameTiming _timing = default!;

    private TimeSpan _nextThink;
    private readonly Dictionary<EntityUid, TimeSpan> _ready = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<WGXenoWildComponent, EntityTerminatingEvent>(OnRemoved);
    }

    private void OnRemoved(Entity<WGXenoWildComponent> entity, ref EntityTerminatingEvent args)
    {
        _ready.Remove(entity.Owner);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = _timing.CurTime;
        if (now < _nextThink)
            return;
        _nextThink = now + TimeSpan.FromSeconds(0.5);

        var query = EntityQueryEnumerator<WGXenoWildComponent, ActiveNPCComponent, HTNComponent, XenoComponent>();
        while (query.MoveNext(out var uid, out _, out _, out var htn, out var xeno))
        {
            if (HasComp<ActorComponent>(uid) || !_mobs.IsAlive(uid) || _ready.GetValueOrDefault(uid) > now ||
                !htn.Blackboard.TryGetValue<EntityUid>("Target", out var target, EntityManager) ||
                !Exists(target) || HasComp<XenoNestedComponent>(target) || HasComp<XenoComponent>(target) ||
                !_mobs.IsAlive(target) || !_interaction.InRangeUnobstructed(uid, target, 6f))
                continue;

            var distance = (_transform.GetWorldPosition(uid) - _transform.GetWorldPosition(target)).Length();
            var id = ChooseAbility(xeno.Role.Id, distance);
            var abilities = xeno.Actions;
            if (id == null || !abilities.TryGetValue(id, out var actionId) ||
                !_actions.TryGetActionData(actionId, out var action) || !_actions.ValidAction(action))
                continue;

            switch (action.BaseEvent)
            {
                case EntityWorldTargetActionEvent shot:
                    shot.Entity = target;
                    shot.Coords = Transform(target).Coordinates;
                    break;
                case WorldTargetActionEvent leap:
                    leap.Target = Transform(target).Coordinates;
                    break;
                case EntityTargetActionEvent strike:
                    strike.Target = target;
                    break;
                case InstantActionEvent when TryComp<XenoCrestComponent>(uid, out var crest) && !crest.Lowered:
                    break;
                default:
                    continue;
            }

            _ready[uid] = now + TimeSpan.FromSeconds(7);
            _actions.PerformAction(uid, null, actionId, action, action.BaseEvent, now, false);
        }
    }

    /// <summary>Keep crowd control and ranged attacks out of point-blank melee.</summary>
    public static string? ChooseAbility(string role, float range)
    {
        return role switch
        {
            "CMXenoRunner" when range is >= 3 and <= 5 => "ActionXenoLeap",
            "CMXenoSpitter" when range >= 2 => "ActionXenoSpit",
            "CMXenoPraetorian" when range >= 2 => "ActionXenoSpitPraetorian",
            "CMXenoDefender" when range >= 2 => "ActionXenoToggleCrest",
            "CMXenoWarrior" when range <= 1.4f => "ActionXenoPunch",
            "RMCXenoDespoiler" when range >= 4 => "WGActionAcidBarrage",
            _ => null,
        };
    }
}
