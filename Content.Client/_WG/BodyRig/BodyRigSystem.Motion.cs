using Content.Shared._WG.BodyRig;
using Content.Shared.ActionBlocker;
using Content.Shared.Buckle;
using Content.Shared.Gravity;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Standing;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Configuration;

namespace Content.Client._WG.BodyRig;

// A body's animations, played here for whoever holds a move key; nothing is sent for them. A frame is baked when it is
// first needed, at most one each time the screen is drawn, and the body stands until all of them are here. Showing one
// only swaps the art of layers that are there already, so clothing isn't built again.
public sealed partial class BodyRigSystem
{
    [Dependency] private ActionBlockerSystem _actionBlocker = default!;
    [Dependency] private SharedBuckleSystem _buckle = default!;
    [Dependency] private SharedGravitySystem _gravity = default!;
    [Dependency] private StandingStateSystem _standing = default!;

    /// <summary>How much slower or faster than at a human's run the frames may play.</summary>
    private const float SlowestPlay = 0.4f;

    private const float FastestPlay = 1.75f;

    /// <summary>The humanoids that show frames whatever they do, as dolls: one frame, or all of them when it is null.</summary>
    private readonly Dictionary<EntityUid, (BodyRigTrigger Trigger, int? Frame)> _shown = new();

    private bool _animate;

    /// <summary>Whether a frame was baked since the screen was last drawn.</summary>
    private bool _bakedPose;

    private void InitializeMotion()
    {
        Subs.CVar(_cfg, BodyRigCVars.MaxFrames, frames => _animate = frames > 0, true);
    }

    /// <summary>Has a doll show one frame of an animation, or play all of them, until <see cref="Stand"/>.</summary>
    public void ShowFrames(EntityUid uid, BodyRigTrigger trigger, int? frame = null)
    {
        _shown[uid] = (trigger, frame);
    }

    /// <summary>Has a doll stand again.</summary>
    public void Stand(EntityUid uid)
    {
        _shown.Remove(uid);
    }

    /// <summary>The frame a humanoid's body is drawn in now, or null while it stands.</summary>
    public BodyRigPosed? PoseOf(EntityUid uid)
    {
        return _worn.TryGetValue(uid, out var worn) ? worn.Posed : null;
    }

    /// <summary>
    /// Has another system change a layer of its own whenever the body shows another frame, and now if it doesn't
    /// stand, until the layer is let go of (<see cref="ReleaseLayer"/>).
    /// </summary>
    public void FollowFrames(EntityUid uid, string key, Action<BodyRigPosed?> change)
    {
        if (!_worn.TryGetValue(uid, out var worn) || worn.Variant.Poses.Count == 0)
            return;

        worn.Followers[key] = change;
        if (worn.Posed != null)
            change(worn.Posed);
    }

    private void UpdateMotion(EntityUid uid, Worn worn, float frameTime)
    {
        if (worn.Variant.Poses.Count == 0)
            return;

        var wanted = Wanted(uid, worn, frameTime);
        if (wanted != worn.Posed)
            Pose(uid, worn, wanted);
    }

    /// <summary>The frame a body should show now, or null for standing.</summary>
    private BodyRigPosed? Wanted(EntityUid uid, Worn worn, float frameTime)
    {
        var trigger = BodyRigTrigger.Walk;
        var speed = 1f;
        if (_shown.TryGetValue(uid, out var shown))
        {
            trigger = shown.Trigger;
            if (shown.Frame is { } only)
                return worn.Variant.Poses.Find(pose => pose.Trigger == trigger && pose.Index == only) is { } pose && BakePose(worn.Variant, pose) ? pose : null;
        }
        else if (!_animate || !IsMoving(uid, out speed))
        {
            worn.Step = 0;
            worn.Elapsed = 0;
            return null;
        }

        var ready = true;
        var first = -1;
        var count = 0;
        for (var i = 0; i < worn.Variant.Poses.Count; i++)
        {
            var pose = worn.Variant.Poses[i];
            if (pose.Trigger != trigger)
                continue;

            if (first < 0)
                first = i;

            count++;
            ready &= BakePose(worn.Variant, pose);
        }

        if (!ready || count == 0)
            return null;

        // At most one lap: after a hitch the frames skip ahead rather than spin here.
        worn.Step %= count;
        worn.Elapsed += frameTime * speed;
        for (var i = 0; i < count; i++)
        {
            var time = worn.Variant.Poses[first + worn.Step].Time;
            if (worn.Elapsed < time)
                break;

            worn.Elapsed -= time;
            worn.Step = (worn.Step + 1) % count;
        }

        return worn.Variant.Poses[first + worn.Step];
    }

    /// <summary>Whether a humanoid goes somewhere on its feet, and how fast next to a human's run.</summary>
    private bool IsMoving(EntityUid uid, out float speed)
    {
        speed = 1;
        if (!TryComp<InputMoverComponent>(uid, out var mover)
            || (SharedMoverController.GetNormalizedMovement(mover.HeldMoveButtons) & MoveButtons.AnyDirection) == MoveButtons.None
            || !_actionBlocker.CanMove(uid, mover)
            || _standing.IsDown(uid)
            || _buckle.IsBuckled(uid)
            || _gravity.IsWeightless(uid))
        {
            return false;
        }

        if (TryComp<MovementSpeedModifierComponent>(uid, out var modifier))
        {
            var current = mover.Sprinting ? modifier.CurrentSprintSpeed : modifier.CurrentWalkSpeed;
            speed = Math.Clamp(current / MovementSpeedModifierComponent.DefaultBaseSprintSpeed, SlowestPlay, FastestPlay);
        }

        return true;
    }

    /// <summary>Puts a body in a frame, or back as it stands.</summary>
    private void Pose(EntityUid uid, Worn worn, BodyRigPosed? posed)
    {
        worn.Posed = posed;
        var spriteComp = Comp<SpriteComponent>(uid);
        var sprite = new Entity<SpriteComponent?>(uid, spriteComp);
        var body = posed?.Body ?? worn.Variant.Body;
        SetArt(sprite, BehindKey, body, BodyRigVariant.BehindState);
        SetArt(sprite, BodyKey, body, BodyRigVariant.BodyState);
        SetArt(sprite, FrontKey, body, BodyRigVariant.FrontState);

        List<string>? gone = null;
        foreach (var (key, state) in worn.Warped)
        {
            if (!SetArt(sprite, key, posed?.Maps ?? worn.Variant.Maps, state))
                (gone ??= new List<string>()).Add(key);
        }

        foreach (var key in gone ?? new List<string>())
        {
            worn.Warped.Remove(key);
        }

        if (worn.Facing < 0)
            worn.Facing = Facing(uid, spriteComp);

        PlaceAll(sprite, worn);
        foreach (var change in worn.Followers.Values)
        {
            change(posed);
        }
    }

    private bool SetArt(Entity<SpriteComponent?> sprite, string key, RSI rsi, string state)
    {
        if (!_sprite.LayerMapTryGet(sprite, key, out var index, false))
            return false;

        _sprite.LayerSetRsi(sprite, index, rsi, state);
        return true;
    }

    /// <summary>Whether a frame's art is here, making it unless another was made since the screen was last drawn.</summary>
    private bool BakePose(BodyRigVariant variant, BodyRigPosed posed)
    {
        if (posed.Body != null)
            return true;

        if (_bakedPose || posed.Failed || GetHuman() is not { } human)
            return false;

        _bakedPose = true;
        var baked = BodyRigBaker.Bake(BodyRigPose.Apply(variant.Rig, posed.Frame), human, variant.Present);
        var bodyStates = BodyStates(baked);
        var mapStates = MapStates(baked);
        _resources.Store(posed.BodyName, variant.Canvas, bodyStates, true);
        _resources.Store(posed.MapsName, variant.Canvas, mapStates, false);
        try
        {
            posed.Maps = LoadRsi(posed.MapsName);
            posed.Body = LoadRsi(posed.BodyName);
        }
        catch (Exception e)
        {
            Log.Error($"Frame {posed.Index} of custom body {variant.Key} didn't load: {e.Message}");
            posed.Failed = true;
        }

        // Nothing reads the files again.
        _resources.Remove(posed.BodyName, bodyStates.ConvertAll(s => s.Item1));
        _resources.Remove(posed.MapsName, mapStates.ConvertAll(s => s.Item1));
        return posed.Body != null;
    }
}

/// <summary>A body in one frame of an animation, as RSIs with the states of the standing body's.</summary>
public sealed class BodyRigPosed
{
    public string Name = "";
    public BodyRigTrigger Trigger;

    /// <summary>Which of the trigger's frames it is.</summary>
    public int Index;

    public BodyRigFrame Frame = default!;

    /// <summary>How far each part is from where it stands, by part and facing.</summary>
    public Vector2i[][] Moves = Array.Empty<Vector2i[]>();

    /// <summary>The composites and the clothing maps; null until the frame is first needed.</summary>
    public RSI? Body;

    public RSI? Maps;

    /// <summary>Whether its art couldn't be loaded.</summary>
    public bool Failed;

    /// <summary>How long it shows, in seconds.</summary>
    public float Time => Frame.Time / 1000f;

    public string BodyName => $"{Name}-body";

    public string MapsName => $"{Name}-maps";
}
