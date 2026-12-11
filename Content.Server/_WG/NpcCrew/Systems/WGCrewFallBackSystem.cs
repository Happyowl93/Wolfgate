using System.Threading;
using System.Threading.Tasks;
using Content.Server._WG.NpcCrew.Components;
using Content.Server._WG.Numob;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Shared.Damage;
using Content.Shared.FixedPoint;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._WG.NpcCrew.Systems;

/// <summary>
/// Falling back: a wounded crewman whose skill allows it breaks contact at most once a minute, ducks to cover picked
/// by numob's cover search (<see cref="MobTacticsSystem.PickFallBackPoint"/>) and patches himself up with the
/// self-care items, then rejoins the fight. When and how long are the crew's; where is numob's.
/// </summary>
public sealed class WGCrewFallBackSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private MobStateSystem _mobs = default!;
    [Dependency] private RotateToFaceSystem _rotate = default!;
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private SharedTransformSystem _xform = default!;
    [Dependency] private MobCoverSystem _cover = default!;
    [Dependency] private MobTacticsSystem _tactics = default!;
    [Dependency] private WGCrewMedicSystem _medic = default!;
    [Dependency] private WGCrewSpeechSystem _speech = default!;
    [Dependency] private WGCrewWeaponSystem _weapons = default!;

    /// <summary>Total damage past which a crewman falls back, and under which he stops patching.</summary>
    public const float WoundedDamage = 50f;

    /// <summary>The least time between one fall back and the next.</summary>
    private static readonly TimeSpan FallBackGap = TimeSpan.FromSeconds(60);

    /// <summary>How long a crewman who found no cover waits before looking again.</summary>
    private static readonly TimeSpan RetryGap = TimeSpan.FromSeconds(5);

    /// <summary>The longest he patches before rejoining.</summary>
    private static readonly TimeSpan PatchLimit = TimeSpan.FromSeconds(8);

    /// <summary>The time between two treatments.</summary>
    private static readonly TimeSpan PatchGap = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Where the crewman falls back to, if he should now: a tile hidden from the hostile and the other guns he knows
    /// of, by numob's cover search, or where he stands when he already is. Finding none holds off the next look for a
    /// few seconds.
    /// </summary>
    public async Task<EntityCoordinates?> FindCover(EntityUid uid, NPCBlackboard blackboard, CancellationToken cancelToken)
    {
        if (!MayFallBack(uid, out var weapon, out var hostile))
            return null;

        if (await _tactics.PickFallBackPoint(uid, hostile, blackboard, cancelToken) is { } pick)
            return pick.Target;

        if (!cancelToken.IsCancellationRequested)
            weapon.NextFallBack = _timing.CurTime + RetryGap;

        return null;
    }

    /// <summary>Whether the crewman falls back now, and from whom: wounded, his skill allows it and it is time.</summary>
    private bool MayFallBack(EntityUid uid, out WGCrewWeaponComponent weapon, out EntityUid hostile)
    {
        weapon = default!;
        hostile = default;
        if (!TryComp<WGCrewComponent>(uid, out var crew) || !WGCrewSkills.Of(crew).FallsBack
            || !TryComp(uid, out WGCrewWeaponComponent? found) || _timing.CurTime < found.NextFallBack
            || HasComp<ActorComponent>(uid) || _weapons.IsStationCrew(uid) || !_mobs.IsAlive(uid) || !Wounded(uid)
            || Hostile(uid, found) is not { } target
            || Transform(uid).GridUid is not { } grid || Transform(target).GridUid != grid)
            return false;

        weapon = found;
        hostile = target;
        return true;
    }

    /// <summary>Whether he is hurt past <see cref="WoundedDamage"/>.</summary>
    public bool Wounded(EntityUid uid)
    {
        return CompOrNull<DamageableComponent>(uid)?.TotalDamage > FixedPoint2.New(WoundedDamage);
    }

    /// <summary>The hostile he is breaking contact with: the one he is after or braced for, else any he would fight.</summary>
    private EntityUid? Hostile(EntityUid uid, WGCrewWeaponComponent weapon)
    {
        return _weapons.Focus((uid, weapon), CompOrNull<HTNComponent>(uid)) ?? _weapons.BraceTarget(uid)
            ?? _weapons.PickTarget(uid);
    }

    /// <summary>Starts a fall back: no other for a minute, the cover claimed against other mobs, and a call to his crew.</summary>
    public void Begin(EntityUid uid, EntityCoordinates cover)
    {
        if (!TryComp<WGCrewWeaponComponent>(uid, out var weapon))
            return;

        weapon.NextFallBack = _timing.CurTime + FallBackGap;
        weapon.PatchUntil = TimeSpan.Zero;
        if (TryComp<MobCoverComponent>(uid, out var mobCover)
            && _xform.GetGrid(cover) is { } grid
            && TryComp<MapGridComponent>(grid, out var gridComp))
            _cover.Claim(grid, _maps.LocalToTile(grid, gridComp, cover), uid, mobCover.ClaimTime);

        _speech.Say(uid, "fallback");
    }

    /// <summary>
    /// Patches the crewman up in cover, one treatment every <see cref="PatchGap"/>. False once he is under the
    /// threshold, has patched for <see cref="PatchLimit"/>, has nothing left to treat, or a hostile is in his sights.
    /// </summary>
    public bool Patch(EntityUid uid)
    {
        if (!TryComp<WGCrewWeaponComponent>(uid, out var weapon) || !_mobs.IsAlive(uid) || !Wounded(uid))
            return false;

        var now = _timing.CurTime;
        if (weapon.PatchUntil == TimeSpan.Zero)
        {
            weapon.PatchUntil = now + PatchLimit;
            weapon.NextPatch = now;
        }

        if (now >= weapon.PatchUntil)
            return false;

        if (_weapons.PickVisibleTarget(uid) != null)
            return false;

        if (now >= weapon.NextPatch)
        {
            weapon.NextPatch = now + PatchGap;
            if (!_medic.TreatSelf(uid))
                return false;
        }

        if (Hostile(uid, weapon) is { } hostile && !TerminatingOrDeleted(hostile))
            _rotate.TryFaceCoordinates(uid, _xform.GetWorldPosition(hostile));
        return true;
    }

    /// <summary>Ends a patch, so the next fall back starts its own.</summary>
    public void EndPatch(EntityUid uid)
    {
        if (TryComp<WGCrewWeaponComponent>(uid, out var weapon))
            weapon.PatchUntil = TimeSpan.Zero;
    }
}
