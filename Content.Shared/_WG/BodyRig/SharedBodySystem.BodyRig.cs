using Content.Shared._White.Standing;
using Content.Shared.Body.Components;

namespace Content.Shared.Body.Systems;

public partial class SharedBodySystem
{
    /// <summary>Sets how many legs a body needs to move at full speed; 0 means legs don't matter.</summary>
    public void WgSetRequiredLegs(Entity<BodyComponent> body, int legs)
    {
        if (body.Comp.RequiredLegs == legs)
            return;

        body.Comp.RequiredLegs = legs;
        Dirty(body);
    }

    /// <summary>
    /// Lets a part that isn't a leg carry the body, as <c>AddLeg</c> does for legs: it counts for standing and speed.
    /// </summary>
    public void WgAddMover(Entity<BodyComponent> body, EntityUid part)
    {
        if (!body.Comp.LegEntities.Add(part))
            return;

        UpdateMovementSpeed(body, body.Comp);
        Dirty(body);
        Standing.Stand(body, force: !HasComp<LayingDownComponent>(body));
    }

    /// <summary>Whether a part carries the body, as a leg or as a custom body's part that moves it.</summary>
    public static bool WgIsMover(BodyComponent body, EntityUid part)
    {
        return body.LegEntities.Contains(part);
    }

    /// <summary>Takes back <see cref="WgAddMover"/>, as <c>RemoveLeg</c> does: with nothing left to carry it, it falls.</summary>
    public void WgRemoveMover(Entity<BodyComponent> body, EntityUid part)
    {
        if (!body.Comp.LegEntities.Remove(part))
            return;

        UpdateMovementSpeed(body, body.Comp);
        Dirty(body);
        if (body.Comp.LegEntities.Count == 0 && body.Comp.RequiredLegs > 0)
            Standing.Down(body);
    }
}
