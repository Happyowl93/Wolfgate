using Content.Shared._WG.BodyRig;

namespace Content.Client._WG.CharacterStudio;

// The frames of a body's animations. A part moves with what it is attached to, so a frame only lists what a part does
// besides that; whatever changes the parts keeps the frames right.
public static partial class StudioBody
{
    /// <summary>Adds a frame after another as a copy of it, or one as the body stands at the end. Returns its index.</summary>
    /// <param name="after">The frame copied, or -1 for the standing body.</param>
    public static int AddFrame(BodyRigData body, BodyRigTrigger trigger, int after, int number = 0)
    {
        var frames = body.Frames(trigger, number);
        if (frames == null)
        {
            frames = new List<BodyRigFrame>();
            body.Animations.Add(new BodyRigAnimation { Trigger = trigger, Frames = frames });
        }

        var copies = after >= 0 && after < frames.Count;
        var at = copies ? after + 1 : frames.Count;
        frames.Insert(at, copies ? frames[after].Clone() : new BodyRigFrame());
        return at;
    }

    /// <summary>Adds a pose of one frame, as the body stands, after the others. Returns its place among them.</summary>
    /// <param name="name">Names a pose by its number, from 1; tried until one is free.</param>
    public static int AddPose(BodyRigData body, Func<int, string> name)
    {
        var count = body.Count(BodyRigTrigger.Pose);
        var number = count + 1;
        while (body.Animations.Exists(pose => string.Equals(pose.Name, name(number), StringComparison.OrdinalIgnoreCase)))
        {
            number++;
        }

        var pose = new BodyRigAnimation { Trigger = BodyRigTrigger.Pose, Name = name(number) };
        pose.Frames.Add(new BodyRigFrame());
        body.Animations.Add(pose);
        return count;
    }

    /// <summary>Takes a frame away, and the animation with its last one.</summary>
    public static void RemoveFrame(BodyRigData body, BodyRigTrigger trigger, int index, int number = 0)
    {
        if (body.Frames(trigger, number) is not { } frames || index < 0 || index >= frames.Count)
            return;

        frames.RemoveAt(index);
        body.Animations.RemoveAll(animation => animation.Frames.Count == 0);
    }

    /// <summary>Moves a part in a frame, with all attached to it or without.</summary>
    public static void Pose(BodyRigData body, BodyRigFrame frame, int index, Vector2i[] by, bool attached)
    {
        var changed = frame.Ensure(index);
        var moves = new Vector2i[BodyRigRules.Facings];
        for (var f = 0; f < moves.Length; f++)
        {
            var to = new Vector2i(
                Math.Clamp(changed.X[f] + by[f].X, -body.Canvas, body.Canvas),
                Math.Clamp(changed.Y[f] + by[f].Y, -body.Canvas, body.Canvas));
            moves[f] = to - new Vector2i(changed.X[f], changed.Y[f]);
            (changed.X[f], changed.Y[f]) = (to.X, to.Y);
        }

        foreach (var part in attached ? Subtree(body, index) : new List<int> { index })
        {
            if (frame.Get(part) is { Pixels: { } drawn } redrawn)
                redrawn.Pixels = BodyRigPose.Shift(drawn, body.Canvas, moves);
        }

        // Parts move with what they are attached to, so the ones that stay have to move back.
        for (var i = 0; i < body.Parts.Count && !attached; i++)
        {
            if (body.Parts[i].Parent != index)
                continue;

            var child = frame.Ensure(i);
            for (var f = 0; f < moves.Length; f++)
            {
                child.X[f] = Math.Clamp(child.X[f] - moves[f].X, -body.Canvas, body.Canvas);
                child.Y[f] = Math.Clamp(child.Y[f] - moves[f].Y, -body.Canvas, body.Canvas);
            }
        }

        frame.Parts.RemoveAll(part => part.IsEmpty);
    }

    /// <summary>Takes a part back to how it stands in a frame. What is attached to it goes back with it.</summary>
    public static void ResetPart(BodyRigData body, BodyRigFrame frame, int index)
    {
        if (frame.Get(index) is not { } changed)
            return;

        var back = new Vector2i[BodyRigRules.Facings];
        for (var f = 0; f < back.Length; f++)
        {
            back[f] = new Vector2i(-changed.X[f], -changed.Y[f]);
        }

        changed.Pixels = null;
        Pose(body, frame, index, back, true);
    }

    /// <summary>Moves what was drawn anew of a part along with the art it stands in.</summary>
    public static void MoveRedrawn(BodyRigData body, int index, Vector2i[] by)
    {
        foreach (var frame in Frames(body))
        {
            if (frame.Get(index) is { Pixels: { } drawn } changed)
                changed.Pixels = BodyRigPose.Shift(drawn, body.Canvas, by);
        }
    }

    private static IEnumerable<BodyRigFrame> Frames(BodyRigData body)
    {
        foreach (var animation in body.Animations)
        {
            foreach (var frame in animation.Frames)
            {
                yield return frame;
            }
        }
    }

    /// <summary>Gives parts taken from a body what its frames do to them.</summary>
    private static void ExtractFrames(BodyRigData body, BodyRigData loose, List<int> parts)
    {
        foreach (var animation in body.Animations)
        {
            var copy = animation.Clone();
            foreach (var frame in copy.Frames)
            {
                frame.Parts.RemoveAll(part => !parts.Contains(part.Part));
                foreach (var part in frame.Parts)
                {
                    part.Part = parts.IndexOf(part.Part);
                }
            }

            loose.Animations.Add(copy);
        }
    }

    /// <summary>Adds what another body's frames do to the parts added from it, where both have the same animation.</summary>
    private static void GraftFrames(BodyRigData body, BodyRigData loose, int first)
    {
        var numbers = new Dictionary<BodyRigTrigger, int>();
        foreach (var animation in loose.Animations)
        {
            var number = numbers.GetValueOrDefault(animation.Trigger);
            numbers[animation.Trigger] = number + 1;
            if (body.Animation(animation.Trigger, number) is not { } known || known.Name != animation.Name || known.Frames.Count != animation.Frames.Count)
                continue;

            var frames = known.Frames;

            for (var i = 0; i < frames.Count; i++)
            {
                foreach (var part in animation.Frames[i].Parts)
                {
                    var copy = part.Clone();
                    copy.Part += first;
                    if (copy.Pixels != null)
                        copy.Pixels = Shift(copy.Pixels, loose.Canvas, body.Canvas, body.FrameX - loose.FrameX, body.FrameY - loose.FrameY);

                    frames[i].Parts.Add(copy);
                }
            }
        }
    }

    /// <summary>Flips what the frames do to a twin, as its art and anchors are flipped.</summary>
    private static void MirrorFrames(BodyRigData body, int twin)
    {
        foreach (var frame in Frames(body))
        {
            if (frame.Get(twin) is not { } changed)
                continue;

            (changed.X[2], changed.X[3]) = (changed.X[3], changed.X[2]);
            (changed.Y[2], changed.Y[3]) = (changed.Y[3], changed.Y[2]);
            for (var f = 0; f < BodyRigRules.Facings; f++)
            {
                changed.X[f] = -changed.X[f];
            }

            if (changed.Pixels != null)
                changed.Pixels = MirrorPixels(changed.Pixels, body);
        }
    }

    /// <summary>Drops a part about to be taken away from every frame; what hangs from it keeps the move it made.</summary>
    private static void RemoveFromFrames(BodyRigData body, int index)
    {
        foreach (var frame in Frames(body))
        {
            if (frame.Get(index) is { } gone)
            {
                frame.Parts.Remove(gone);
                for (var i = 0; i < body.Parts.Count; i++)
                {
                    if (body.Parts[i].Parent != index)
                        continue;

                    var child = frame.Ensure(i);
                    for (var f = 0; f < BodyRigRules.Facings; f++)
                    {
                        child.X[f] = Math.Clamp(child.X[f] + gone.X[f], -body.Canvas, body.Canvas);
                        child.Y[f] = Math.Clamp(child.Y[f] + gone.Y[f], -body.Canvas, body.Canvas);
                    }
                }
            }

            frame.Parts.RemoveAll(part => part.IsEmpty);
            foreach (var part in frame.Parts)
            {
                if (part.Part > index)
                    part.Part--;
            }
        }
    }

    private static void ReorderFrames(BodyRigData body, List<int> order)
    {
        foreach (var frame in Frames(body))
        {
            foreach (var part in frame.Parts)
            {
                part.Part = order.IndexOf(part.Part);
            }
        }
    }

    /// <summary>Takes the frames along to a canvas of another size.</summary>
    private static void ResizeFrames(BodyRigData body, int canvas, int dx, int dy)
    {
        foreach (var frame in Frames(body))
        {
            foreach (var part in frame.Parts)
            {
                if (part.Pixels != null)
                    part.Pixels = Shift(part.Pixels, body.Canvas, canvas, dx, dy);

                for (var f = 0; f < BodyRigRules.Facings; f++)
                {
                    part.X[f] = Math.Clamp(part.X[f], -canvas, canvas);
                    part.Y[f] = Math.Clamp(part.Y[f], -canvas, canvas);
                }
            }
        }
    }
}
