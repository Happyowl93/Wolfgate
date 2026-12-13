using Content.Shared._Shitmed.Cybernetics;
using Content.Shared._WG.Augments;
using Content.Shared._WG.BioAugments;
using Content.Shared.Body.Organ;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Robust.Shared.Containers;
using Content.Shared.Preferences;
using Robust.Shared.Network;
using Content.Server._WG.BioAugments;

namespace Content.Server._WG.Augments;

public sealed partial class WGAugmentSystem
{
    private WGBioAugmentSystem Bio => EntityManager.System<WGBioAugmentSystem>();

    private void InitializeBioGrafts()
    {
        SubscribeLocalEvent<BodyPartComponent, ContainerIsInsertingAttemptEvent>(OnBioGraft);
        SubscribeLocalEvent<WGBioHostComponent, ContainerIsInsertingAttemptEvent>(OnBioRoot);
    }

    private void OnBioRoot(Entity<WGBioHostComponent> ent, ref ContainerIsInsertingAttemptEvent args)
    {
        if (args.Container.ID == SharedBodySystem.BodyRootContainerId && HasHardware(args.EntityUid))
            args.Cancel();
    }

    private void OnBioGraft(Entity<BodyPartComponent> parent, ref ContainerIsInsertingAttemptEvent args)
    {
        if (parent.Comp.Body is not { } body || !HasComp<WGBioHostComponent>(body))
            return;

        var slot = args.Container.ID;
        if ((slot.StartsWith(SharedBodySystem.PartSlotContainerIdPrefix, StringComparison.Ordinal)
             || slot.StartsWith(SharedBodySystem.OrganSlotContainerIdPrefix, StringComparison.Ordinal))
            && HasHardware(args.EntityUid))
            args.Cancel();
    }

    /// <summary>Check the entire graft, including upgraded organic organs inside a donor limb.</summary>
    private bool HasHardware(EntityUid graft)
    {
        if (!TryComp<BodyPartComponent>(graft, out var part))
            return HasComp<OrganComponent>(graft) && IsHardware(graft);

        foreach (var (child, component) in _body.GetBodyPartChildren(graft, part))
        {
            if (IsHardware(child))
                return true;
            foreach (var (organ, _) in _body.GetPartOrgans(child, component))
            {
                if (IsHardware(organ))
                    return true;
            }
        }
        return false;
    }

    private bool IsHardware(EntityUid uid)
    {
        if (HasComp<CyberneticsComponent>(uid))
            return true;

        var id = Prototype(uid);
        foreach (var augment in _proto.EnumeratePrototypes<WGAugmentPrototype>())
        {
            if (id != null && (augment.Part?.Id == id || augment.Organ?.Id == id))
                return true;
            if (augment.Kind == WGAugmentKind.Upgrade && Surgeon(augment) is { } surgeon
                && (surgeon.TargetOrgan != null
                    ? CompOrNull<OrganComponent>(uid)?.SlotId == surgeon.TargetOrgan
                    : CompOrNull<BodyPartComponent>(uid)?.PartType == surgeon.TargetBodyPart)
                && _autoSurgeon.WgHasUpgrade(uid, surgeon))
                return true;
        }
        return false;
    }

    /// <summary>Credit only whole doses that fit in the original character slot. A full bank accepts zero.</summary>
    internal bool TryDepositGoo(EntityUid body, int offered, out int accepted, out int total)
    {
        accepted = total = 0;
        if (offered <= 0 || !_players.TryGetSessionByEntity(body, out var session)
            || !_played.TryGetValue(session.UserId, out var played) || played.Body != body
            || !_preferences.TryGetCachedPreferences(session.UserId, out var prefs)
            || prefs.Characters.GetValueOrDefault(played.Slot) is not HumanoidCharacterProfile profile)
            return false;

        accepted = Math.Min(offered, WGBioReserve.MaxDoses - profile.BankedGoo);
        total = profile.BankedGoo + accepted;
        if (accepted > 0)
            _ = Save(session, played.Slot, profile.WithBioAugments(profile.BioAugments, total));
        return true;
    }

    /// <summary>Reject mixed orders before any hardware can be sold, installed or paid for.</summary>
    internal bool TrySettleBio(NetUserId user, int slot, ref HumanoidCharacterProfile sent,
        HumanoidCharacterProfile? stored)
    {
        var state = stored?.BioAugments ?? "";
        var bank = stored?.BankedGoo ?? 0;
        var pending = sent.BioOrder.Count > 0 || sent.BioRefill != 0;
        if (state.Length == 0 && !pending)
        {
            sent = sent.WithBioAugments("", bank);
            return true;
        }

        if (stored == null || sent.BioAugments != state || sent.BankedGoo != bank
            || WGBioOrder.HasCyberware(sent, _proto) || stored.AugmentUnlocks.Count > 0
            || pending && (_played.GetValueOrDefault(user)?.Slot == slot || _asleep.GetValueOrDefault(user)?.Slot == slot))
            return false;

        var order = WGBioOrder.Quote(sent, _proto);
        if (order == null || order.Doses > bank || order.Credits > sent.BankBalance)
            return false;

        sent = sent.WithBioAugments(order.Reserve.Pack(), bank - order.Doses)
            .WithBankBalance(sent.BankBalance - order.Credits);
        return true;
    }
}
