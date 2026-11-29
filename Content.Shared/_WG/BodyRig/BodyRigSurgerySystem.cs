using System.Linq;
using Content.Shared._Shitmed.Medical.Surgery;
using Content.Shared._Shitmed.Medical.Surgery.Conditions;
using Content.Shared._Shitmed.Medical.Surgery.Steps;
using Content.Shared._Shitmed.Medical.Surgery.Steps.Parts;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;

namespace Content.Shared._WG.BodyRig;

/// <summary>When a custom body's limbs can be reattached and how far along it is. The server does the attaching.</summary>
public sealed partial class BodyRigSurgerySystem : EntitySystem
{
    [Dependency] private SharedBodySystem _body = default!;
    [Dependency] private SharedSurgerySystem _surgery = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<BodyRigReattachConditionComponent, SurgeryValidEvent>(OnValid);
        SubscribeLocalEvent<BodyRigNotCoreConditionComponent, SurgeryValidEvent>(OnNotCoreValid);
        SubscribeLocalEvent<BodyRigReattachStepComponent, SurgeryCanPerformStepEvent>(OnCanReattach);
        SubscribeLocalEvent<BodyRigReattachStepComponent, SurgeryStepCompleteCheckEvent>(OnReattachCheck);
        SubscribeLocalEvent<BodyRigAffixStepComponent, SurgeryStepCompleteCheckEvent>(OnAffixCheck);
    }

    private void OnValid(Entity<BodyRigReattachConditionComponent> ent, ref SurgeryValidEvent args)
    {
        if (Loose(args.Part).Any())
            return;

        if (!TryComp<BodyRigSocketsComponent>(args.Part, out var sockets)
            || sockets.Open.Count == 0
            || _surgery.WgStumpBlocksAttachment(args.Part))
        {
            args.Cancelled = true;
        }
    }

    private void OnNotCoreValid(Entity<BodyRigNotCoreConditionComponent> ent, ref SurgeryValidEvent args)
    {
        if (TryComp<BodyRigSocketsComponent>(args.Part, out var sockets) && sockets.Core)
            args.Cancelled = true;
    }

    /// <summary>Refuses a limb the body has no place for before the surgeon spends time on it.</summary>
    private void OnCanReattach(Entity<BodyRigReattachStepComponent> ent, ref SurgeryCanPerformStepEvent args)
    {
        if (args.Invalid != StepInvalidReason.None)
            return;

        var limbs = args.Tools.Select(CompOrNull<BodyPartComponent>).OfType<BodyPartComponent>().ToList();
        if (limbs.Count == 0)
            return;

        foreach (var (part, _) in _body.GetBodyChildren(args.Body))
        {
            if (TryComp<BodyRigSocketsComponent>(part, out var sockets)
                && sockets.Open.Any(socket => limbs.Any(socket.Takes)))
            {
                return;
            }
        }

        args.Invalid = StepInvalidReason.MissingTool;
        args.Popup = Loc.GetString("wg-body-rig-surgery-misfit");
    }

    private void OnReattachCheck(Entity<BodyRigReattachStepComponent> ent, ref SurgeryStepCompleteCheckEvent args)
    {
        if (!Loose(args.Part).Any())
            args.Cancelled = true;
    }

    private void OnAffixCheck(Entity<BodyRigAffixStepComponent> ent, ref SurgeryStepCompleteCheckEvent args)
    {
        if (Loose(args.Part).Any())
            args.Cancelled = true;
    }

    /// <summary>The limbs put on a part that are yet to be sealed to it.</summary>
    public IEnumerable<Entity<BodyPartComponent>> Loose(EntityUid part)
    {
        foreach (var (limb, comp) in _body.GetBodyPartChildren(part))
        {
            if (HasComp<BodyPartReattachedComponent>(limb) && _body.GetParentPartOrNull(limb) == part)
                yield return (limb, comp);
        }
    }
}
