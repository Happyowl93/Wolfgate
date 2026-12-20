using Content.Shared.Actions;
using Content.Shared.FixedPoint;
using Content.Shared.Mech.Components;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.GameStates;

namespace Content.Shared._WG.BioAugments;

/// <summary>Grow the Avatar's outer body for a short melee assault.</summary>
public sealed partial class WGChimeraMoltEvent : InstantActionEvent;

/// <summary>Replicate the active form separately from the owner's private mutation reserve.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class WGChimeraMoltComponent : Component
{
    /// <summary>Stage of the claws currently replacing the host's weapon.</summary>
    [AutoNetworkedField] public int Stage;
}

/// <summary>Use the host's own melee attack without dropping or changing held equipment.</summary>
public sealed class WGChimeraMoltSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<WGChimeraMoltComponent, GetMeleeWeaponEvent>(OnWeapon);
        SubscribeLocalEvent<WGChimeraMoltComponent, GetMeleeDamageEvent>(OnDamage);
    }

    private void OnWeapon(EntityUid uid, WGChimeraMoltComponent component, GetMeleeWeaponEvent args)
    {
        if (args.Handled || HasComp<MechPilotComponent>(uid))
            return;

        args.Weapon = uid;
        args.Handled = true;
    }

    private void OnDamage(Entity<WGChimeraMoltComponent> ent, ref GetMeleeDamageEvent args)
    {
        if (args.User != ent.Owner || args.Weapon != ent.Owner)
            return;

        var damage = args.Damage.DamageDict;
        damage["Slash"] = damage.GetValueOrDefault("Slash") + FixedPoint2.New(6 + 6 * ent.Comp.Stage);
    }
}
