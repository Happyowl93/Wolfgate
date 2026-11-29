using System.Linq;
using Content.Shared.ActionBlocker;
using Content.Shared.Actions;
using Content.Shared.Mobs;
using Content.Shared.Movement.Events;
using Content.Shared.Standing;
using Robust.Shared.Configuration;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Shared._WG.BodyRig;

/// <summary>
/// Gives a humanoid an action for each pose its player made for its custom body, and keeps track of the one it holds.
/// Poses are only looks: the client draws the body in them (its BodyRigSystem).
/// </summary>
public sealed partial class BodyRigPoseSystem : EntitySystem
{
    [Dependency] private ActionBlockerSystem _blocker = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private MetaDataSystem _meta = default!;
    [Dependency] private SharedActionsSystem _actions = default!;

    /// <summary>The action of a pose is this and its number, from 1.</summary>
    private const string ActionPrefix = "WGActionBodyRigPose";

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<BodyRigPosesComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<BodyRigPosesComponent, BodyRigPoseActionEvent>(OnAction);
        SubscribeLocalEvent<BodyRigPosesComponent, MoveInputEvent>(OnMoveInput);
        SubscribeLocalEvent<BodyRigPosesComponent, DownedEvent>(OnDowned);
        SubscribeLocalEvent<BodyRigPosesComponent, StoodEvent>(OnStood);
        SubscribeLocalEvent<BodyRigPosesComponent, MobStateChangedEvent>(OnMobStateChanged);
    }

    /// <summary>Poses that end by themselves.</summary>
    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<BodyRigPosesComponent>();
        while (query.MoveNext(out var uid, out var poses))
        {
            if (Held(poses) is { Ends: { } ends } && _timing.CurTime >= poses.Start + ends)
                SetPose((uid, poses), -1);
        }
    }

    /// <summary>The pose a humanoid holds, or null.</summary>
    public static BodyRigPoseInfo? Held(BodyRigPosesComponent poses)
    {
        return poses.Pose >= 0 && poses.Pose < poses.Poses.Count ? poses.Poses[poses.Pose] : null;
    }

    /// <summary>Gives a humanoid the poses of its body and an action for each; none for no body.</summary>
    public void SetPoses(EntityUid uid, BodyRigData? rig)
    {
        var infos = new List<BodyRigPoseInfo>();
        var most = _cfg.GetCVar(BodyRigCVars.MaxFrames) > 0 ? Math.Min(_cfg.GetCVar(BodyRigCVars.MaxPoses), BodyRigRules.MaxPosesCap) : 0;
        foreach (var animation in rig?.Animations ?? new List<BodyRigAnimation>())
        {
            if (animation.Trigger != BodyRigTrigger.Pose || infos.Count >= most)
                continue;

            infos.Add(new BodyRigPoseInfo(
                animation.Name.Replace("[", "").Replace("]", "").Trim(),
                animation.Stays,
                animation.Play == BodyRigPlay.Once ? TimeSpan.FromMilliseconds(animation.Length) : null));
        }

        // A body fitted again keeps its actions where its player put them.
        if (TryComp<BodyRigPosesComponent>(uid, out var known))
        {
            if (known.Poses.SequenceEqual(infos))
                return;

            RemComp(uid, known);
        }

        if (infos.Count == 0)
            return;

        var poses = AddComp<BodyRigPosesComponent>(uid);
        poses.Poses = infos;
        for (var i = 0; i < infos.Count; i++)
        {
            if (_actions.AddAction(uid, new EntProtoId($"{ActionPrefix}{i + 1}")) is not { } action)
                continue;

            if (infos[i].Name.Length > 0)
                _meta.SetEntityName(action, infos[i].Name);

            poses.Actions.Add(action);
        }

        Dirty(uid, poses);
    }

    private void OnShutdown(Entity<BodyRigPosesComponent> ent, ref ComponentShutdown args)
    {
        if (_net.IsClient)
            return;

        foreach (var action in ent.Comp.Actions)
        {
            _actions.RemoveAction(ent.Owner, action);
            QueueDel(action);
        }
    }

    private void OnAction(Entity<BodyRigPosesComponent> ent, ref BodyRigPoseActionEvent args)
    {
        if (args.Handled || args.Pose < 0 || args.Pose >= ent.Comp.Poses.Count)
            return;

        args.Handled = true;
        SetPose(ent, ent.Comp.Pose == args.Pose ? -1 : args.Pose);
    }

    private void OnMoveInput(Entity<BodyRigPosesComponent> ent, ref MoveInputEvent args)
    {
        if (args.HasDirectionalMovement && _blocker.CanMove(ent))
            End(ent);
    }

    private void OnDowned(Entity<BodyRigPosesComponent> ent, ref DownedEvent args)
    {
        End(ent);
    }

    private void OnStood(Entity<BodyRigPosesComponent> ent, ref StoodEvent args)
    {
        End(ent);
    }

    private void OnMobStateChanged(Entity<BodyRigPosesComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Alive)
            SetPose(ent, -1);
    }

    /// <summary>Drops the pose held, unless it stays whatever the body does.</summary>
    private void End(Entity<BodyRigPosesComponent> ent)
    {
        if (Held(ent.Comp) is { Stays: false })
            SetPose(ent, -1);
    }

    private void SetPose(Entity<BodyRigPosesComponent> ent, int pose)
    {
        if (ent.Comp.Pose == pose)
            return;

        ent.Comp.Pose = pose;
        ent.Comp.Start = _timing.CurTime;
        Dirty(ent);
        for (var i = 0; i < ent.Comp.Actions.Count; i++)
        {
            _actions.SetToggled(ent.Comp.Actions[i], i == pose);
        }
    }
}
