using Content.Shared._WG.Audio;
using Content.Shared._WG.CharacterSize;
using Content.Shared.Damage.Systems;
using Content.Shared.Humanoid;
using Content.Shared.Sound.Components;
using Content.Shared.Standing;
using Content.Shared.Throwing;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Timing;

namespace Content.Server._WG.CharacterSize;

public sealed partial class CharacterSizeSystem
{
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedCharacterSizeSystem _sizes = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private StaminaSystem _stamina = default!;

    private readonly WGSoundBudget _bumps = new(1, TimeSpan.FromSeconds(2));
    private readonly WGSoundBudget _landings = new(8, TimeSpan.FromSeconds(1));

    private void InitializeLandings()
    {
        SubscribeLocalEvent<HumanoidAppearanceComponent, LandEvent>(OnLand);
        SubscribeLocalEvent<HumanoidAppearanceComponent, WGHeadBumpEvent>(OnHeadBump);
    }

    /// <summary>A doorway can span many movement ticks. Charge the runner once during the crossing.</summary>
    private void OnHeadBump(Entity<HumanoidAppearanceComponent> ent, ref WGHeadBumpEvent args)
    {
        if (!_bumps.Allow(ent, _timing.CurTime))
            return;

        _stamina.TryTakeStamina(ent, 3f);
        _audio.PlayPvs(new SoundPathSpecifier("/Audio/_NF/Effects/bonk.ogg"), ent, AudioParams.Default.WithVolume(-7f));
        _popup.PopupEntity(Loc.GetString("wg-size-bump"), ent, ent);
    }

    /// <summary>Upright landings have no knockdown sound. Respect silent landings and existing emitters.</summary>
    private void OnLand(Entity<HumanoidAppearanceComponent> ent, ref LandEvent args)
    {
        if (!args.PlaySound || !_sizes.MovementEnabled || HasComp<EmitSoundOnLandComponent>(ent)
            || !TryComp<StandingStateComponent>(ent, out var stance) || _standing.IsDown(ent)
            || Transform(ent).GridUid is not { } grid || !_landings.Allow(grid, _timing.CurTime))
            return;

        var sound = stance.DownSound;
        _audio.PlayPvs(sound, ent, _sizes.Footstep(ent, sound.Params.WithVolume(-7f)));
    }
}
