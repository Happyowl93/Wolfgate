using System.Linq;
using Content.Shared._White.Standing;
using Content.Shared.Body.Components;
using Content.Shared.Body.Part;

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
    /// Moves a limb, with what hangs from it, to another part of its body without it counting as lost on the way.
    /// </summary>
    public bool WgMovePart(EntityUid part, EntityUid parent, string slot)
    {
        if (!TryComp(part, out BodyPartComponent? comp)
            || !Containers.TryGetContainingContainer((part, null, null), out var container))
        {
            return false;
        }

        WgCuttingLoose = true;
        try
        {
            if (!Containers.Remove(part, container, reparent: false, force: true))
                return false;
        }
        finally
        {
            WgCuttingLoose = false;
        }

        return TryCreatePartSlotAndAttach(parent, slot, part, comp.PartType);
    }

    /// <summary>The hand on an arm, if it has one.</summary>
    private (EntityUid Id, BodyPartComponent Component) WgHandOf(EntityUid arm)
    {
        return GetBodyPartChildren(arm).FirstOrDefault(part => part.Component.PartType == BodyPartType.Hand && GetParentPartOrNull(part.Id) == arm);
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
