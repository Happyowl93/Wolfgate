using Content.Server._WG.NpcCrew.Components;
using Content.Server._WG.Numob;
using Content.Server.NPC.HTN;
using Content.Shared._WG.Wolfmed.Consciousness;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Player;

namespace Content.Server._WG.NpcCrew.Systems;

/// <summary>
/// The crew's rules for numob's grenades (<see cref="MobGrenadeSystem"/>): only a crewman whose skill throws and who
/// is provoked, at the hostile he is after or braced for once it has been out of his sight a while, cooked for his
/// skill, one throw per crew on its ship at a time, sparing everyone who is not his enemy but a crewmate already down.
/// </summary>
public sealed class WGCrewGrenadeSystem : EntitySystem
{
    [Dependency] private MobStateSystem _mobs = default!;
    [Dependency] private SharedTransformSystem _xform = default!;
    [Dependency] private WGCrewWeaponSystem _weapons = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<WGCrewComponent, MobGrenadeAttemptEvent>(OnAttempt);
        SubscribeLocalEvent<WGCrewComponent, MobGrenadeTargetsEvent>(OnTargets);
        SubscribeLocalEvent<WGCrewComponent, MobGrenadeSpareEvent>(OnSpare);
    }

    private void OnAttempt(Entity<WGCrewComponent> ent, ref MobGrenadeAttemptEvent args)
    {
        var skill = WGCrewSkills.Of(ent.Comp);
        if (!skill.Throws || HasComp<WGCrewNonLethalComponent>(ent) || !HasComp<WGCrewWeaponComponent>(ent)
            || !_weapons.Provoked(ent))
        {
            args.Cancelled = true;
            return;
        }

        args.CookTime = skill.CookTime;
        args.Group = ent.Comp.Group;
    }

    /// <summary>The hostile he is after, or the one he is braced for, if his rules say to fight it and it has hidden long enough.</summary>
    private void OnTargets(Entity<WGCrewComponent> ent, ref MobGrenadeTargetsEvent args)
    {
        args.Handled = true;
        if (!TryComp<WGCrewWeaponComponent>(ent, out var weapon))
            return;

        var hunted = args.Preferred ?? _weapons.Focus((ent, weapon), CompOrNull<HTNComponent>(ent));
        foreach (var candidate in new[] { hunted, _weapons.BraceTarget(ent) })
        {
            if (candidate is not { } hostile || TerminatingOrDeleted(hostile)
                || _weapons.Assess(ent, hostile) == WGCrewEngage.No
                || _weapons.CanSee(ent, hostile, ignoreStealth: true)
                || _weapons.UnseenFor((ent, weapon), hostile) < TimeSpan.FromSeconds(args.Rules.MinUnseen))
                continue;

            args.Targets.Add(new MobGrenadeTarget(hostile, _xform.GetMapCoordinates(hostile)));
        }
    }

    private void OnSpare(Entity<WGCrewComponent> ent, ref MobGrenadeSpareEvent args)
    {
        args.Handled = true;
        args.Spare = !_weapons.IsEnemy(ent, args.Other) && !Fallen(args.Other);
    }

    /// <summary>
    /// Whether a mob is a crewman already down. He holds no throw back, or a boarder standing over the fallen would be
    /// safe from every grenade. A player's body is always spared.
    /// </summary>
    private bool Fallen(EntityUid mob)
    {
        if (!HasComp<WGCrewComponent>(mob) || HasComp<ActorComponent>(mob))
            return false;

        return !_mobs.IsAlive(mob)
               || CompOrNull<WolfmedConsciousnessComponent>(mob)?.State is WolfmedConsciousness.Downed or WolfmedConsciousness.Unconscious;
    }
}
