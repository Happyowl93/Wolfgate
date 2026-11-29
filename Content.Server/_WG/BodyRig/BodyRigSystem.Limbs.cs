using System.Linq;
using Content.Shared._Shitmed.Body.Events;
using Content.Shared._Shitmed.Humanoid.Events;
using Content.Shared._WG.BodyRig;
using Content.Shared._WG.GearMounts;
using Content.Shared._WG.LimbTargeting;
using Content.Shared.Body.Components;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Content.Shared.Damage;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Movement.Components;
using Content.Shared.Humanoid;
using Robust.Shared.Prototypes;

namespace Content.Server._WG.BodyRig;

// Gameplay follows the body: its arm, hand, leg, foot and tail parts become that many limbs, so four hand parts are
// four hands and a body with no feet has no shoes. The torso and head always stay, as the organs live there. A limb
// given an ability its kind lacks (a tail that holds items, an arm the body walks on) gets it here, and loses it
// while the limb is off or disabled.
public sealed partial class BodyRigSystem
{
    [Dependency] private SharedBodySystem _body = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private MetaDataSystem _meta = default!;
    [Dependency] private WGGearMountSystem _mounts = default!;

    /// <summary>The limbs a species lacking one of its own is given.</summary>
    private static readonly Dictionary<(BodyPartType, BodyPartSymmetry), EntProtoId> HumanLimbs = new()
    {
        [(BodyPartType.Arm, BodyPartSymmetry.Left)] = "LeftArmHuman",
        [(BodyPartType.Arm, BodyPartSymmetry.Right)] = "RightArmHuman",
        [(BodyPartType.Hand, BodyPartSymmetry.Left)] = "LeftHandHuman",
        [(BodyPartType.Hand, BodyPartSymmetry.Right)] = "RightHandHuman",
        [(BodyPartType.Leg, BodyPartSymmetry.Left)] = "LeftLegHuman",
        [(BodyPartType.Leg, BodyPartSymmetry.Right)] = "RightLegHuman",
        [(BodyPartType.Foot, BodyPartSymmetry.Left)] = "LeftFootHuman",
        [(BodyPartType.Foot, BodyPartSymmetry.Right)] = "RightFootHuman",
        [(BodyPartType.Tail, BodyPartSymmetry.None)] = "WGBodyRigTail",
    };

    /// <summary>Damage of a group on one part at which its wounds show at each tier.</summary>
    private static readonly FixedPoint2[] WoundTiers = { 10, 35, 70 };

    private static readonly TimeSpan WoundUpdate = TimeSpan.FromSeconds(1);

    private void InitializeLimbs()
    {
        // Shitmed owns (BodyComponent, ProfileLoadFinishedEvent) and Genitals (HumanoidAppearanceComponent, ...).
        SubscribeLocalEvent<HandsComponent, ProfileLoadFinishedEvent>(OnProfileLoaded);
        SubscribeLocalEvent<BodyRigLimbsComponent, BodyPartRemovedEvent>(OnPartRemoved);
        SubscribeLocalEvent<BodyRigLimbsComponent, BodyPartAddedEvent>(OnPartAdded);
        SubscribeLocalEvent<BodyRigGrantedPartComponent, BodyPartComponentsModifyEvent>(OnPartToggled);
    }

    private void OnProfileLoaded(Entity<HandsComponent> ent, ref ProfileLoadFinishedEvent args)
    {
        if (!TryComp<HumanoidAppearanceComponent>(ent, out var humanoid))
            return;

        if (humanoid.BodyRig is not { } hash)
        {
            if (TryComp<BodyRigLimbsComponent>(ent, out var limbs))
            {
                foreach (var part in limbs.Granted.Keys)
                {
                    Revoke((ent, limbs), part);
                }

                foreach (var part in limbs.Parts.Keys.Where(part => !TerminatingOrDeleted(part)))
                {
                    RemComp<WGLimbComponent>(part);
                    Rename(part, null);
                }
            }

            RemComp<BodyRigLimbsComponent>(ent);
            RemComp<BodyRigWoundsComponent>(ent);
            _mounts.SetMounts(ent, new List<WGGearMount>());
            return;
        }

        FitWhenLoaded(ent, hash);
    }

    private async void FitWhenLoaded(EntityUid uid, string hash)
    {
        var rig = await GetBody(hash);
        if (rig == null
            || TerminatingOrDeleted(uid)
            || !TryComp<HumanoidAppearanceComponent>(uid, out var humanoid)
            || humanoid.BodyRig != hash)
        {
            return;
        }

        FitLimbs(uid, hash, rig);
    }

    /// <summary>Adds and takes away limbs until the body has one for each of the custom body's limb parts.</summary>
    public void FitLimbs(EntityUid uid, string hash, BodyRigData rig)
    {
        if (!TryComp<BodyComponent>(uid, out var body) || body.RootContainer.ContainedEntity is not { } torso)
            return;

        // Read before the legs may go, and kept, so a body later refitted to other legs still moves at its species' speed.
        var speed = LegSpeed((uid, body));
        var limbs = EnsureComp<BodyRigLimbsComponent>(uid);
        limbs.Speed ??= speed;
        foreach (var part in limbs.Granted.Keys)
        {
            Revoke((uid, limbs), part);
        }

        limbs.Granted.Clear();

        // Nothing is required while limbs come and go, so swapping legs for a tail doesn't knock the body down.
        _body.WgSetRequiredLegs((uid, body), 0);

        limbs.Hash = hash;
        limbs.Parts.Clear();
        limbs.Shows.Clear();
        limbs.Mounts.Clear();

        Fit(uid, torso, rig, BodyPartType.Arm, null, limbs);
        Fit(uid, torso, rig, BodyPartType.Hand, BodyPartType.Arm, limbs);
        Fit(uid, torso, rig, BodyPartType.Leg, null, limbs);
        Fit(uid, torso, rig, BodyPartType.Foot, BodyPartType.Leg, limbs);
        Fit(uid, torso, rig, BodyPartType.Tail, null, limbs);

        foreach (var (entity, index) in limbs.Parts)
        {
            var given = rig.Parts[index].Abilities & ~BodyRigRules.Innate(rig.Parts[index].Kind);
            if (given == BodyRigAbility.None)
                continue;

            limbs.Granted[entity] = new BodyRigGrant(given, rig.Parts[index].Side);
            EnsureComp<BodyRigGrantedPartComponent>(entity);
            Grant((uid, limbs), entity);
        }

        // Every part that carries the body counts; losing them all must not knock down a body that never had any.
        _body.WgSetRequiredLegs((uid, body), BodyRigRules.Count(rig, BodyRigAbility.Moves));
        _body.UpdateMovementSpeed(uid, body);

        // The torso and head stand for the custom body's own; with no head part, head wounds show on the torso.
        var torsoPart = rig.Parts.FindIndex(p => p.Kind == BodyRigKind.Torso);
        var headPart = rig.Parts.FindIndex(p => p.Kind == BodyRigKind.Head);
        limbs.Parts[torso] = torsoPart;
        limbs.Shows[torsoPart] = torso;
        foreach (var (head, _) in _body.GetBodyChildrenOfType(uid, BodyPartType.Head, body))
        {
            if (headPart >= 0)
            {
                limbs.Parts[head] = headPart;
                limbs.Shows[headPart] = head;
            }

            break;
        }

        // What aiming at a zone with several limbs goes by, and what examining and the health analyzer call them.
        foreach (var (entity, index) in limbs.Parts)
        {
            if (index < 0)
                continue;

            var limb = EnsureComp<WGLimbComponent>(entity);
            limb.Order = index;
            limb.Size = Math.Max(1, BodyRigRules.OpaquePixels(rig.Parts[index]));
            if (entity != torso && rig.Parts[index].Kind != BodyRigKind.Head)
                Rename(entity, rig.Parts[index].Name);
        }

        if (TryComp<HumanoidAppearanceComponent>(uid, out var humanoid) && humanoid.BodyRigPresent != ulong.MaxValue)
        {
            humanoid.BodyRigPresent = ulong.MaxValue;
            Dirty(uid, humanoid);
        }

        foreach (var mount in _mounts.MountsOf(rig))
        {
            limbs.Mounts.Add((mount, BodyRigRules.Chain(rig, mount.Part)));
        }

        _mounts.SetMounts(uid, limbs.Mounts.Select(m => m.Mount).ToList());

        var wounds = EnsureComp<BodyRigWoundsComponent>(uid);
        wounds.Tiers = new List<byte>(new byte[rig.Parts.Count * 2]);
        Dirty(uid, wounds);
    }

    /// <summary>Names a limb as its custom body does, without what would be markup; or as its prototype does.</summary>
    private void Rename(EntityUid limb, string? name)
    {
        name = name?.Replace("[", "").Replace("]", "").Trim();
        if (string.IsNullOrEmpty(name))
            name = MetaData(limb).EntityPrototype?.Name ?? MetaData(limb).EntityName;

        _meta.SetEntityName(limb, name);
    }

    /// <summary>
    /// The sides the custom body's parts of a kind are on; middle ones go left and right by turns. Tails have no
    /// side.
    /// </summary>
    private static List<(int Part, BodyPartSymmetry Side)> Wanted(BodyRigData rig, BodyRigKind kind)
    {
        var wanted = new List<(int, BodyPartSymmetry)>();
        var left = true;
        for (var i = 0; i < rig.Parts.Count; i++)
        {
            var part = rig.Parts[i];
            if (part.Kind != kind)
                continue;

            if (kind == BodyRigKind.Tail)
            {
                wanted.Add((i, BodyPartSymmetry.None));
                continue;
            }

            var side = part.Side switch
            {
                BodyRigSide.Left => BodyPartSymmetry.Left,
                BodyRigSide.Right => BodyPartSymmetry.Right,
                _ => left ? BodyPartSymmetry.Left : BodyPartSymmetry.Right,
            };

            if (part.Side == BodyRigSide.Middle)
                left = !left;

            wanted.Add((i, side));
        }

        return wanted;
    }

    private static BodyRigKind RoleOf(BodyPartType type)
    {
        return type switch
        {
            BodyPartType.Arm => BodyRigKind.Arm,
            BodyPartType.Hand => BodyRigKind.Hand,
            BodyPartType.Leg => BodyRigKind.Leg,
            BodyPartType.Tail => BodyRigKind.Tail,
            _ => BodyRigKind.Foot,
        };
    }

    /// <summary>
    /// Makes the body's limbs of one type match the custom body's, side by side. A hand or foot goes on a limb of
    /// <paramref name="carrier"/> type on its side that has none, else on the torso.
    /// </summary>
    private void Fit(EntityUid uid, EntityUid torso, BodyRigData rig, BodyPartType type, BodyPartType? carrier, BodyRigLimbsComponent limbs)
    {
        var wanted = Wanted(rig, RoleOf(type));
        var sides = type == BodyPartType.Tail
            ? new[] { BodyPartSymmetry.None }
            : new[] { BodyPartSymmetry.Left, BodyPartSymmetry.Right };

        foreach (var side in sides)
        {
            var want = wanted.Where(w => w.Side == side).Select(w => w.Part).ToList();
            var have = _body.GetBodyChildrenOfType(uid, type)
                .Where(p => p.Component.Symmetry == side)
                .Select(p => p.Id)
                .ToList();

            var template = have.Count > 0 && MetaData(have[0]).EntityPrototype is { } proto
                ? new EntProtoId(proto.ID)
                : HumanLimbs[(type, side)];

            while (have.Count > want.Count)
            {
                RemoveQuietly(have[^1]);
                have.RemoveAt(have.Count - 1);
            }

            for (var n = have.Count; n < want.Count; n++)
            {
                var parent = torso;
                if (carrier is { } carrierType)
                {
                    var carrying = have.Select(limb => _body.GetParentPartOrNull(limb)).ToHashSet();
                    foreach (var (candidate, candidateComp) in _body.GetBodyChildrenOfType(uid, carrierType))
                    {
                        if (candidateComp.Symmetry != side || carrying.Contains(candidate))
                            continue;

                        parent = candidate;
                        break;
                    }
                }

                var limb = Spawn(template, Transform(uid).Coordinates);
                var limbComp = Comp<BodyPartComponent>(limb);
                limbComp.Symmetry = side;

                // A part joins the body only in a slot named after it ("left arm"), and a hand is named after its
                // slot, so the first limb of a side takes the plain name and each further one a number.
                var name = _body.GetSlotFromBodyPart(limbComp);
                var slot = n == 0 ? name : $"{name} {n}";
                if (!_body.TryCreatePartSlotAndAttach(parent, slot, limb, type))
                {
                    Log.Error($"Could not attach a {type} to {ToPrettyString(uid)} for its custom body");
                    Del(limb);
                    continue;
                }

                have.Add(limb);
            }

            for (var i = 0; i < want.Count && i < have.Count; i++)
            {
                limbs.Parts[have[i]] = want[i];
                limbs.Shows[want[i]] = have[i];
            }
        }
    }

    /// <summary>Deletes a limb and what hangs from it without the losses an amputation would charge.</summary>
    private void RemoveQuietly(EntityUid part)
    {
        foreach (var (_, child) in _body.GetBodyPartChildren(part))
        {
            child.IsVital = false;
        }

        if (TryComp<BodyPartComponent>(part, out var comp))
            comp.IsVital = false;

        Del(part);
    }

    private void OnPartRemoved(Entity<BodyRigLimbsComponent> ent, ref BodyPartRemovedEvent args)
    {
        SetPresent(ent, args.Part.Owner, false);
        Revoke(ent, args.Part.Owner);
    }

    private void OnPartAdded(Entity<BodyRigLimbsComponent> ent, ref BodyPartAddedEvent args)
    {
        SetPresent(ent, args.Part.Owner, true);
        if (args.Part.Comp.Enabled)
            Grant(ent, args.Part.Owner);
    }

    /// <summary>A part switched on or off. Of the events for it, the one raised for every type and once it is done.</summary>
    private void OnPartToggled(Entity<BodyRigGrantedPartComponent> ent, ref BodyPartComponentsModifyEvent args)
    {
        if (!TryComp<BodyRigLimbsComponent>(args.Body, out var limbs))
            return;

        if (args.Add)
            Grant((args.Body, limbs), ent);
        else
            Revoke((args.Body, limbs), ent);
    }

    /// <summary>Gives a limb the abilities the custom body gave it beyond its kind's, if it has any.</summary>
    private void Grant(Entity<BodyRigLimbsComponent> ent, EntityUid part)
    {
        if (!ent.Comp.Granted.TryGetValue(part, out var grant)
            || grant.Active
            || TerminatingOrDeleted(ent)
            || !TryComp<BodyPartComponent>(part, out var partComp)
            || !partComp.Enabled
            || partComp.Body != ent.Owner)
        {
            return;
        }

        grant.Active = true;
        if ((grant.Abilities & BodyRigAbility.Holds) != 0)
        {
            // Named after the limb's slot like every hand, so it is unique and reads as where it is.
            grant.Hand = SharedBodySystem.GetPartSlotContainerId(partComp.ParentSlot?.Id ?? MetaData(part).EntityName);
            var location = grant.Side switch
            {
                BodyRigSide.Left => HandLocation.Left,
                BodyRigSide.Right => HandLocation.Right,
                _ => HandLocation.Middle,
            };

            _hands.AddHand(ent, grant.Hand, location);
        }

        if ((grant.Abilities & BodyRigAbility.Moves) != 0 && TryComp<BodyComponent>(ent, out var body))
        {
            if (!HasComp<MovementBodyPartComponent>(part))
                AddComp(part, Speed(ent.Comp));

            _body.WgAddMover((ent, body), part);
        }
    }

    /// <summary>Takes back what <see cref="Grant"/> gave a limb, keeping the record so it is given again on return.</summary>
    private void Revoke(Entity<BodyRigLimbsComponent> ent, EntityUid part)
    {
        if (!ent.Comp.Granted.TryGetValue(part, out var grant) || !grant.Active)
            return;

        grant.Active = false;
        if (TerminatingOrDeleted(ent))
            return;

        if (grant.Hand is { } hand)
        {
            _hands.RemoveHand(ent, hand);
            grant.Hand = null;
        }

        if ((grant.Abilities & BodyRigAbility.Moves) != 0 && TryComp<BodyComponent>(ent, out var body))
            _body.WgRemoveMover((ent, body), part);
    }

    /// <summary>What a limb that carries the body without being a leg moves it at.</summary>
    private static MovementBodyPartComponent Speed(BodyRigLimbsComponent limbs)
    {
        var speed = new MovementBodyPartComponent();
        if (limbs.Speed is { } own)
            (speed.WalkSpeed, speed.SprintSpeed, speed.Acceleration) = own;

        return speed;
    }

    /// <summary>The speeds of the body's first leg, if it has one.</summary>
    private (float Walk, float Sprint, float Acceleration)? LegSpeed(Entity<BodyComponent> body)
    {
        foreach (var (leg, _) in _body.GetBodyChildrenOfType(body, BodyPartType.Leg, body.Comp))
        {
            if (!TryComp<MovementBodyPartComponent>(leg, out var legSpeed))
                continue;

            return (legSpeed.WalkSpeed, legSpeed.SprintSpeed, legSpeed.Acceleration);
        }

        return null;
    }

    /// <summary>A limb of the custom body lost or put back: that part, and what hangs from it, shows or not.</summary>
    private void SetPresent(Entity<BodyRigLimbsComponent> ent, EntityUid part, bool present)
    {
        if (!ent.Comp.Parts.TryGetValue(part, out var index)
            || index >= 64
            || TerminatingOrDeleted(ent)
            || !TryComp<HumanoidAppearanceComponent>(ent, out var humanoid))
            return;

        var bit = 1UL << index;
        var mask = present ? humanoid.BodyRigPresent | bit : humanoid.BodyRigPresent & ~bit;
        if (mask == humanoid.BodyRigPresent)
            return;

        humanoid.BodyRigPresent = mask;
        Dirty(ent, humanoid);
        // A mount goes with its part, and with anything that part hangs from.
        _mounts.SetMounts(ent, ent.Comp.Mounts.Where(m => (mask & m.Chain) == m.Chain).Select(m => m.Mount).ToList());
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<BodyRigLimbsComponent, BodyRigWoundsComponent>();
        while (query.MoveNext(out var uid, out var limbs, out var wounds))
        {
            if (now < limbs.NextWoundUpdate)
                continue;

            limbs.NextWoundUpdate = now + WoundUpdate;
            var changed = false;
            for (var i = 0; i * 2 + 1 < wounds.Tiers.Count; i++)
            {
                byte brute = 0, burn = 0;
                if (limbs.Shows.TryGetValue(i, out var part) && TryComp<DamageableComponent>(part, out var damage))
                {
                    brute = Tier(damage.DamagePerGroup.GetValueOrDefault("Brute"));
                    burn = Tier(damage.DamagePerGroup.GetValueOrDefault("Burn"));
                }

                if (wounds.Tiers[i * 2] == brute && wounds.Tiers[i * 2 + 1] == burn)
                    continue;

                wounds.Tiers[i * 2] = brute;
                wounds.Tiers[i * 2 + 1] = burn;
                changed = true;
            }

            if (changed)
                Dirty(uid, wounds);
        }
    }

    private static byte Tier(FixedPoint2 amount)
    {
        byte tier = 0;
        while (tier < WoundTiers.Length && amount >= WoundTiers[tier])
        {
            tier++;
        }

        return tier;
    }
}
