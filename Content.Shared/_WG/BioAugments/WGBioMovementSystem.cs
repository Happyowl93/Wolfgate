using Content.Shared.Carrying;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Systems;

namespace Content.Shared._WG.BioAugments;

/// <summary>Predict the host's hauling bonus and late rejection weakness.</summary>
public sealed class WGBioMovementSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<WGBioStatusComponent, RefreshMovementSpeedModifiersEvent>(OnSpeed);
    }

    private void OnSpeed(Entity<WGBioStatusComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        var factor = ent.Comp.Weak ? 0.8f : 1f;
        if (HasComp<CarryingSlowdownComponent>(ent))
            factor *= 1f + ent.Comp.Muscle * 0.09f;
        else if (CompOrNull<PullerComponent>(ent)?.Pulling != null)
            factor *= 1f + ent.Comp.Muscle * 0.017f;

        // Match S.P.E.E.D legs at stage III while walking stays at the normal pace.
        args.ModifySpeed(factor, factor * (1f + ent.Comp.Muscle * 0.05f));
    }
}
