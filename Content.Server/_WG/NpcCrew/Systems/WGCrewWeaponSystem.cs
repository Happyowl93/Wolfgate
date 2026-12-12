using Content.Server._WG.NpcCrew.Components;
using Content.Server._WG.Numob;

namespace Content.Server._WG.NpcCrew.Systems;

/// <summary>
/// The crew's side of numob's weapons: drawing and holstering are numob's (<see cref="MobInventorySystem.TryDraw"/>,
/// with the crew's slots as <c>MobInventoryComponent.DrawSlots</c> from CrewBody); the crewman calls it aloud. The
/// rules of engagement and cover are the Engage and Brace partials.
/// </summary>
public sealed partial class WGCrewWeaponSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<WGCrewComponent, MobWeaponDrawnEvent>(OnDrawn);
        SubscribeLocalEvent<WGCrewComponent, MobStowGunEvent>(OnStowGun);
        SubscribeLocalEvent<WGCrewComponent, MobOverwatchAttemptEvent>(OnOverwatchAttempt);
    }

    private void OnDrawn(Entity<WGCrewComponent> ent, ref MobWeaponDrawnEvent args)
    {
        EntityManager.System<WGCrewSpeechSystem>().Say(ent, "engage");
    }

    /// <summary>A dry gun he drew goes back to its slot (numob's stow), and he says so.</summary>
    private void OnStowGun(Entity<WGCrewComponent> ent, ref MobStowGunEvent args)
    {
        if (args.Execute && CompOrNull<MobInventoryComponent>(ent)?.Drawn == args.Gun)
            EntityManager.System<WGCrewSpeechSystem>().Say(ent, "empty");
    }
}
