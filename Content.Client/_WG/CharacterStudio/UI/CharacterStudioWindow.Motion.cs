using System.Linq;
using Content.Client._WG.CustomMarkings;
using Content.Client._WG.CustomMarkings.UI;
using Content.Client._WG.Stylesheets;
using Content.Shared._WG.BodyRig;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._WG.CharacterStudio.UI;

// The body's walking animation: the frames to pick between, what can be done to them, and the body as it is in the one
// picked, whose parts are arranged and drawn on like the standing body's.
public sealed partial class CharacterStudioWindow
{
    /// <summary>The animation worked on.</summary>
    private const BodyRigTrigger Motion = BodyRigTrigger.Walk;

    private const float GhostAlpha = 0.35f;

    private readonly List<Button> _poseButtons = new();

    private Control _posePanel = default!;
    private Control _poseControls = default!;
    private BoxContainer _poseRow = default!;
    private Button _makeMotion = default!;
    private CustomMarkingIconButton _playMotion = default!;
    private CustomMarkingIconButton _addPose = default!;
    private CustomMarkingIconButton _removePose = default!;
    private CustomMarkingIconButton _poseEarlier = default!;
    private CustomMarkingIconButton _poseLater = default!;
    private CustomMarkingIconButton _poseTimeAll = default!;
    private CheckBox _ghostBox = default!;
    private FloatSpinBox _poseTime = default!;
    private Control _poseTimeRow = default!;
    private Button _resetPose = default!;

    /// <summary>The frame picked, or -1 for the standing body.</summary>
    private int _pose = -1;

    private bool _playingMotion;

    /// <summary>The body in the frame it was last put in, kept while neither changes.</summary>
    private (BodyRigData Body, BodyRigFrame Frame, BodyRigData Posed)? _posed;

    /// <summary>The frame before the one picked, drawn faintly over the body.</summary>
    private OwnedTexture? _ghost;

    private List<BodyRigFrame>? MotionFrames => _doc.Body?.Frames(Motion);

    /// <summary>The frame of the body worked on, or null while that is the standing body or something else.</summary>
    private BodyRigFrame? PoseFrame =>
        PickedMarking == null && _pose >= 0 && MotionFrames is { } frames && _pose < frames.Count ? frames[_pose] : null;

    /// <summary>The body as the canvas shows it: in the frame picked, or as it stands.</summary>
    private BodyRigData? ShownBody
    {
        get
        {
            if (_doc.Body is not { } body || PoseFrame is not { } frame)
                return _doc.Body;

            if (_posed is not { } known || !ReferenceEquals(known.Body, body) || !ReferenceEquals(known.Frame, frame))
                _posed = known = (body, frame, BodyRigPose.Apply(body, frame));

            return known.Posed;
        }
    }

    /// <summary>Most frames the server lets an animation have.</summary>
    private int MaxPoses => Math.Min(BodyRigRules.MaxFramesCap, _bodies.Limits.MaxFrames);

    private Control BuildPosePanel()
    {
        _poseRow = Row();
        _poseRow.SeparationOverride = 2;
        _makeMotion = TextButton("wg-character-studio-motion-make", AddPose);
        _makeMotion.ToolTip = Loc.GetString("wg-character-studio-motion-make-tooltip");
        _playMotion = new CustomMarkingIconButton("play", Loc.GetString("wg-character-studio-motion-play"), IconScale) { ToggleMode = true };
        _playMotion.AddStyleClass(StyleWolfgate.StyleClassCreatorToggle);
        _playMotion.OnToggled += args => SetPlayingMotion(args.Pressed);
        _addPose = Command("add", "wg-character-studio-motion-add", AddPose);
        _removePose = Command("remove", "wg-character-studio-motion-remove", RemovePose);
        _poseEarlier = Command("left", "wg-character-studio-motion-earlier", () => MovePose(-1));
        _poseLater = Command("right", "wg-character-studio-motion-later", () => MovePose(1));
        _poseTimeAll = Command("timeall", "wg-character-studio-motion-time-all", () =>
        {
            if (PoseFrame is { } picked)
                EditBody(body => body.Frames(Motion)!.ForEach(frame => frame.Time = picked.Time));
        });
        _ghostBox = Check("wg-custom-marking-editor-onion-skin", "wg-character-studio-motion-ghost-tooltip", true, _ => UpdateStack());
        _poseTime = new FloatSpinBox(0.01f, 2)
        {
            Name = "PoseTime",
            HorizontalExpand = true,
            IsValid = seconds => MathF.Round(seconds * 1000) is >= BodyRigRules.MinFrameTime and <= BodyRigRules.MaxFrameTime,
        };
        _poseTime.OnValueChanged += args => EditFrame((_, frame) => frame.Time = (int) MathF.Round(args.Value * 1000));
        _resetPose = TextButton("wg-character-studio-motion-reset", () =>
        {
            if (PickedPart != null)
                EditFrame((body, frame) => StudioBody.ResetPart(body, frame, _pick.Id));
        });
        _poseTimeRow = Row(FieldLabel("wg-character-studio-motion-time"), _poseTime, _resetPose);
        _poseTimeRow.ToolTip = Loc.GetString("wg-character-studio-motion-time-tooltip",
            ("min", BodyRigRules.MinFrameTime / 1000f),
            ("max", BodyRigRules.MaxFrameTime / 1000f));

        var heading = Heading("wg-character-studio-motion");
        heading.HorizontalExpand = true;
        _poseControls = Column(
            _poseRow,
            Row(_playMotion, _addPose, _removePose, _poseEarlier, _poseLater, _poseTimeAll, _ghostBox),
            _poseTimeRow);
        return _posePanel = Column(Row(heading, _makeMotion), _poseControls);
    }

    private void FillPoses()
    {
        var count = MotionFrames?.Count ?? 0;
        var shows = _doc.Body != null && PickedMarking == null && _mode is StudioMode.Draw or StudioMode.Arrange;
        _posePanel.Visible = shows && (MaxPoses > 0 || count > 0);
        _makeMotion.Visible = count == 0;
        _poseControls.Visible = count > 0;
        if (_poseButtons.Count != count + 1)
            MakePoseButtons(count);

        for (var i = 0; i < _poseButtons.Count; i++)
        {
            _poseButtons[i].Pressed = i == _pose + 1;
        }

        _playMotion.Pressed = _playingMotion;
        var picked = PoseFrame;
        var reason = picked == null ? Loc.GetString("wg-character-studio-reason-pose") : null;
        Allow(_addPose, Loc.GetString("wg-character-studio-motion-add"),
            count >= MaxPoses ? Loc.GetString("wg-character-studio-reason-max-poses", ("max", MaxPoses)) : null);
        Allow(_removePose, Loc.GetString("wg-character-studio-motion-remove"), reason);
        Allow(_poseEarlier, Loc.GetString("wg-character-studio-motion-earlier"), reason);
        Allow(_poseLater, Loc.GetString("wg-character-studio-motion-later"), reason);
        Allow(_poseTimeAll, Loc.GetString("wg-character-studio-motion-time-all"), reason);
        _poseTimeRow.Visible = picked != null;
        _poseTime.Value = (picked?.Time ?? BodyRigFrame.DefaultTime) / 1000f;
        Allow(_resetPose, Loc.GetString("wg-character-studio-motion-reset-tooltip"),
            PickedPart == null ? Loc.GetString("wg-character-studio-reason-pick-part") : null);
    }

    /// <summary>Makes a button for the standing body and one for each frame.</summary>
    private void MakePoseButtons(int count)
    {
        _poseRow.RemoveAllChildren();
        _poseButtons.Clear();
        var group = new ButtonGroup();
        for (var i = -1; i < count; i++)
        {
            var pose = i;
            var button = new Button
            {
                Text = i < 0 ? Loc.GetString("wg-character-studio-motion-standing") : (i + 1).ToString(),
                ToolTip = Loc.GetString(i < 0 ? "wg-character-studio-motion-standing-tooltip" : "wg-character-studio-motion-frame-tooltip"),
                ToggleMode = true,
                Group = group,
                StyleClasses = { StyleWolfgate.StyleClassCreatorToggle },
            };
            button.OnPressed += _ => PickPose(pose);
            _poseButtons.Add(button);
            _poseRow.AddChild(button);
        }
    }

    /// <summary>Picks a frame of the animation to work on, or the standing body for -1.</summary>
    public void PickPose(int pose)
    {
        EndStroke();
        _playingMotion = false;
        _pose = Math.Clamp(pose, -1, (MotionFrames?.Count ?? 0) - 1);
        if (ModeReason(_mode) != null)
            SetMode(StudioMode.Draw);

        LoadSketch();
        Changed(false);
    }

    /// <summary>Goes a frame on or back, round from the last to the first.</summary>
    private void StepPose(int by)
    {
        var count = MotionFrames?.Count ?? 0;
        if (count > 0)
            PickPose(_pose >= 0 ? (_pose + by + count) % count : by > 0 ? 0 : count - 1);
    }

    /// <summary>Runs an edit of the frame picked.</summary>
    private void EditFrame(Action<BodyRigData, BodyRigFrame> edit)
    {
        if (PoseFrame != null)
            EditBody(body => edit(body, body.Frames(Motion)![_pose]));
    }

    /// <summary>Adds a frame after the one picked, as a copy of it, and picks it.</summary>
    private void AddPose()
    {
        if ((MotionFrames?.Count ?? 0) < MaxPoses)
            EditBody(body => _pose = StudioBody.AddFrame(body, Motion, _pose));
    }

    private void RemovePose()
    {
        if (PoseFrame == null)
            return;

        EditBody(body =>
        {
            StudioBody.RemoveFrame(body, Motion, _pose);
            _pose = Math.Min(_pose, (body.Frames(Motion)?.Count ?? 0) - 1);
        });
    }

    /// <summary>Moves the frame picked along the animation, as far as it goes.</summary>
    private void MovePose(int by)
    {
        if (PoseFrame == null || MotionFrames is not { } frames || _pose + by < 0 || _pose + by >= frames.Count)
            return;

        EditBody(body =>
        {
            var moved = body.Frames(Motion)!;
            (moved[_pose], moved[_pose + by]) = (moved[_pose + by], moved[_pose]);
            _pose += by;
        });
    }

    /// <summary>Has the dolls walk on the spot, or stop.</summary>
    private void SetPlayingMotion(bool playing)
    {
        _playingMotion = playing && MotionFrames != null;
        _playMotion.Pressed = _playingMotion;
        ShowPoses();
    }

    /// <summary>Keeps the frame picked among those there are.</summary>
    private void CheckPose()
    {
        var count = MotionFrames?.Count ?? 0;
        _pose = Math.Min(_pose, count - 1);
        _playingMotion &= count > 0;
    }

    /// <summary>Puts the dolls in the frame picked, or lets them play. The canvas' own never plays.</summary>
    private void ShowPoses()
    {
        foreach (var doll in _dolls.Concat(_outfitDolls).Append(_body))
        {
            if (doll is not { } uid)
                continue;

            if (_playingMotion && doll != _body)
                _bodies.ShowFrames(uid, Motion);
            else if (PoseFrame != null)
                _bodies.ShowFrames(uid, Motion, _pose);
            else
                _bodies.Stand(uid);
        }
    }

    /// <summary>Remakes the faint picture of the frame before the one picked; the first one's is the last.</summary>
    private void UpdateGhost()
    {
        _ghost?.Dispose();
        _ghost = null;
        if (PoseFrame == null || !_ghostBox.Pressed || _doc.Body is not { } body || MotionFrames is not { } frames)
            return;

        var before = frames.Count > 1 ? BodyRigPose.Apply(body, frames[(_pose + frames.Count - 1) % frames.Count]) : body;
        var parts = CustomMarkingSystem.RigOrder(before, Facing).Where(part => !_hidden.Contains(part)).ToList();
        _ghost = _stack.Load(BodyRigRules.Tint(before, Skin, Eyes), parts, Facing);
    }

    private void DrawGhost(DrawingHandleScreen handle)
    {
        if (_ghost != null && _mode is StudioMode.Draw or StudioMode.Arrange)
            handle.DrawTextureRect(_ghost, _canvas.PixelSizeBox, Color.White.WithAlpha(GhostAlpha));
    }
}
