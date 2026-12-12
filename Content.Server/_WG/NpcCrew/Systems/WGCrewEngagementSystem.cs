using Content.Server._WG.NpcCrew.Components;
using Content.Server._WG.Numob;
using Content.Shared._WG.NpcCrew;

namespace Content.Server._WG.NpcCrew.Systems;

/// <summary>
/// The crew's answers to numob's engagement questions: whether a crewman may start a fight
/// (<see cref="MobMayFightEvent"/>) and whether his ship lets an attacker off (<see cref="MobForgiveAttackerEvent"/>).
/// </summary>
public sealed class WGCrewEngagementSystem : EntitySystem
{
    [Dependency] private WGCrewSecuritySystem _security = default!;
    [Dependency] private WGCrewSystem _crew = default!;
    [Dependency] private WGCrewWeaponSystem _weapons = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MobMayFightEvent>(OnMayFight);
        SubscribeLocalEvent<MobForgiveAttackerEvent>(OnForgive);
    }

    /// <summary>Never-crew never fight; the rest only at a live threat that security flagged or that provoked him.</summary>
    private void OnMayFight(ref MobMayFightEvent ev)
    {
        if (!TryComp<WGCrewComponent>(ev.Mob, out var crew))
            return;

        ev.Allowed = crew.Engagement != WGCrewEngagement.Never
                     && _weapons.HasLiveThreat(ev.Mob)
                     && (_security.HasThreat(ev.Mob) || _weapons.Provoked(ev.Mob));
    }

    private void OnForgive(ref MobForgiveAttackerEvent ev)
    {
        if (!ev.Forgiven && HasComp<WGCrewComponent>(ev.Mob) && _crew.Forgives(ev.Mob, ev.Attacker))
            ev.Forgiven = true;
    }
}
