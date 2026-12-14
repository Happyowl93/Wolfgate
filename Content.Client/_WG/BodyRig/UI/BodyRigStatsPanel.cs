using Content.Shared._WG.CharacterSize;
using System.Linq;
using Content.Client._WG.Stylesheets;
using Content.Shared._WG.BodyRig;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._WG.BodyRig.UI;

/// <summary>Lists what a custom body comes to in play, next to a human's: what is better in green, what is worse in red.</summary>
public sealed partial class BodyRigStatsPanel : BoxContainer
{
    [Dependency] private IEntityManager _entMan = default!;

    /// <summary>Whether only what differs from a human is listed.</summary>
    private readonly bool _differences;

    private readonly List<BodyRigStat> _stats = new();

    private BodyRigSystem? _bodies;

    /// <summary>The saved body shown, and the species that wears it.</summary>
    private (string? Hash, string Species, float Width, float Height)? _wanted;

    private (string? Hash, string Species, float Width, float Height)? _shown;

    /// <summary>What is listed, for the tests.</summary>
    public IReadOnlyList<BodyRigStat> Stats => _stats;

    public BodyRigStatsPanel(bool differences)
    {
        IoCManager.InjectDependencies(this);
        _differences = differences;
        Orientation = LayoutOrientation.Vertical;
        SeparationOverride = 2;
        HorizontalExpand = true;
    }

    protected override void EnteredTree()
    {
        base.EnteredTree();
        if (!_entMan.TrySystem(out _bodies))
            return;

        _bodies.BodyLoaded += OnBody;
        _bodies.BodyMissing += OnBody;
        Fetch();
    }

    protected override void ExitedTree()
    {
        base.ExitedTree();
        if (_bodies == null)
            return;

        _bodies.BodyLoaded -= OnBody;
        _bodies.BodyMissing -= OnBody;
        _bodies = null;
    }

    /// <summary>A pending profile body is available for the editor to check its canvas.</summary>
    public event Action? BodyReceived;

    private void OnBody(string hash)
    {
        if (_wanted?.Hash != hash)
            return;

        BodyReceived?.Invoke();
        _shown = null;
        Fetch();
    }

    /// <summary>Refresh on either a new body or a profile slider change.</summary>
    public void Show(string? hash, string species, float width, float height)
    {
        _wanted = (hash, species, width, height);
        Fetch();
    }

    private void Fetch()
    {
        if (_bodies == null || _wanted is not { } wanted || _shown == wanted)
            return;

        BodyRigData? rig = null;
        if (wanted.Hash != null && !_bodies.TryGetBody(wanted.Hash, out rig))
        {
            Clear(_bodies.IsMissing(wanted.Hash) ? "wg-body-rig-stats-missing" : "wg-body-rig-stats-loading");
            return;
        }

        _shown = wanted;
        if (rig != null)
            rig.Measurements ??= BodyRigSize.Dimensions(rig);

        Show(rig, (rig?.Measurements ?? BodyMeasurements.Standard).Scale(wanted.Width, wanted.Height,
            rig?.Canvas ?? BodyRigRules.FrameSize), wanted.Species);
    }

    /// <summary>Show the same metrics used to fit the body at spawn.</summary>
    public void Show(BodyRigData? rig, CharacterSizeMetrics metrics, string? species)
    {
        var stats = _entMan.System<BodyRigShapeSystem>().Stats(rig, metrics, species);
        if (_differences && rig != null)
            stats.RemoveAll(stat => stat.Tone == BodyRigStatTone.Same);

        if (stats.Count == 0)
        {
            Clear("wg-body-rig-stats-none");
            return;
        }

        if (stats.SequenceEqual(_stats))
            return;

        Clear(null);
        _stats.AddRange(stats);
        BodyRigStatGroup? group = null;
        foreach (var stat in stats)
        {
            if (group != stat.Group)
            {
                group = stat.Group;
                AddChild(new Label
                {
                    Text = Loc.GetString($"wg-body-rig-stats-{stat.Group.ToString().ToLowerInvariant()}"),
                    StyleClasses = { StyleWolfgate.StyleClassCreatorFieldLabel },
                });
            }

            AddChild(Row(stat));
        }
    }

    /// <summary>Takes off all that is listed, for a sentence or nothing.</summary>
    private void Clear(string? loc)
    {
        _stats.Clear();
        RemoveAllChildren();
        if (loc == null)
            return;

        var note = new RichTextLabel { HorizontalExpand = true };
        note.SetMessage(Loc.GetString(loc));
        AddChild(note);
    }

    private static Control Row(BodyRigStat stat)
    {
        var loc = $"wg-body-rig-stat-{stat.Id}";
        var name = Loc.GetString(loc, ("name", stat.Name));
        var value = new Label { Text = Loc.GetString($"{loc}-value", Arguments(stat)) };
        switch (stat.Tone)
        {
            case BodyRigStatTone.Better:
                value.AddStyleClass("Good");
                break;
            case BodyRigStatTone.Worse:
                value.AddStyleClass("Danger");
                break;
        }

        return new BoxContainer
        {
            Orientation = LayoutOrientation.Horizontal,
            SeparationOverride = 6,
            HorizontalExpand = true,
            // Controls get no tooltip otherwise.
            MouseFilter = MouseFilterMode.Pass,
            ToolTip = $"{name}: {Loc.GetString($"{loc}-tooltip", Arguments(stat))}",
            Children = { new Label { Text = name, ClipText = true, HorizontalExpand = true }, value },
        };
    }

    private static (string, object)[] Arguments(BodyRigStat stat)
    {
        return new (string, object)[]
        {
            ("number", Rounded(Math.Abs(stat.Number))),
            ("sign", stat.Number < 0 ? "minus" : "plus"),
            ("extra", Rounded(stat.Extra)),
            ("name", stat.Name),
        };
    }

    /// <summary>A number with two decimals at most. A float would get its rounding error back as Fluent widens it.</summary>
    private static double Rounded(float number)
    {
        return Math.Round((double) number, 2);
    }
}
