using System.Globalization;
using System.Linq;
using System.Numerics;
using Content.Client._WG.Contracts;
using Content.Client._WG.PdaUi;
using Content.Client.UserInterface.Fragments;
using Content.Shared._WG.VgContracts;
using Content.Shared.CartridgeLoader;
using Content.Shared.GameTicking;
using Robust.Client.GameObjects;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Client._WG.VgContracts;

/// <summary>The Viper Group's contract app on the PDA. Its book comes through <see cref="WGVgContractsBookSystem"/>.</summary>
public sealed partial class VgContractsUi : UIFragment
{
    private VgContractsFragment? _fragment;
    private BoundUserInterface? _owner;

    public override Control GetUIFragmentRoot()
    {
        return _fragment!;
    }

    /// <summary>Reuses the fragment when the PDA calls this again for the same window.</summary>
    public override void Setup(BoundUserInterface userInterface, EntityUid? fragmentOwner)
    {
        if (_fragment != null && _owner == userInterface && !_fragment.Disposed)
            return;

        _owner = userInterface;
        _fragment = new VgContractsFragment();
        _fragment.OnSend += message => userInterface.SendMessage(new CartridgeUiMessage(message));
    }

    /// <summary>The screen state is empty. The book travels to the player's own connection.</summary>
    public override void UpdateState(BoundUserInterfaceState state)
    {
    }
}

/// <summary>Keeps the contract book the server last sent this player. The PDA app draws from it.</summary>
public sealed partial class WGVgContractsBookSystem : EntitySystem
{
    /// <summary>The player's book, or null before the first one arrives.</summary>
    public WGVgContractsBook? Book { get; private set; }

    /// <summary>Raised when a new book arrives or the old one is dropped.</summary>
    public event Action? Updated;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<WGVgContractsBookEvent>(OnBook);
        SubscribeNetworkEvent<RoundRestartCleanupEvent>(OnRoundRestart);
    }

    private void OnBook(WGVgContractsBookEvent ev)
    {
        Book = ev.Book;
        Updated?.Invoke();
    }

    private void OnRoundRestart(RoundRestartCleanupEvent ev)
    {
        Book = null;
        Updated?.Invoke();
    }
}

/// <summary>
/// The app's screen: the company band, the tabs, and one of three pages under them. A client has their own
/// contracts and the form. A Viper has the board and the betrayers as well.
/// </summary>
public sealed partial class VgContractsFragment : BoxContainer
{
    [Dependency] private IEntityManager _entities = default!;
    [Dependency] private IGameTiming _timing = default!;

    private static readonly SpriteSpecifier Logo =
        new SpriteSpecifier.Rsi(new ResPath("/Textures/_Mono/Companies/viper_group.rsi"), "thevipergroup");

    /// <summary>A button press or a filled form, for the PDA to send to the cartridge.</summary>
    public event Action<CartridgeMessageEvent>? OnSend;

    private enum Tab : byte
    {
        Board,
        Betrayers,
        Mine,
        New,
    }

    private readonly WGVgContractsBookSystem _books;
    private readonly Label _bandSub;
    private readonly BoxContainer _tabBar;
    private readonly Dictionary<Tab, VgButton> _tabs = new();
    private readonly ScrollContainer _listScroll;
    private readonly BoxContainer _list;

    /// <summary>What the clock rewrites each second: countdowns, and the buttons they open.</summary>
    private readonly List<Action> _tickers = new();

    private WGVgContractsBook? _book;
    private Tab _tab = Tab.Mine;

    /// <summary>The first book has chosen the starting tab and page.</summary>
    private bool _placed;

    /// <summary>The contract whose page is shown, 0 for none.</summary>
    private int _open;

    /// <summary>The step that has been pressed once and acts on the second press.</summary>
    private string? _confirm;
    private TimeSpan _nextTick;

    public VgContractsFragment()
    {
        IoCManager.InjectDependencies(this);
        _books = _entities.System<WGVgContractsBookSystem>();
        Orientation = LayoutOrientation.Vertical;
        HorizontalExpand = true;
        VerticalExpand = true;

        _bandSub = VgStyle.Text(string.Empty, VgStyle.Italic(10), VgStyle.ViperSoft, true);
        AddChild(Band());

        var body = VgStyle.Column();
        body.VerticalExpand = true;
        body.Margin = new Thickness(8, 6, 8, 6);
        AddChild(body);

        _tabBar = VgStyle.Row();
        foreach (var tab in Enum.GetValues<Tab>())
        {
            var button = new VgButton(string.Empty) { HorizontalExpand = true };
            button.OnPressed += _ => SetTab(tab);
            _tabs[tab] = button;
            _tabBar.AddChild(button);
        }

        body.AddChild(_tabBar);

        _list = VgStyle.Column();
        _listScroll = new ScrollContainer { VerticalExpand = true, HorizontalExpand = true, HScrollEnabled = false };
        _listScroll.AddChild(_list);
        body.AddChild(_listScroll);

        body.AddChild(BuildForm());
        body.AddChild(BuildContractPage());
        Refresh();
    }

    /// <summary>The Viper Group's own strip: company red, the logo, the app's name and a line for the page.</summary>
    private Control Band()
    {
        var band = new PanelContainer
        {
            HorizontalExpand = true,
            MinHeight = 40,
            PanelOverride = PdaPalette.Box(VgStyle.Viper, VgStyle.ViperDark, new Thickness(0, 0, 0, 2), new Thickness(8, 3)),
        };

        var row = VgStyle.Row(8);
        row.AddChild(new TextureRect
        {
            Texture = _entities.System<SpriteSystem>().Frame0(Logo),
            CanShrink = true,
            Stretch = TextureRect.StretchMode.KeepAspectCentered,
            SetSize = new Vector2(32, 32),
            VerticalAlignment = VAlignment.Center,
        });

        var words = VgStyle.Column(0);
        words.VerticalAlignment = VAlignment.Center;
        words.AddChild(VgStyle.Text(Loc.GetString("wg-vg-contracts-ui-band-title"), VgStyle.Display(13), Color.White, true));
        words.AddChild(_bandSub);
        row.AddChild(words);
        band.AddChild(row);
        return band;
    }

    protected override void EnteredTree()
    {
        base.EnteredTree();
        _books.Updated += OnBook;
        OnBook();
    }

    protected override void ExitedTree()
    {
        base.ExitedTree();
        _books.Updated -= OnBook;
    }

    private void OnBook()
    {
        _book = _books.Book;
        if (_book != null && !_placed)
        {
            _placed = true;
            _tab = _book.IsViper ? Tab.Board : Tab.Mine;
            _open = _book.Open;
        }

        FollowPost();
        FollowThread();
        Refresh();
    }

    private void SetTab(Tab tab)
    {
        _tab = tab;
        _confirm = null;

        // The form's lists of names and ships are as old as the last book, so opening it asks for a new one.
        if (tab == Tab.New)
            Act(WGVgContractAction.View, 0);

        Refresh();
    }

    private void Act(WGVgContractAction action, int id, int amount = 0, string text = "")
    {
        OnSend?.Invoke(new WGVgContractActionMessage(action, id, amount, text));
    }

    private void OpenContract(int id)
    {
        _open = id;
        _threadFor = 0;
        _scrollDown = 0;
        _contractScroll.VScroll = 0;
        _confirm = null;
        _say.Clear();
        _quote.Clear();
        Act(WGVgContractAction.View, id);
        Refresh();
    }

    private void CloseContract()
    {
        _open = 0;
        _confirm = null;
        Act(WGVgContractAction.View, 0);
        Refresh();
    }

    /// <summary>The open contract as this viewer's book has it. A client's own copy comes first.</summary>
    private WGVgContractView? Find(int id)
    {
        if (_book == null || id == 0)
            return null;

        return _book.Mine.FirstOrDefault(c => c.Id == id) ?? _book.Board.FirstOrDefault(c => c.Id == id);
    }

    /// <summary>Draws the page the viewer is on from the book as it stands.</summary>
    private void Refresh()
    {
        _tickers.Clear();
        var contract = Find(_open);

        // A contract that has left the book takes its page with it.
        if (_open != 0 && contract == null && _book != null)
            _open = 0;

        var viper = _book?.IsViper == true;
        if (!viper && _tab is Tab.Board or Tab.Betrayers)
            _tab = Tab.Mine;

        _tabs[Tab.Board].Visible = viper;
        _tabs[Tab.Betrayers].Visible = viper;
        _tabs[Tab.Board].Text = Loc.GetString("wg-vg-contracts-ui-tab-board");
        _tabs[Tab.Betrayers].Text = Loc.GetString("wg-vg-contracts-ui-tab-betrayers", ("count", _book?.Betrayers.Count ?? 0));
        _tabs[Tab.Mine].Text = Loc.GetString("wg-vg-contracts-ui-tab-mine");
        _tabs[Tab.New].Text = Loc.GetString(viper ? "wg-vg-contracts-ui-tab-new-short" : "wg-vg-contracts-ui-tab-new");
        foreach (var (tab, button) in _tabs)
        {
            button.Lit = tab == _tab;
        }

        var paged = contract != null;
        _tabBar.Visible = !paged;
        _listScroll.Visible = !paged && _tab != Tab.New;
        _form.Visible = !paged && _tab == Tab.New;
        _contractPage.Visible = paged;

        if (contract != null)
        {
            ShowContract(contract);
            return;
        }

        _bandSub.Text = Loc.GetString(_tab is Tab.Board or Tab.Betrayers ? "wg-vg-contracts-ui-band-board" : "wg-vg-contracts-ui-band-client");
        if (_tab == Tab.New)
            RefreshForm();
        else
            BuildList();
    }

    /// <summary>A short line of a page's own voice, in italics.</summary>
    private static Control Note(string text, Color? color = null)
    {
        return VgStyle.Wrapped(text, color ?? PdaPalette.TextMuted, true);
    }

    /// <summary>A button that asks for a second press before it acts.</summary>
    private VgButton Confirmed(string key, string text, VgButton.Look look, Action act)
    {
        var armed = _confirm == key;
        var button = new VgButton(armed ? Loc.GetString("wg-vg-contracts-ui-confirm") : text, armed ? VgButton.Look.Red : look);
        button.OnPressed += _ =>
        {
            if (_confirm != key)
            {
                _confirm = key;
                Refresh();
                return;
            }

            _confirm = null;
            act();
        };
        return button;
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        if (_scrollDown > 0 && --_scrollDown == 0)
            _contractScroll.VScrollTarget = float.MaxValue;

        if (_timing.RealTime < _nextTick)
            return;

        _nextTick = _timing.RealTime + TimeSpan.FromSeconds(1);
        foreach (var tick in _tickers)
        {
            tick();
        }
    }

    // The lists: a client's own contracts, the Vipers' board, and the betrayers.

    private void BuildList()
    {
        _list.RemoveAllChildren();
        if (_book is not { } book)
        {
            _list.AddChild(Note(Loc.GetString("wg-vg-contracts-ui-waiting")));
            return;
        }

        switch (_tab)
        {
            case Tab.Board:
                BuildBoard(book);
                break;
            case Tab.Betrayers:
                BuildBetrayers(book);
                break;
            default:
                BuildMine(book);
                break;
        }
    }

    private void BuildMine(WGVgContractsBook book)
    {
        if (!book.CanPost)
            _list.AddChild(Note(Loc.GetString("wg-vg-contracts-ui-no-character"), PdaPalette.Caution));

        if (book.Betrayer)
            _list.AddChild(Note(Loc.GetString("wg-vg-contracts-ui-marked"), PdaPalette.Bad));

        var live = book.Mine.Where(c => c.Status != WGVgContractStatus.Closed).ToList();
        var closed = book.Mine.Where(c => c.Status == WGVgContractStatus.Closed).ToList();

        _list.AddChild(new VgSectionBar(Loc.GetString("wg-vg-contracts-ui-mine"),
            Loc.GetString("wg-vg-contracts-ui-mine-count", ("live", live.Count), ("max", WGVgContractRules.MaxLive))));
        if (live.Count == 0)
            _list.AddChild(Note(Loc.GetString("wg-vg-contracts-ui-mine-empty")));

        foreach (var contract in live)
        {
            AddRow(contract, false);
        }

        if (closed.Count > 0)
        {
            _list.AddChild(new VgSectionBar(Loc.GetString("wg-vg-contracts-ui-closed")));
            foreach (var contract in closed)
            {
                AddRow(contract, false);
            }
        }

        _list.AddChild(Note(Loc.GetString("wg-vg-contracts-ui-mine-private")));
    }

    private void BuildBoard(WGVgContractsBook book)
    {
        var open = book.Board.Where(c => c.Status == WGVgContractStatus.Open).ToList();
        var signed = book.Board.Where(c => c.Status is not (WGVgContractStatus.Open or WGVgContractStatus.Closed)).ToList();

        _list.AddChild(new VgSectionBar(Loc.GetString("wg-vg-contracts-ui-board-open"),
            Loc.GetString("wg-vg-contracts-ui-take", ("take", VgStyle.Money(book.Take))), PdaPalette.Accent));
        if (open.Count == 0)
            _list.AddChild(Note(Loc.GetString("wg-vg-contracts-ui-board-open-empty")));

        foreach (var contract in open)
        {
            AddRow(contract, true);
        }

        _list.AddChild(new VgSectionBar(Loc.GetString("wg-vg-contracts-ui-board-signed")));
        if (signed.Count == 0)
            _list.AddChild(Note(Loc.GetString("wg-vg-contracts-ui-board-signed-empty")));

        foreach (var contract in signed)
        {
            AddRow(contract, true);
        }
    }

    private void BuildBetrayers(WGVgContractsBook book)
    {
        _list.AddChild(new VgSectionBar(Loc.GetString("wg-vg-contracts-ui-betrayers"), Loc.GetString("wg-vg-contracts-ui-betrayers-side")));
        if (book.Betrayers.Count == 0)
            _list.AddChild(Note(Loc.GetString("wg-vg-contracts-ui-betrayers-empty")));

        foreach (var betrayer in book.Betrayers)
        {
            var id = betrayer.Contract;
            var pardon = Confirmed($"pardon{id}", Loc.GetString("wg-vg-contracts-ui-pardon"), VgButton.Look.Plain,
                () => Act(WGVgContractAction.Pardon, id));
            _list.AddChild(new VgDebtRow(betrayer.Name,
                Loc.GetString("wg-vg-contracts-ui-betrayer-sub", ("id", id)),
                Loc.GetString("wg-vg-contracts-ui-owes", ("debt", VgStyle.Money(betrayer.Debt))),
                VgStyle.Viper, pardon));
        }

        _list.AddChild(Note(Loc.GetString("wg-vg-contracts-ui-betrayers-note")));

        // Finished work that is still unpaid, by clients who are not yet marked.
        var owing = book.Board
            .Where(c => (c.Due > 0 || c.MarkAt != null) && !Marked(c))
            .ToList();
        var sum = owing.Sum(Unpaid);
        _list.AddChild(new VgSectionBar(Loc.GetString("wg-vg-contracts-ui-owing"),
            Loc.GetString("wg-vg-contracts-ui-outstanding", ("sum", VgStyle.Money(sum))), sum > 0 ? PdaPalette.Bad : PdaPalette.TextMuted));
        if (owing.Count == 0)
            _list.AddChild(Note(Loc.GetString("wg-vg-contracts-ui-owing-empty")));

        foreach (var contract in owing)
        {
            AddOwing(contract);
        }

        _list.AddChild(Note(Loc.GetString("wg-vg-contracts-ui-owing-note")));
    }

    /// <summary>What a client has not paid for work that is finished or reported finished.</summary>
    private static int Unpaid(WGVgContractView contract)
    {
        return contract.Due > 0 ? contract.Due : contract.Price - contract.Paid;
    }

    private void AddOwing(WGVgContractView contract)
    {
        var id = contract.Id;
        var buttons = new List<Control>();
        var open = new VgButton(Loc.GetString("wg-vg-contracts-ui-open"));
        open.OnPressed += _ => OpenContract(id);
        buttons.Add(open);

        if (contract.Due > 0)
        {
            var collect = new VgButton(Loc.GetString("wg-vg-contracts-ui-collect-short"));
            collect.OnPressed += _ => Act(WGVgContractAction.Collect, id);
            buttons.Add(collect);
        }

        var mark = Confirmed($"mark{id}", Loc.GetString("wg-vg-contracts-ui-mark-short"), VgButton.Look.Red,
            () => Act(WGVgContractAction.Mark, id));
        buttons.Add(mark);

        var what = contract.Kind == WGVgContractKind.Custom ? contract.Title : VgStyle.Kind(contract.Kind);
        var row = new VgDebtRow(contract.Client,
            Loc.GetString("wg-vg-contracts-ui-owing-sub", ("id", id), ("what", what)),
            string.Empty, PdaPalette.Border, buttons.ToArray());
        _list.AddChild(row);

        void Tick()
        {
            var left = MarkIn(contract);
            mark.Disabled = left is null or > 0;
            var owes = VgStyle.Money(Unpaid(contract));
            row.Owes.Text = left is > 0
                ? Loc.GetString("wg-vg-contracts-ui-owes-timer", ("debt", owes), ("time", WGContractStyle.Clock(TimeSpan.FromSeconds(left.Value))))
                : Loc.GetString("wg-vg-contracts-ui-owes", ("debt", owes));
        }

        Tick();
        _tickers.Add(Tick);
    }

    /// <summary>Seconds until the Vipers may mark the client, 0 once they may, null while they may not.</summary>
    private double? MarkIn(WGVgContractView contract)
    {
        if (contract.MarkAt is not { } at)
            return null;

        return Math.Max(0, Math.Ceiling((at - _timing.CurTime).TotalSeconds));
    }

    /// <summary>Whether a contract's client stands on the betrayers' list already.</summary>
    private bool Marked(WGVgContractView contract)
    {
        return _book?.Betrayers.Any(b => b.Name == contract.Client) == true;
    }

    /// <summary>A status line, with the time until the client may be marked when that clock is running.</summary>
    private string WithMark(WGVgContractView contract, string key, string due)
    {
        if (Marked(contract))
            return Loc.GetString(key, ("due", due));

        return MarkIn(contract) switch
        {
            null => Loc.GetString(key, ("due", due)),
            > 0 and { } left => Loc.GetString($"{key}-mark-in", ("due", due), ("time", WGContractStyle.Clock(TimeSpan.FromSeconds(left)))),
            _ => Loc.GetString($"{key}-mark-now", ("due", due)),
        };
    }

    private void AddRow(WGVgContractView contract, bool board)
    {
        var (status, color) = Status(contract, board);
        var row = new VgContractRow(contract, Title(contract), Sub(contract, board), status, color);
        var id = contract.Id;
        row.OnPressed += _ => OpenContract(id);
        _list.AddChild(row);

        if (board && contract.MarkAt != null)
            _tickers.Add(() => row.Status.Text = Status(contract, true).Text);
    }

    /// <summary>What a contract is for, in a line: its own title, or the names on its list.</summary>
    private static string Title(WGVgContractView contract)
    {
        return contract.Kind == WGVgContractKind.Custom
            ? contract.Title
            : string.Join(Loc.GetString("wg-vg-contracts-ui-list-join"), contract.Targets.Select(t => t.Name));
    }

    /// <summary>The second line of a row: who it is with and how far it has come.</summary>
    private static string Sub(WGVgContractView contract, bool board)
    {
        if (contract.Status == WGVgContractStatus.Closed)
            return Loc.GetString($"wg-vg-contracts-ui-closed-{contract.Closed.ToString().ToLowerInvariant()}");

        var open = contract.Status == WGVgContractStatus.Open;
        var listed = contract.Targets.Count > 0;
        var done = contract.Targets.Count(t => t.State == WGVgTargetState.Done);
        var mode = VgStyle.Mode(contract.PayMode);
        if (board)
        {
            if (open)
            {
                return contract.Quote > 0
                    ? Loc.GetString("wg-vg-contracts-ui-sub-board-quote", ("client", contract.Client),
                        ("quote", VgStyle.Money(contract.Quote)))
                    : Loc.GetString("wg-vg-contracts-ui-sub-board-open", ("client", contract.Client), ("mode", mode));
            }

            return listed
                ? Loc.GetString("wg-vg-contracts-ui-sub-board-signed-progress", ("client", contract.Client),
                    ("signer", contract.Signer), ("done", done), ("count", contract.Targets.Count))
                : Loc.GetString("wg-vg-contracts-ui-sub-board-signed", ("client", contract.Client), ("signer", contract.Signer));
        }

        if (open)
        {
            return contract.Quote > 0
                ? Loc.GetString("wg-vg-contracts-ui-sub-quote", ("quote", VgStyle.Money(contract.Quote)),
                    ("price", VgStyle.Money(contract.Price)))
                : Loc.GetString("wg-vg-contracts-ui-sub-open");
        }

        return listed
            ? Loc.GetString("wg-vg-contracts-ui-sub-signed-progress", ("signer", contract.Signer), ("done", done),
                ("count", contract.Targets.Count))
            : Loc.GetString("wg-vg-contracts-ui-sub-signed", ("signer", contract.Signer));
    }

    /// <summary>Where a contract stands, in the words of the side that is reading it.</summary>
    private (string Text, Color Color) Status(WGVgContractView contract, bool board)
    {
        // A Viper reads their own posted contract as its client.
        var theirs = board && !contract.Mine;
        if (contract.Status == WGVgContractStatus.Closed)
        {
            return contract.Paid > 0
                ? (Loc.GetString("wg-vg-contracts-ui-status-paid", ("paid", VgStyle.Money(contract.Paid))), PdaPalette.TextMuted)
                : (Loc.GetString("wg-vg-contracts-ui-status-closed"), PdaPalette.TextMuted);
        }

        if (contract.Due > 0)
        {
            var due = VgStyle.Money(contract.Due);
            if (!theirs)
                return (Loc.GetString("wg-vg-contracts-ui-status-you-owe", ("due", due)), PdaPalette.Bad);

            return (WithMark(contract, "wg-vg-contracts-ui-status-owed", due), PdaPalette.Bad);
        }

        switch (contract.Status)
        {
            case WGVgContractStatus.Open when contract.Quote > 0:
                return (Loc.GetString(theirs ? "wg-vg-contracts-ui-status-waiting-client" : "wg-vg-contracts-ui-status-quote"),
                    PdaPalette.Caution);
            case WGVgContractStatus.Open:
                return (Loc.GetString(theirs ? "wg-vg-contracts-ui-status-sign" : "wg-vg-contracts-ui-status-open"), PdaPalette.Accent);
            case WGVgContractStatus.Awaiting when theirs:
                return (WithMark(contract, "wg-vg-contracts-ui-status-waiting-client", string.Empty), PdaPalette.Caution);
            case WGVgContractStatus.Awaiting:
                return (Loc.GetString("wg-vg-contracts-ui-status-confirm"), PdaPalette.Caution);
            default:
                return (Loc.GetString("wg-vg-contracts-ui-status-active"), PdaPalette.Good);
        }
    }

    // The form for a new contract. It is built once and kept, so a book that arrives while the client types takes
    // nothing they have typed.

    private readonly Dictionary<WGVgContractKind, VgButton> _kindButtons = new();
    private readonly Dictionary<WGVgPayMode, VgButton> _modeButtons = new();
    private readonly List<string> _people = new();
    private readonly List<WGVgShipView> _hulls = new();

    /// <summary>The ships the picker offers, in the order it lists them.</summary>
    private readonly List<WGVgShipView> _offered = new();

    /// <summary>How many letters of a name the picker shows.</summary>
    private const int NameShown = 32;

    /// <summary>The names the picker offers, in the order it lists them.</summary>
    private readonly List<string> _named = new();

    private ScrollContainer _form = default!;
    private VgSectionBar _whatBar = default!;
    private VgSectionBar _targetsBar = default!;
    private GridContainer _chips = default!;
    private BoxContainer _nameRow = default!;
    private OptionButton _namePick = default!;
    private Control _noPeople = default!;
    private BoxContainer _shipRow = default!;
    private OptionButton _shipPick = default!;
    private Control _noShips = default!;
    private BoxContainer _customBox = default!;
    private LineEdit _title = default!;
    private LineEdit _customDetails = default!;
    private LineEdit _price = default!;
    private Label _summary = default!;
    private Label _formNote = default!;
    private LineEdit _details = default!;
    private VgButton _post = default!;

    private WGVgContractKind _kind = WGVgContractKind.Cull;
    private WGVgPayMode _mode = WGVgPayMode.Half;

    /// <summary>What the picker was last filled from, so it is refilled only when the ships change. Null fills it afresh.</summary>
    private string? _offeredKey;

    /// <summary>The same for the names, which also change with the kind of work.</summary>
    private string? _namedKey;

    /// <summary>A post is on its way. The newest contract the client had when it was sent.</summary>
    private int? _postedAfter;

    private Control BuildForm()
    {
        var column = VgStyle.Column();

        _whatBar = new VgSectionBar(Loc.GetString("wg-vg-contracts-ui-form-what"));
        column.AddChild(_whatBar);

        var kinds = VgStyle.Row();
        foreach (var kind in Enum.GetValues<WGVgContractKind>())
        {
            var button = new VgButton(Loc.GetString($"wg-vg-contracts-ui-kind-button-{kind.ToString().ToLowerInvariant()}"))
            {
                HorizontalExpand = true,
            };
            button.OnPressed += _ =>
            {
                _kind = kind;

                // A name chosen for a rescue may be one a cull would refuse, and it does not follow the form there.
                if (kind == WGVgContractKind.Cull && _book is { } book)
                    _people.RemoveAll(name => book.People.Any(p => p.Name == name && !p.Cull));

                RefreshForm();
            };
            _kindButtons[kind] = button;
            kinds.AddChild(button);
        }

        column.AddChild(kinds);

        _targetsBar = new VgSectionBar(string.Empty);
        column.AddChild(_targetsBar);

        _chips = new GridContainer { Columns = 3, HorizontalExpand = true, HSeparationOverride = 3, VSeparationOverride = 3 };
        column.AddChild(_chips);

        // Both pickers open with a search box, since a sector holds more names and ships than a list shows at once.
        _nameRow = VgStyle.Row();
        _namePick = new OptionButton { HorizontalExpand = true, MinHeight = 22, Filterable = true };
        _namePick.OnItemSelected += args => Choose(_namePick, args.Id);
        _nameRow.AddChild(_namePick);
        var addName = new VgButton(Loc.GetString("wg-vg-contracts-ui-form-add")) { MinWidth = 64 };
        addName.OnPressed += _ => AddPerson();
        _nameRow.AddChild(addName);
        column.AddChild(_nameRow);

        _noPeople = Note(Loc.GetString("wg-vg-contracts-ui-form-no-people"));
        column.AddChild(_noPeople);

        _shipRow = VgStyle.Row();
        _shipPick = new OptionButton { HorizontalExpand = true, MinHeight = 22, Filterable = true };
        _shipPick.OnItemSelected += args => Choose(_shipPick, args.Id);
        _shipRow.AddChild(_shipPick);
        var addShip = new VgButton(Loc.GetString("wg-vg-contracts-ui-form-add")) { MinWidth = 64 };
        addShip.OnPressed += _ => AddShip();
        _shipRow.AddChild(addShip);
        column.AddChild(_shipRow);

        _noShips = Note(Loc.GetString("wg-vg-contracts-ui-form-no-ships"));
        column.AddChild(_noShips);

        _customBox = VgStyle.Column();
        _title = VgStyle.Field(Loc.GetString("wg-vg-contracts-ui-form-title-hint"), WGVgContractRules.MaxTitle);
        _title.OnTextChanged += _ => RefreshForm();
        _customBox.AddChild(_title);
        _customDetails = VgStyle.Field(Loc.GetString("wg-vg-contracts-ui-form-custom-details-hint"), WGVgContractRules.MaxDetails);
        _customBox.AddChild(_customDetails);
        column.AddChild(_customBox);

        column.AddChild(new VgSectionBar(Loc.GetString("wg-vg-contracts-ui-form-price-bar")));

        var priceRow = VgStyle.Row(6);
        priceRow.Margin = new Thickness(6, 0);
        priceRow.AddChild(VgStyle.Text(Loc.GetString("wg-vg-contracts-ui-form-price"), VgStyle.Sans(10), PdaPalette.TextSoft));
        _price = VgStyle.Field(Loc.GetString("wg-vg-contracts-ui-form-price-hint"), 12);
        _price.HorizontalExpand = false;
        _price.MinWidth = 110;
        _price.OnTextChanged += _ => RefreshForm();
        priceRow.AddChild(_price);
        priceRow.AddChild(VgStyle.Text(Loc.GetString("wg-vg-contracts-ui-thalers"), VgStyle.Sans(10), PdaPalette.TextMuted));
        column.AddChild(priceRow);

        var modes = VgStyle.Row();
        foreach (var mode in Enum.GetValues<WGVgPayMode>())
        {
            var button = new VgButton(Loc.GetString($"wg-vg-contracts-ui-mode-button-{mode.ToString().ToLowerInvariant()}"))
            {
                HorizontalExpand = true,
            };
            button.OnPressed += _ =>
            {
                _mode = mode;
                RefreshForm();
            };
            _modeButtons[mode] = button;
            modes.AddChild(button);
        }

        column.AddChild(modes);

        _summary = VgStyle.Text(string.Empty, VgStyle.Sans(10), PdaPalette.TextSoft, true);
        _summary.Margin = new Thickness(6, 0);
        column.AddChild(_summary);

        _details = VgStyle.Field(Loc.GetString("wg-vg-contracts-ui-form-details-hint"), WGVgContractRules.MaxDetails);
        column.AddChild(_details);

        _post = new VgButton(Loc.GetString("wg-vg-contracts-ui-form-post"), VgButton.Look.Go) { MinHeight = 26 };
        _post.OnPressed += _ => Post();
        column.AddChild(_post);

        _formNote = VgStyle.Text(string.Empty, VgStyle.Italic(10), PdaPalette.Caution, true);
        _formNote.Margin = new Thickness(6, 0);
        column.AddChild(_formNote);

        _form = new ScrollContainer { VerticalExpand = true, HorizontalExpand = true, HScrollEnabled = false, Visible = false };
        _form.AddChild(column);
        return _form;
    }

    private void RefreshForm()
    {
        var book = _book;
        if (book?.PayBeforeOnly == true)
            _mode = WGVgPayMode.Before;

        foreach (var (kind, button) in _kindButtons)
        {
            button.Lit = kind == _kind;
        }

        foreach (var (mode, button) in _modeButtons)
        {
            button.Lit = mode == _mode;
            button.Disabled = book?.PayBeforeOnly == true && mode != WGVgPayMode.Before;
        }

        var custom = _kind == WGVgContractKind.Custom;
        var hull = _kind == WGVgContractKind.Hull;
        var count = custom ? 0 : hull ? _hulls.Count : _people.Count;

        _whatBar.Side = Loc.GetString($"wg-vg-contracts-ui-form-what-{_kind.ToString().ToLowerInvariant()}");
        _targetsBar.Title = Loc.GetString(custom ? "wg-vg-contracts-ui-form-job" : "wg-vg-contracts-ui-form-targets");
        _targetsBar.Side = custom
            ? string.Empty
            : Loc.GetString("wg-vg-contracts-ui-form-count", ("count", count), ("max", WGVgContractRules.MaxTargets));

        RefreshShips(book);
        var listed = RefreshNames(book);
        _chips.RemoveAllChildren();
        if (hull)
        {
            foreach (var ship in _hulls.ToList())
            {
                var chip = new VgChip(ship.Name);
                chip.OnRemove += () =>
                {
                    _hulls.Remove(ship);
                    RefreshForm();
                };
                _chips.AddChild(chip);
            }
        }
        else if (!custom)
        {
            foreach (var person in _people.ToList())
            {
                var chip = new VgChip(person);
                chip.OnRemove += () =>
                {
                    _people.Remove(person);
                    RefreshForm();
                };
                _chips.AddChild(chip);
            }
        }

        var room = count < WGVgContractRules.MaxTargets;
        _chips.Visible = count > 0;
        _nameRow.Visible = !custom && !hull && room && listed;
        _noPeople.Visible = !custom && !hull && !listed && _people.Count == 0;
        _shipRow.Visible = hull && room && _offered.Count > 0;
        _noShips.Visible = hull && _offered.Count == 0 && _hulls.Count == 0;
        _customBox.Visible = custom;
        _details.Visible = !custom;

        var priced = TryPrice(out var price);
        _summary.Text = priced ? Summary(price, count) : Loc.GetString("wg-vg-contracts-ui-form-price-range",
            ("min", VgStyle.Money(WGVgContractRules.MinPrice)), ("max", VgStyle.Money(WGVgContractRules.MaxPrice)));
        _summary.FontColorOverride = priced ? PdaPalette.TextSoft : PdaPalette.TextMuted;

        var live = book?.Mine.Count(c => c.Status != WGVgContractStatus.Closed) ?? 0;
        var note = book switch
        {
            null => Loc.GetString("wg-vg-contracts-ui-waiting"),
            { CanPost: false } => Loc.GetString("wg-vg-contracts-ui-no-character"),
            { Betrayer: true } => Loc.GetString("wg-vg-contracts-ui-marked"),
            _ when live >= WGVgContractRules.MaxLive => Loc.GetString("wg-vg-contracts-ui-form-full", ("max", WGVgContractRules.MaxLive)),
            { PayBeforeOnly: true } => Loc.GetString("wg-vg-contracts-ui-form-new-player"),
            _ => string.Empty,
        };
        _formNote.Text = note;
        _formNote.Visible = note.Length > 0;

        var filled = custom ? _title.Text.Trim().Length > 0 : count > 0;
        _post.Disabled = book is not { CanPost: true, Betrayer: false } || live >= WGVgContractRules.MaxLive || !priced || !filled;
    }

    /// <summary>Refills the ship picker when the ships on offer have changed, and leaves the client's choice alone otherwise.</summary>
    private void RefreshShips(WGVgContractsBook? book)
    {
        var offered = book?.Ships.Where(s => _hulls.All(h => h.Ship != s.Ship)).ToList() ?? new List<WGVgShipView>();
        var key = string.Join(',', offered.Select(s => s.Ship.Id));
        if (key == _offeredKey)
            return;

        // Every book carries the list anew, and the ship the client had chosen stays chosen through it.
        var chosen = _shipPick.SelectedId;
        var kept = chosen >= 0 && chosen < _offered.Count ? offered.FindIndex(s => s.Ship == _offered[chosen].Ship) : -1;

        _offeredKey = key;
        _offered.Clear();
        _offered.AddRange(offered);
        _shipPick.Clear();
        for (var i = 0; i < _offered.Count; i++)
        {
            _shipPick.AddItem(_offered[i].Name, i);
        }

        if (_offered.Count > 0)
            _shipPick.SelectId(Math.Max(kept, 0));
    }

    /// <summary>
    /// Refills the name picker when the names on offer have changed: with the book, the kind of work or the targets
    /// already chosen. Says whether anyone is on offer.
    /// </summary>
    private bool RefreshNames(WGVgContractsBook? book)
    {
        var cull = _kind == WGVgContractKind.Cull;
        var offered = book?.People
            .Where(p => (!cull || p.Cull) && !_people.Contains(p.Name))
            .Select(p => p.Name)
            .ToList() ?? new List<string>();

        var key = string.Join('\n', offered);
        if (key == _namedKey)
            return offered.Count > 0;

        var chosen = _namePick.SelectedId;
        var kept = chosen >= 0 && chosen < _named.Count ? offered.IndexOf(_named[chosen]) : -1;

        _namedKey = key;
        _named.Clear();
        _named.AddRange(offered);
        _namePick.Clear();
        for (var i = 0; i < _named.Count; i++)
        {
            // The picker grows with its words, so a name too long for the row is shown cut.
            _namePick.AddItem(_named[i].Length > NameShown ? _named[i][..NameShown] + "..." : _named[i], i);
        }

        if (_named.Count > 0)
            _namePick.SelectId(Math.Max(kept, 0));

        return offered.Count > 0;
    }

    /// <summary>
    /// Takes the line pressed as a picker's choice and empties its search box. The engine keeps the letters and
    /// hides every line that lacks them, so the list would next open narrowed to what was last searched for.
    /// </summary>
    private static void Choose(OptionButton pick, int id)
    {
        pick.SelectId(id);
        foreach (var search in pick.OptionsScroll.Children.SelectMany(c => c.Children).OfType<LineEdit>())
        {
            search.SetText(string.Empty, true);
        }
    }

    private void AddPerson()
    {
        if (_named.Count == 0 || _people.Count >= WGVgContractRules.MaxTargets)
            return;

        var index = _namePick.SelectedId;
        if (index < 0 || index >= _named.Count)
            return;

        _people.Add(_named[index]);
        RefreshForm();
    }

    private void AddShip()
    {
        var index = _shipPick.SelectedId;
        if (index < 0 || index >= _offered.Count || _hulls.Count >= WGVgContractRules.MaxTargets)
            return;

        _hulls.Add(_offered[index]);
        RefreshForm();
    }

    /// <summary>The price as typed, with or without marks between its thousands.</summary>
    private bool TryPrice(out int price)
    {
        var digits = _price.Text.Replace(",", string.Empty).Replace(".", string.Empty).Replace(" ", string.Empty);
        return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out price)
               && price >= WGVgContractRules.MinPrice && price <= WGVgContractRules.MaxPrice;
    }

    /// <summary>When the money moves, in a line, for the price and pay mode as they stand.</summary>
    private string Summary(int price, int count)
    {
        var before = WGVgContractRules.Before(price, _mode);
        var rest = price - before;
        var first = before > 0
            ? Loc.GetString("wg-vg-contracts-ui-form-sum-before", ("before", VgStyle.Money(before)))
            : Loc.GetString("wg-vg-contracts-ui-form-sum-nothing");

        string then;
        if (rest == 0)
            then = Loc.GetString("wg-vg-contracts-ui-form-sum-no-more");
        else if (_kind == WGVgContractKind.Custom)
            then = Loc.GetString("wg-vg-contracts-ui-form-sum-confirm", ("rest", VgStyle.Money(rest)));
        else if (count > 0 && rest % count == 0)
            then = Loc.GetString($"wg-vg-contracts-ui-form-sum-each-{_kind.ToString().ToLowerInvariant()}", ("share", VgStyle.Money(rest / count)));
        else
            then = Loc.GetString("wg-vg-contracts-ui-form-sum-shares", ("rest", VgStyle.Money(rest)));

        return Loc.GetString("wg-vg-contracts-ui-form-sum", ("first", first), ("then", then));
    }

    private void Post()
    {
        if (_book == null || !TryPrice(out var price))
            return;

        var custom = _kind == WGVgContractKind.Custom;
        var post = new WGVgContractPostMessage
        {
            Kind = _kind,
            PayMode = _mode,
            Price = price,
            Title = custom ? _title.Text.Trim() : string.Empty,
            Details = (custom ? _customDetails.Text : _details.Text).Trim(),
        };
        if (_kind == WGVgContractKind.Hull)
            post.Ships.AddRange(_hulls.Select(s => s.Ship));
        else if (!custom)
            post.People.AddRange(_people);

        _postedAfter = _book.Mine.Count == 0 ? 0 : _book.Mine.Max(c => c.Id);
        OnSend?.Invoke(post);
    }

    /// <summary>Once a posted contract shows up in the book, clears the form and goes to the client's list.</summary>
    private void FollowPost()
    {
        if (_postedAfter is not { } after || _book == null || !_book.Mine.Any(c => c.Id > after))
            return;

        _postedAfter = null;
        _people.Clear();
        _hulls.Clear();
        _title.Clear();
        _customDetails.Clear();
        _details.Clear();
        _price.Clear();
        _offeredKey = null;
        _namedKey = null;
        if (_tab == Tab.New)
            _tab = Tab.Mine;
    }

    // One contract's page: its letter, what the reader may do about it, and the thread. The text fields are kept
    // between books, so a line being typed is not lost when the page is redrawn.

    private BoxContainer _contractPage = default!;
    private BoxContainer _contractHead = default!;
    private ScrollContainer _contractScroll = default!;
    private Label _contractTitle = default!;
    private BoxContainer _contractTag = default!;
    private Label _contractStatus = default!;
    private BoxContainer _letter = default!;
    private BoxContainer _signRow = default!;
    private VgButton _sign = default!;
    private LineEdit _quote = default!;
    private BoxContainer _actions = default!;
    private VgSectionBar _threadBar = default!;
    private BoxContainer _thread = default!;
    private BoxContainer _sayRow = default!;
    private LineEdit _say = default!;

    /// <summary>The contract whose thread the last book carried, its length and its last line's time, to tell a new line from a new page.</summary>
    private int _threadFor;
    private int _threadLength;
    private TimeSpan _threadLast;

    /// <summary>Frames left until the page scrolls down to a new line. The page is laid out first.</summary>
    private int _scrollDown;

    private Control BuildContractPage()
    {
        _contractPage = VgStyle.Column();
        _contractPage.VerticalExpand = true;
        _contractPage.Visible = false;

        _contractHead = VgStyle.Row(8);
        var back = new VgButton(Loc.GetString("wg-vg-contracts-ui-back"));
        back.OnPressed += _ => CloseContract();
        _contractHead.AddChild(back);
        _contractTitle = VgStyle.Text(string.Empty, VgStyle.Display(11), PdaPalette.Accent);
        _contractHead.AddChild(_contractTitle);
        _contractTag = VgStyle.Row();
        _contractHead.AddChild(_contractTag);
        _contractStatus = VgStyle.Text(string.Empty, VgStyle.Mono(10), PdaPalette.Text);
        _contractHead.AddChild(_contractStatus);
        _contractPage.AddChild(_contractHead);

        var column = VgStyle.Column();
        column.AddChild(new VgSectionBar(Loc.GetString("wg-vg-contracts-ui-letter")));
        _letter = VgStyle.Column(3);
        column.AddChild(_letter);

        _signRow = VgStyle.Row();
        _sign = new VgButton(string.Empty, VgButton.Look.Go) { HorizontalExpand = true };
        _sign.OnPressed += _ => Act(WGVgContractAction.Accept, _open);
        _signRow.AddChild(_sign);
        _quote = VgStyle.Field(Loc.GetString("wg-vg-contracts-ui-quote-hint"), 12);
        _quote.HorizontalExpand = false;
        _quote.MinWidth = 110;
        _quote.OnTextEntered += _ => SendQuote();
        _signRow.AddChild(_quote);
        var name = new VgButton(Loc.GetString("wg-vg-contracts-ui-quote"));
        name.OnPressed += _ => SendQuote();
        _signRow.AddChild(name);
        column.AddChild(_signRow);

        _actions = VgStyle.Row();
        column.AddChild(_actions);

        _threadBar = new VgSectionBar(Loc.GetString("wg-vg-contracts-ui-thread"));
        column.AddChild(_threadBar);
        _thread = VgStyle.Column(2);
        column.AddChild(_thread);

        _contractScroll = new ScrollContainer { VerticalExpand = true, HorizontalExpand = true, HScrollEnabled = false };
        _contractScroll.AddChild(column);
        _contractPage.AddChild(_contractScroll);

        _sayRow = VgStyle.Row();
        _say = VgStyle.Field(string.Empty, WGVgContractRules.MaxMessage);
        _say.OnTextEntered += _ => SendSay();
        _sayRow.AddChild(_say);
        var send = new VgButton(Loc.GetString("wg-vg-contracts-ui-send")) { MinWidth = 64 };
        send.OnPressed += _ => SendSay();
        _sayRow.AddChild(send);
        _contractPage.AddChild(_sayRow);
        return _contractPage;
    }

    private void ShowContract(WGVgContractView contract)
    {
        var book = _book!;

        // A Viper reads a contract they posted themselves as its client.
        var viper = book.IsViper && !contract.Mine;
        var open = contract.Status == WGVgContractStatus.Open;

        _bandSub.Text = Loc.GetString(!viper
            ? "wg-vg-contracts-ui-band-client"
            : open
                ? "wg-vg-contracts-ui-band-open"
                : "wg-vg-contracts-ui-band-signed");
        _contractTitle.Text = Loc.GetString("wg-vg-contracts-ui-contract-number", ("id", contract.Id));
        _contractTag.RemoveAllChildren();
        _contractTag.AddChild(new VgTag(contract.Kind));

        void Stamp()
        {
            var (text, color) = Status(contract, viper);
            _contractStatus.Text = text;
            _contractStatus.FontColorOverride = color;
        }

        Stamp();
        if (contract.MarkAt != null)
            _tickers.Add(Stamp);

        // The page is measured anew when the tabs leave, and its head would keep the places of the words it had before.
        _contractHead.InvalidateMeasure();

        BuildLetter(contract, viper);
        _signRow.Visible = viper && open;
        _sign.Text = Loc.GetString("wg-vg-contracts-ui-sign", ("price", VgStyle.Money(contract.Price)));
        BuildActions(contract, viper);
        BuildThread(contract, book);
        _sayRow.Visible = contract.Status != WGVgContractStatus.Closed;
        _say.PlaceHolder = Loc.GetString(contract.Mine ? "wg-vg-contracts-ui-say-vipers" : "wg-vg-contracts-ui-say-client");
    }

    /// <summary>The terms as they were posted or signed, and how each target stands.</summary>
    private void BuildLetter(WGVgContractView contract, bool viper)
    {
        _letter.RemoveAllChildren();
        var open = contract.Status == WGVgContractStatus.Open;
        var before = WGVgContractRules.Before(contract.Price, contract.PayMode);
        var rest = contract.Price - before;

        _letter.AddChild(VgStyle.Fact(Loc.GetString("wg-vg-contracts-ui-fact-client"), contract.Client, PdaPalette.Text, false));
        if (contract.Signer.Length > 0)
            _letter.AddChild(VgStyle.Fact(Loc.GetString("wg-vg-contracts-ui-fact-signer"), contract.Signer, PdaPalette.Text, false));

        if (contract.Kind == WGVgContractKind.Custom)
            _letter.AddChild(VgStyle.Fact(Loc.GetString("wg-vg-contracts-ui-fact-work"), contract.Title, PdaPalette.Text, false));

        _letter.AddChild(VgStyle.Fact(Loc.GetString("wg-vg-contracts-ui-fact-price"),
            Loc.GetString("wg-vg-contracts-ui-price-line", ("price", VgStyle.Money(contract.Price)), ("mode", VgStyle.Mode(contract.PayMode))),
            PdaPalette.Accent));

        if (open)
        {
            _letter.AddChild(VgStyle.Fact(Loc.GetString("wg-vg-contracts-ui-fact-signing"),
                before > 0
                    ? Loc.GetString("wg-vg-contracts-ui-signing-moves", ("before", VgStyle.Money(before)))
                    : Loc.GetString("wg-vg-contracts-ui-signing-nothing"),
                PdaPalette.TextMuted));
        }
        else
        {
            _letter.AddChild(VgStyle.Fact(Loc.GetString("wg-vg-contracts-ui-fact-paid"), VgStyle.Money(contract.Paid), PdaPalette.Good));
        }

        if (contract.Due > 0)
            _letter.AddChild(VgStyle.Fact(Loc.GetString("wg-vg-contracts-ui-fact-due"), VgStyle.Money(contract.Due), PdaPalette.Bad));

        for (var i = 0; i < contract.Targets.Count; i++)
        {
            var target = contract.Targets[i];
            var share = WGVgContractRules.Share(rest, i, contract.Targets.Count);
            var state = target.State.ToString().ToLowerInvariant();
            var text = share > 0 && target.State != WGVgTargetState.Gone
                ? Loc.GetString($"wg-vg-contracts-ui-target-{state}-share", ("share", VgStyle.Money(share)))
                : Loc.GetString($"wg-vg-contracts-ui-target-{state}");
            _letter.AddChild(new VgLine(target.Name, text, target.State == WGVgTargetState.Done ? PdaPalette.Good : PdaPalette.TextMuted));
        }

        if (contract.Details.Length > 0)
            _letter.AddChild(VgStyle.Wrapped(contract.Details, PdaPalette.TextSoft));

        if (open && contract.Quote > 0)
        {
            _letter.AddChild(contract.Mine
                ? QuotePanel(contract)
                : Note(Loc.GetString("wg-vg-contracts-ui-we-asked", ("quote", VgStyle.Money(contract.Quote))), PdaPalette.Caution));
        }

        // A signed contract is the reason to act, and the rules of engagement still stand.
        if (viper && contract.Status != WGVgContractStatus.Closed && contract.Kind is WGVgContractKind.Cull or WGVgContractKind.Hull)
            _letter.AddChild(Note(Loc.GetString("wg-vg-contracts-ui-escalate"), PdaPalette.Caution));
    }

    /// <summary>The Vipers' price on the client's open contract, to take or to leave.</summary>
    private Control QuotePanel(WGVgContractView contract)
    {
        var id = contract.Id;
        var quote = VgStyle.Money(contract.Quote);
        var before = WGVgContractRules.Before(contract.Quote, contract.PayMode);

        var column = VgStyle.Column(3);
        column.AddChild(VgStyle.Text(Loc.GetString("wg-vg-contracts-ui-quote-ask", ("quote", quote)), VgStyle.Bold(11), PdaPalette.Caution, true));
        column.AddChild(VgStyle.Text(before > 0
            ? Loc.GetString("wg-vg-contracts-ui-quote-terms", ("quote", quote), ("before", VgStyle.Money(before)))
            : Loc.GetString("wg-vg-contracts-ui-quote-terms-nothing", ("quote", quote)), VgStyle.Sans(10), PdaPalette.TextSoft, true));

        var buttons = VgStyle.Row();
        var agree = new VgButton(Loc.GetString("wg-vg-contracts-ui-agree", ("quote", quote)), VgButton.Look.Go) { HorizontalExpand = true };
        agree.OnPressed += _ => Act(WGVgContractAction.Agree, id);
        buttons.AddChild(agree);
        var withdraw = new VgButton(Loc.GetString("wg-vg-contracts-ui-withdraw")) { HorizontalExpand = true };
        withdraw.OnPressed += _ => Act(WGVgContractAction.Withdraw, id);
        buttons.AddChild(withdraw);
        column.AddChild(buttons);

        var panel = new PanelContainer
        {
            HorizontalExpand = true,
            PanelOverride = PdaPalette.Box(PdaPalette.Surface, PdaPalette.Caution, new Thickness(1), new Thickness(6, 5)),
        };
        panel.AddChild(column);
        return panel;
    }

    /// <summary>The steps open to the reader: the client's own, or a Viper's.</summary>
    private void BuildActions(WGVgContractView contract, bool viper)
    {
        _actions.RemoveAllChildren();
        var id = contract.Id;
        var custom = contract.Kind == WGVgContractKind.Custom;

        void Add(VgButton button)
        {
            button.HorizontalExpand = true;
            _actions.AddChild(button);
        }

        VgButton Step(string text, WGVgContractAction action, VgButton.Look look = VgButton.Look.Plain)
        {
            var button = new VgButton(text, look);
            button.OnPressed += _ => Act(action, id);
            return button;
        }

        if (contract.Mine)
        {
            if (contract.Status == WGVgContractStatus.Open && contract.Quote == 0)
                Add(Step(Loc.GetString("wg-vg-contracts-ui-withdraw"), WGVgContractAction.Withdraw));

            if (custom && contract.Status == WGVgContractStatus.Awaiting)
            {
                Add(Step(Loc.GetString("wg-vg-contracts-ui-confirm-job", ("rest", VgStyle.Money(contract.Price - contract.Paid))),
                    WGVgContractAction.Confirm, VgButton.Look.Go));
            }

            if (custom && contract.Status is WGVgContractStatus.Active or WGVgContractStatus.Awaiting)
            {
                Add(Confirmed($"cancel{id}", Loc.GetString("wg-vg-contracts-ui-cancel"), VgButton.Look.Plain,
                    () => Act(WGVgContractAction.Cancel, id)));
            }

            if (contract.Due > 0)
                Add(Step(Loc.GetString("wg-vg-contracts-ui-pay", ("due", VgStyle.Money(contract.Due))), WGVgContractAction.Pay, VgButton.Look.Go));
        }
        else if (viper)
        {
            if (contract.Signed && contract.Status == WGVgContractStatus.Active)
            {
                if (custom)
                    Add(Step(Loc.GetString("wg-vg-contracts-ui-job-done"), WGVgContractAction.JobDone, VgButton.Look.Go));

                Add(Confirmed($"drop{id}", Loc.GetString("wg-vg-contracts-ui-drop", ("repay", VgStyle.Money(Repay(contract)))),
                    VgButton.Look.Plain, () => Act(WGVgContractAction.Drop, id)));
            }

            if (contract.Due > 0)
                Add(Step(Loc.GetString("wg-vg-contracts-ui-collect", ("due", VgStyle.Money(contract.Due))), WGVgContractAction.Collect));

            if (contract.MarkAt != null && !Marked(contract))
            {
                var key = $"mark{id}";
                var mark = Confirmed(key, Loc.GetString("wg-vg-contracts-ui-mark"), VgButton.Look.Red, () => Act(WGVgContractAction.Mark, id));

                void Tick()
                {
                    var left = MarkIn(contract);
                    mark.Disabled = left is > 0;
                    if (_confirm == key)
                        return;

                    mark.Text = left is > 0
                        ? Loc.GetString("wg-vg-contracts-ui-mark-in", ("time", WGContractStyle.Clock(TimeSpan.FromSeconds(left.Value))))
                        : Loc.GetString("wg-vg-contracts-ui-mark");
                }

                Tick();
                _tickers.Add(Tick);
                Add(mark);
            }
        }

        _actions.Visible = _actions.ChildCount > 0;
    }

    /// <summary>What the signer pays back on dropping: the part paid before for every target not yet done.</summary>
    private static int Repay(WGVgContractView contract)
    {
        var before = WGVgContractRules.Before(contract.Price, contract.PayMode);
        var count = contract.Targets.Count;
        var repay = count == 0 ? before : 0;
        for (var i = 0; i < count; i++)
        {
            if (contract.Targets[i].State != WGVgTargetState.Done)
                repay += WGVgContractRules.Share(before, i, count);
        }

        return repay;
    }

    private void BuildThread(WGVgContractView contract, WGVgContractsBook book)
    {
        _threadBar.Side = Loc.GetString(contract.Mine ? "wg-vg-contracts-ui-thread-side-client" : "wg-vg-contracts-ui-thread-side-viper");
        _thread.RemoveAllChildren();

        // The thread comes with the book once the server knows this page is open.
        if (book.Open != contract.Id)
        {
            _thread.AddChild(Note(Loc.GetString("wg-vg-contracts-ui-waiting")));
            return;
        }

        if (book.Thread.Count == 0)
            _thread.AddChild(Note(Loc.GetString("wg-vg-contracts-ui-thread-empty")));

        foreach (var line in book.Thread)
        {
            var color = line.FromVipers ? PdaPalette.Bad : PdaPalette.Accent;
            var label = new RichTextLabel { HorizontalExpand = true, Margin = new Thickness(6, 0) };
            label.SetMessage(FormattedMessage.FromMarkupOrThrow(
                $"[font size=10][color={color.ToHex()}][bold]{FormattedMessage.EscapeText(line.Sender)}[/bold][/color]  {FormattedMessage.EscapeText(line.Text)}[/font]"),
                PdaPalette.Text);
            _thread.AddChild(label);
        }
    }

    /// <summary>Brings a line that arrives on the open page into view. A page just opened starts at its letter.</summary>
    private void FollowThread()
    {
        if (_book == null || _open == 0 || _book.Open != _open)
            return;

        // A full thread drops its oldest line for each new one, so its length alone stops telling.
        var last = _book.Thread.Count > 0 ? _book.Thread[^1].At : TimeSpan.Zero;
        if (_threadFor == _open && (_book.Thread.Count > _threadLength || last > _threadLast))
            _scrollDown = 2;

        _threadFor = _open;
        _threadLength = _book.Thread.Count;
        _threadLast = last;
    }

    private void SendQuote()
    {
        var digits = _quote.Text.Replace(",", string.Empty).Replace(".", string.Empty).Replace(" ", string.Empty);
        if (_open == 0 || !int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var amount))
            return;

        Act(WGVgContractAction.Quote, _open, amount);
        _quote.Clear();
    }

    private void SendSay()
    {
        var text = _say.Text.Trim();
        if (_open == 0 || text.Length == 0)
            return;

        Act(WGVgContractAction.Say, _open, text: text);
        _say.Clear();
    }
}
