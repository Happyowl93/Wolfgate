using System.Linq;
using System.Numerics;
using Content.Client._WG.BioAugments;
using Content.Shared._WG.BioAugments;
using Content.Shared.Preferences;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._WG.Augments.UI;

public sealed partial class WGAugmentEditor
{
    /// <summary>Apply a pending order to the editor copy. Confirmation goes through normal profile saving.</summary>
    public event Action<Dictionary<string, int>, int>? OnBioChanged;

    private int? _bioSlot;
    private EntityUid? _bioBody;
    private string? _liveState;
    /// <summary>Whether this slot belongs to a deployed character.</summary>
    public bool BioLocked { get; private set; }

    /// <summary>Associate the editor with the slot being viewed, independent of the current ghost or body.</summary>
    public void SetBioSlot(int? slot)
    {
        _bioSlot = slot;
        ReadDeployment();
    }

    private void ReadDeployment()
    {
        var deployment = _entities.System<WGBioOverlaySystem>().Deployment;
        BioLocked = _bioSlot != null && _bioSlot == deployment.Slot;
        _bioBody = BioLocked && deployment.Body is { } body ? _entities.GetEntity(body) : null;
        _liveState = _entities.TryGetComponent<WGBioStatusComponent>(_bioBody, out var status) ? status.State : null;
    }

    private bool _biological;
    private readonly Button _cyberButton = new() { HorizontalExpand = true, ToggleMode = true };
    private readonly Button _bioButton = new() { HorizontalExpand = true, ToggleMode = true };

    /// <summary>Refresh the view when a deployment or its live reserve changes.</summary>
    public void UpdateLiveBio()
    {
        var locked = BioLocked;
        var previous = _liveState;
        ReadDeployment();
        if (_profile == null || locked == BioLocked && previous == _liveState)
            return;

        RebuildLoadout();
        if (locked != BioLocked || _biological)
            RebuildPart();
    }

    private WGBioOrder? BioQuote(HumanoidCharacterProfile profile) =>
        WGBioOrder.Quote(profile, _proto);

    private Control BioFilter()
    {
        _cyberButton.Text = Loc.GetString("wg-augments-cyberware");
        _bioButton.Text = Loc.GetString("wg-bio-tab");
        _cyberButton.OnPressed += _ => ShowBio(false);
        _bioButton.OnPressed += _ => ShowBio(true);
        return new BoxContainer { Orientation = LayoutOrientation.Horizontal, Children = { _cyberButton, _bioButton } };
    }

    private void ShowBio(bool enabled)
    {
        _biological = enabled;
        _partScroll.SetScrollValue(Vector2.Zero);
        RebuildPart();
    }

    private static Button BioButton(string text, Action action, bool disabled = false)
    {
        var button = new Button { Text = text, Disabled = disabled, HorizontalExpand = true };
        button.OnPressed += _ => action();
        return button;
    }

    /// <summary>Preview the next spawn and itemize all banked doses spent on this save.</summary>
    private bool BioLoadout(HumanoidCharacterProfile profile, WGBioOrder? quote)
    {
        if (quote == null)
        {
            _loadout.AddChild(_theme.Wrapped(Loc.GetString("wg-bio-unavailable"), _theme.Bad));
            _loadout.AddChild(BioButton(Loc.GetString("wg-bio-cancel"), () => OnBioChanged?.Invoke(new(), 0)));
            return true;
        }

        var live = _entities.TryGetComponent<WGBioStatusComponent>(_bioBody, out var current) ? current : null;
        var state = live == null ? quote.Reserve : WGBioReserve.Read(live.State, _proto);
        var pending = profile.BioOrder.Count != 0 || profile.BioRefill > 0;
        if (!pending && profile.BankedGoo == 0 && state.Stages.Count == 0)
            return false;

        var left = profile.BankedGoo - quote.Doses;
        _loadout.AddChild(_theme.Section(Loc.GetString("wg-bio-tab")));
        _loadout.AddChild(_theme.Wrapped(Loc.GetString("wg-bio-bank", ("bank", profile.BankedGoo),
            ("cap", WGBioReserve.MaxDoses), ("cost", quote.Doses), ("left", left)), left < 0 ? _theme.Bad : _theme.Muted));
        if (quote.Doses > WGBioReserve.MaxDoses)
            _loadout.AddChild(_theme.Wrapped(Loc.GetString("wg-bio-over-cap", ("cap", WGBioReserve.MaxDoses)), _theme.Bad));
        else if (left < 0)
            _loadout.AddChild(_theme.Wrapped(Loc.GetString("wg-bio-short", ("missing", -left)), _theme.Bad));
        if (state.Stages.Count > 0)
        {
            _loadout.AddChild(new ProgressBar { MinValue = 0, MaxValue = WGBioReserve.Capacity, Value = state.Fuel, MinHeight = 8 });
            _loadout.AddChild(_theme.Wrapped(state.Status(_proto, live?.Rate), state.Fuel < WGBioReserve.Capacity / 5 ? _theme.Price : _theme.Good));
        }
        if (BioLocked)
            _loadout.AddChild(_theme.Wrapped(Loc.GetString("wg-bio-live"), _theme.Muted));
        else if (state.Stages.Count > 0)
        {
            var amount = Math.Min(left, (WGBioReserve.Capacity - state.Fuel + WGBioReserve.Units - 1) / WGBioReserve.Units);
            var refill = new BoxContainer { Orientation = LayoutOrientation.Horizontal };
            void Add(int doses) => OnBioChanged?.Invoke(profile.BioOrder, profile.BioRefill + doses);
            refill.AddChild(BioButton(Loc.GetString("wg-bio-add-one"), () => Add(1), amount < 1));
            refill.AddChild(BioButton(Loc.GetString("wg-bio-add-ten"), () => Add(10), amount < 10));
            refill.AddChild(BioButton(Loc.GetString("wg-bio-refill", ("amount", Math.Max(0, amount))), () => Add(amount), amount <= 0));
            _loadout.AddChild(refill);
            if (profile.BioRefill > 0)
                _loadout.AddChild(BioButton(Loc.GetString("wg-bio-undo-fill", ("amount", profile.BioRefill)), () => Add(-profile.BioRefill)));
        }

        foreach (var (id, stage) in state.Stages)
        {
            var mutation = _proto.Index<WGBioAugmentPrototype>(id);
            var row = new WGAugmentRowButton(_theme.Row, _theme.RowHover, _theme.RowHover, _theme.Row);
            row.AddChild(LoadoutEntry(_icons.Of(mutation.Icon), false, Loc.GetString(mutation.Name),
                Loc.GetString("wg-bio-dna"), Loc.GetString("wg-bio-stage", ("level", stage),
                    ("rate", mutation.Upkeep[stage - 1])), _theme.Good));
            row.OnPressed += _ => ShowBio(true);
            _loadout.AddChild(row);
        }
        if (pending)
            _loadout.AddChild(BioButton(Loc.GetString("wg-bio-cancel"), () => OnBioChanged?.Invoke(new(), 0)));
        return true;
    }

    /// <summary>All mutations are available together, independent of the body preview.</summary>
    private void AddBiological(HumanoidCharacterProfile profile)
    {
        var saved = WGBioReserve.Read(profile.BioAugments, _proto);
        var state = _liveState != null ? WGBioReserve.Read(_liveState, _proto) : BioQuote(profile)?.Reserve ?? saved;
        var reason = !WGBioOrder.Organic(profile, _proto) ? "wg-bio-needs-organic"
            : WGBioOrder.HasCyberware(profile, _proto) ? "wg-bio-remove-hardware" : null;
        _part.AddChild(_theme.Wrapped(Loc.GetString(reason ?? (!BioLocked ? "wg-bio-help" : "wg-bio-live")),
            reason == null ? _theme.Muted : _theme.Bad));
        foreach (var mutation in _proto.EnumeratePrototypes<WGBioAugmentPrototype>().OrderBy(m => m.ID))
        {
            var id = mutation.ID;
            var stage = state.Stages.GetValueOrDefault(id);
            var original = saved.Stages.GetValueOrDefault(id);
            HumanoidCharacterProfile Change(int target)
            {
                var order = new Dictionary<string, int>(profile.BioOrder);
                if (target == original)
                    order.Remove(id);
                else
                    order[id] = target;
                var draft = profile.WithBioOrder(order, 0);
                if (BioQuote(draft) is { } next && next.Reserve.Stages.Count > 0)
                    draft.BioRefill = Math.Min(profile.BioRefill, Math.Max(0, profile.BankedGoo - next.Doses));
                return draft;
            }
            void Select(int target)
            {
                var draft = Change(target);
                OnBioChanged?.Invoke(draft.BioOrder, draft.BioRefill);
            }

            var removing = stage == 0 && original > 0;
            var next = stage < 3 && !removing ? BioQuote(Change(stage + 1)) : null;
            var cost = stage == 0 ? Loc.GetString("wg-bio-install", ("fee", mutation.Fee),
                ("goo", mutation.Costs[0]), ("rate", mutation.Upkeep[0]))
                : stage < 3 ? Loc.GetString("wg-bio-upgrade", ("goo", mutation.Costs[stage]), ("rate", mutation.Upkeep[stage]))
                : Loc.GetString("wg-bio-max");
            var action = removing ? Loc.GetString("wg-bio-removing") : cost;
            var info = new WGAugmentCardInfo(_icons.Of(mutation.Icon), Loc.GetString(mutation.Name),
                Loc.GetString(mutation.Description), action, string.Empty, _theme.Good);
            _part.AddChild(WGAugmentCard.Create(_theme, info, stage > 0, next == null || BioLocked, () => Select(stage + 1)));
            if (BioLocked)
                continue;
            if (stage != original)
                _part.AddChild(BioButton(Loc.GetString("wg-bio-undo"), () => Select(original)));
            else if (stage > 0)
                _part.AddChild(BioButton(Loc.GetString("wg-bio-remove"), () => Select(0)));
        }
    }
}
