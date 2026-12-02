using Content.Client.Weapons.Melee;
using Content.Shared._WG.MeleeCombat;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Components;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Client._WG.MeleeCombat;

/// <summary>
/// Turns the heavy attack key into a windup for a fighter, then swings the heavy blow at the cursor when the windup
/// ends. Also draws the melee telegraphs.
/// </summary>
public sealed class WGMeleeWindupInputSystem : EntitySystem
{
    [Dependency] private IEyeManager _eye = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IInputManager _input = default!;
    [Dependency] private IOverlayManager _overlays = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private MeleeWeaponSystem _melee = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private WGMeleeCombatSystem _combat = default!;

    /// <summary>Seconds between windup requests, so a refused one doesn't repeat every frame.</summary>
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(0.3);

    private TimeSpan _nextRequest;

    /// <summary>The windup the heavy blow was already sent for.</summary>
    private TimeSpan _releasedWindup;

    public override void Initialize()
    {
        base.Initialize();
        _overlays.AddOverlay(new WGMeleeOverlay(EntityManager, _timing, _transform, _combat));
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlays.RemoveOverlay<WGMeleeOverlay>();
    }

    /// <summary>
    /// Called by the melee system when the heavy key is down. Returns true when the windup takes the key, so no
    /// instant heavy blow is sent.
    /// </summary>
    public bool HandleHeavyInput(EntityUid user, EntityUid weapon, MeleeWeaponComponent melee)
    {
        if (user != _player.LocalEntity || !TryComp<WGMeleeCombatantComponent>(user, out var combatant) ||
            HasComp<AltFireMeleeComponent>(weapon))
            return false;

        if (combatant.WindupWeapon != null)
            return true;

        var now = _timing.CurTime;
        if (now < _nextRequest)
            return true;

        _nextRequest = now + RetryDelay;
        RaisePredictiveEvent(new WGHeavyWindupStartEvent(GetNetEntity(weapon)));
        return true;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (!_timing.IsFirstTimePredicted || _player.LocalEntity is not { } user ||
            !TryComp<WGMeleeCombatantComponent>(user, out var combatant) ||
            combatant.WindupWeapon is not { } windup ||
            _timing.CurTime < combatant.WindupEnd ||
            combatant.WindupStart == _releasedWindup)
            return;

        if (!_melee.TryGetWeapon(user, out var weapon, out var melee, out var attacker) || weapon != windup ||
            attacker != user || melee.NextAttack > _timing.CurTime)
            return;

        var mouse = _eye.PixelToMap(_input.MouseScreenPosition);
        if (mouse.MapId == MapId.Nullspace)
            return;

        var coordinates = _map.TryFindGridAt(mouse, out var grid, out _)
            ? _transform.ToCoordinates(grid, mouse)
            : _transform.ToCoordinates(_map.GetMap(mouse.MapId), mouse);

        _releasedWindup = combatant.WindupStart;
        _melee.ClientHeavyAttack(user, coordinates, weapon, melee);
    }
}
