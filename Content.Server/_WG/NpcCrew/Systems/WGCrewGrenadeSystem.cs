using Content.Server._WG.NpcCrew.Components;
using Content.Server._WG.Numob;

namespace Content.Server._WG.NpcCrew.Systems;

/// <summary>
/// The crew's guard on numob's grenades (<see cref="MobGrenadeSystem"/>): only a provoked crewman with lethal orders
/// throws, and the blast spares everyone who is not his enemy. Whether his skill throws, his cook time, the weapon he
/// must carry and the crewmates already down who hold no throw back are his traits' (<see cref="MobGrenadeComponent"/>).
/// </summary>
public sealed class WGCrewGrenadeSystem : EntitySystem
{
    [Dependency] private WGCrewWeaponSystem _weapons = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<WGCrewComponent, MobGrenadeAttemptEvent>(OnAttempt);
        SubscribeLocalEvent<WGCrewComponent, MobGrenadeSpareEvent>(OnSpare);
    }

    private void OnAttempt(Entity<WGCrewComponent> ent, ref MobGrenadeAttemptEvent args)
    {
        if (HasComp<WGCrewNonLethalComponent>(ent) || !_weapons.Provoked(ent))
            args.Cancelled = true;
    }

    private void OnSpare(Entity<WGCrewComponent> ent, ref MobGrenadeSpareEvent args)
    {
        args.Handled = true;
        args.Spare = !_weapons.IsEnemy(ent, args.Other);
    }
}
