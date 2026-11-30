using System.Linq;
using Content.Shared._Shitmed.Targeting;
using Content.Shared._WG.LimbTargeting;
using Content.Shared.Body.Part;
using Content.Shared.Damage;
using Content.Shared.FixedPoint;
using Robust.Shared.Random;

namespace Content.Shared._WG.Wolfmed.Targeting;

// Zones that hold several limbs: which one a hit lands on, and which one a treatment is given to.
public sealed partial class WoundTargetResolver
{
    [Dependency] private IRobustRandom _random = default!;

    /// <summary>The part damage dealt now lands on, for callers that know it, such as surgery; set around the call.</summary>
    public EntityUid? Exact;

    /// <summary>The attached limbs in a zone, in the order they are numbered. The groin's are the tails and segments, then the torso.</summary>
    public List<EntityUid> GetLimbs(EntityUid body, TargetBodyPart zone)
    {
        var limbs = new List<(EntityUid Id, int Order)>();
        EntityUid? last = null;
        var (type, symmetry) = _body.ConvertTargetBodyPart(zone);
        foreach (var (id, part) in _body.GetBodyChildren(body))
        {
            if (zone == TargetBodyPart.Groin && part.PartType == BodyPartType.Torso)
            {
                last = id;
                continue;
            }

            var inZone = WGLimbTargeting.ExtraZone(part.PartType) is { } extra
                ? extra == zone
                : part.PartType == type && zone != TargetBodyPart.Groin
                  && (type is BodyPartType.Torso or BodyPartType.Head || part.Symmetry == symmetry);

            if (inZone)
                limbs.Add((id, CompOrNull<WGLimbComponent>(id)?.Order ?? int.MaxValue));
        }

        // OrderBy keeps the body's own order between equals.
        var sorted = limbs.OrderBy(limb => limb.Order).Select(limb => limb.Id).ToList();
        if (last is { } torso)
            sorted.Add(torso);

        return sorted;
    }

    /// <summary>The zone a part is hit in, with a tail or segment in the groin; null for a part no zone holds.</summary>
    public TargetBodyPart? GetZone(BodyPartComponent part)
    {
        return _body.GetTargetBodyPart(part) ?? WGLimbTargeting.ExtraZone(part.PartType);
    }

    /// <summary>The limb an attacker aims at in a zone, if that is the zone they aim at.</summary>
    public byte LimbFor(EntityUid? attacker, TargetBodyPart zone)
    {
        return TryComp(attacker, out TargetingComponent? targeting) && targeting.Target == zone ? targeting.Limb : (byte) 0;
    }

    /// <summary>The limb a hit on a zone lands on: the one aimed at, or the last when it has fewer, or any by size.</summary>
    private bool TryPick(EntityUid body, TargetBodyPart zone, byte limb, out EntityUid part)
    {
        part = default;
        var limbs = GetLimbs(body, zone);
        if (limbs.Count == 0)
            return false;

        if (limb > 0 || limbs.Count == 1)
        {
            part = limbs[Math.Clamp((int) limb, 1, limbs.Count) - 1];
            return true;
        }

        // A limb drawn tiny is still hit, and one drawn huge doesn't take every hit.
        var sizes = limbs.Select(Size).ToList();
        var mean = sizes.Average();
        sizes = sizes.Select(size => Math.Clamp(size, mean * 0.5f, mean * 1.5f)).ToList();
        var roll = _random.NextFloat() * sizes.Sum();
        for (var i = 0; i < limbs.Count; i++)
        {
            part = limbs[i];
            roll -= sizes[i];
            if (roll < 0f)
                break;
        }

        return true;
    }

    /// <summary>The same for the zone that holds a type of limb, where a hand or foot is missing.</summary>
    private bool TryPickOf(EntityUid body, BodyPartType type, BodyPartSymmetry symmetry, byte limb, out EntityUid part)
    {
        part = default;
        return _body.GetTargetBodyPart(type, symmetry) is { } zone && TryPick(body, zone, limb, out part);
    }

    private float Size(EntityUid part)
    {
        return CompOrNull<WGLimbComponent>(part)?.Size ?? 1f;
    }

    /// <summary>
    /// The limb a treatment is for: the one the user aims at, or of a zone's limbs the worst hurt it can treat. When
    /// it can treat none of them it is the zone's own, so the refusal says why.
    /// </summary>
    public bool TryResolveTreatment(EntityUid body, EntityUid user, Func<EntityUid, bool>? canTreat, out EntityUid part)
    {
        part = default;
        if (!TryComp(user, out TargetingComponent? targeting) || !SharedTargetingSystem.IsSelectable(targeting.Target))
            return false;

        var limbs = GetLimbs(body, targeting.Target);
        if (limbs.Count > 1)
        {
            if (targeting.Limb > 0)
                return TryPick(body, targeting.Target, targeting.Limb, out part);

            EntityUid? worst = null;
            var most = FixedPoint2.Zero;
            foreach (var limb in limbs)
            {
                var damage = CompOrNull<DamageableComponent>(limb)?.TotalDamage ?? FixedPoint2.Zero;
                if (worst != null && damage <= most || canTreat != null && !canTreat(limb))
                    continue;

                worst = limb;
                most = damage;
            }

            if (worst is { } found)
            {
                part = found;
                return true;
            }
        }

        return TryResolveExact(body, targeting.Target, out part);
    }
}
