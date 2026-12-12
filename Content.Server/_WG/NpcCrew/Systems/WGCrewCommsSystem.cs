using Content.Shared._WG.NpcCrew;
using Content.Server._WG.NpcCrew.Components;
using Content.Server._WG.Numob;
using Content.Server.Radio;
using Content.Server.Radio.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Mobs.Systems;
using Content.Shared.Radio.Components;
using Robust.Shared.Timing;

namespace Content.Server._WG.NpcCrew.Systems;

/// <summary>
/// The crew's side of numob's radio (the Crew family's <c>Radio</c> trait). A report on numob's net reaches a crewman
/// only through a working crew headset on the crew intercom, and goes out only from one; each crewman it reaches tells
/// the crew's security of the hostile, and the sender says his contact line once on the intercom for anyone listening.
/// Lines a crewman says himself, such as a captain or helm down or a boarder sighted, reach the radio operator and the
/// crew's security over the intercom itself.
/// </summary>
public sealed partial class WGCrewCommsSystem : EntitySystem
{
    [Dependency] private RadioSystem _radio = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private MobStateSystem _mobs = default!;
    private (EntityUid Sender, EntityUid Target, EntityUid Radio, WGRadioLine? Incident)? _report;
    private readonly Dictionary<(EntityUid Grid, string Group, WGRadioLine? Kind, EntityUid Subject), TimeSpan> _incidents = new();
    private readonly List<(EntityUid Grid, string Group, WGRadioLine? Kind, EntityUid Subject)> _stale = new();

    /// <summary>Numob reports that reached a crewman this tick, whose senders say their line on the next update.</summary>
    private readonly List<(EntityUid Sender, EntityUid Hostile)> _sent = new();

    /// <summary>Crewmen a numob report is being delivered to, until its sent event names the hostile.</summary>
    private readonly List<(EntityUid Caller, EntityUid Receiver)> _delivered = new();

    /// <summary>Crewmen a numob report reached this tick, who tell their security of the hostile on the next update.</summary>
    private readonly List<(EntityUid Receiver, EntityUid Hostile)> _sightings = new();

    /// <summary>The crews' own channel: what they tell each other stays off the channels players listen to.</summary>
    public const string Intercom = "WGCrewIntercom";

    /// <summary>The radio channel a company's ships keep their own traffic on, if it has one.</summary>
    public static string? FactionChannel(string? company)
    {
        // TSF Comms for the Federation; the Dynasty's people carry the Vanguard channel.
        return WGCompanyFamily.Of(company) switch
        {
            "TSF" => "Nfsd",
            "PDV" => "Freelance",
            "USSP" => "Ussp",
            _ => null,
        };
    }

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<WGCrewRadioComponent, RadioReceiveEvent>(OnReceive);
        SubscribeLocalEvent<WGCrewComponent, MobCommsDeliverEvent>(OnDeliver);
        SubscribeLocalEvent<WGCrewComponent, MobCommsSentEvent>(OnSent);
    }

    /// <summary>
    /// A numob radio report passes between crew only from and to a working headset on the crew intercom, and only
    /// within crews that share their alerts.
    /// </summary>
    private void OnDeliver(Entity<WGCrewComponent> ent, ref MobCommsDeliverEvent args)
    {
        if (args.Kind != MobCommsKind.Radio)
            return;

        var caller = CompOrNull<WGCrewComponent>(args.Caller);
        if (!ent.Comp.ShareAlerts || Headset(ent) == null
            || caller != null && (!caller.ShareAlerts || Headset(args.Caller) == null))
            args.Cancelled = true;
        else
            _delivered.Add((args.Caller, ent.Owner));
    }

    /// <summary>
    /// After numob's delivery loop: every crewman the report reached tells his crew's boarding rule of the hostile, and
    /// the sender says his line.
    /// </summary>
    private void OnSent(Entity<WGCrewComponent> ent, ref MobCommsSentEvent args)
    {
        if (args.Kind != MobCommsKind.Radio)
            return;

        for (var i = _delivered.Count - 1; i >= 0; i--)
        {
            var (caller, receiver) = _delivered[i];
            if (caller != ent.Owner)
                continue;

            _delivered.RemoveAt(i);
            _sightings.Add((receiver, args.Hostile));
        }

        if (args.Reached > 0)
            _sent.Add((ent.Owner, args.Hostile));
    }

    /// <summary>The crew headset the crewman wears, if it is on and tuned to the crew intercom.</summary>
    private EntityUid? Headset(EntityUid uid)
    {
        return _inventory.TryGetSlotEntity(uid, "ears", out var headset)
            && TryComp<HeadsetComponent>(headset, out var radio) && radio.Enabled
            && HasComp<WGCrewRadioComponent>(headset)
            && TryComp<ActiveRadioComponent>(headset, out var active) && active.Channels.Contains(Intercom)
                ? headset
                : null;
    }

    /// <summary>
    /// Says a witnessed contact or incident over the crew intercom, which the crewmates who hear it pass to their radio
    /// operator and security. One line goes out per crew, kind and subject every ten seconds; true when this call sent
    /// it or an earlier witness already had, false when this crewman could not.
    /// </summary>
    public bool Report(EntityUid sender, EntityUid target, WGRadioLine? incident = null)
    {
        return Say(sender, target, incident, forward: true);
    }

    /// <summary>
    /// The intercom line itself. Only <paramref name="forward"/> lines are passed on by their hearers; a numob report's
    /// line is not, as numob's delivery already told them.
    /// </summary>
    private bool Say(EntityUid sender, EntityUid target, WGRadioLine? incident, bool forward)
    {
        if (!TryComp<WGCrewComponent>(sender, out var crew) || !crew.ShareAlerts || !_mobs.IsAlive(sender)
            || incident == null && (_timing.CurTime < crew.NextReport
                || !EntityManager.System<WGCrewSecuritySystem>().IsBoardingCandidate(target))
            || Headset(sender) is not { } headset)
            return false;
        // A crew that doesn't call for help keeps its losses off the air.
        if (!crew.CallsForHelp && incident is WGRadioLine.CaptainDown or WGRadioLine.HelmDown)
            return false;
        var now = _timing.CurTime;
        PruneIncidents(now);
        var key = (HomeGrid(sender, crew), crew.Group, incident, target);
        if (_incidents.TryGetValue(key, out var until) && now < until)
            return true;
        _incidents[key] = now + TimeSpan.FromSeconds(10);
        crew.NextReport = now + TimeSpan.FromSeconds(10);
        var previous = _report;
        _report = null;
        if (forward)
            _report = (sender, target, headset, incident);
        try
        {
            // Such a crew passes an attack on as a plain contact, never as a cry of hostile fire.
            var line = incident switch
            {
                WGRadioLine.Mayday when crew.CallsForHelp => "wg-crew-radio-contact-under-fire",
                WGRadioLine.CaptainDown or WGRadioLine.HelmDown => "wg-crew-radio-contact-down",
                _ => "wg-crew-radio-contact",
            };
            _radio.SendRadioMessage(sender, Loc.GetString(line, ("target", Name(target))), Intercom, headset);
        }
        finally
        {
            _report = previous;
        }
        return true;
    }

    private EntityUid HomeGrid(EntityUid uid, WGCrewComponent crew) => crew.Post?.EntityId ?? Transform(uid).GridUid ?? EntityUid.Invalid;

    /// <summary>Drops lapsed one-line-per-subject records once enough have piled up.</summary>
    private void PruneIncidents(TimeSpan now)
    {
        if (_incidents.Count < 64)
            return;

        _stale.Clear();
        foreach (var (key, until) in _incidents)
        {
            if (until <= now)
                _stale.Add(key);
        }

        foreach (var key in _stale)
            _incidents.Remove(key);
    }

    /// <summary>
    /// Passes this tick's numob reports to their receivers' security, and has their senders say their lines: the one
    /// radio message per report.
    /// </summary>
    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        _delivered.Clear();
        if (_sightings.Count > 0)
        {
            var security = EntityManager.System<WGCrewSecuritySystem>();
            foreach (var (receiver, hostile) in _sightings)
            {
                if (!TerminatingOrDeleted(receiver) && !TerminatingOrDeleted(hostile))
                    security.ReceiveSighting(receiver, hostile);
            }

            _sightings.Clear();
        }

        if (_sent.Count == 0)
            return;

        foreach (var (sender, hostile) in _sent)
        {
            if (!TerminatingOrDeleted(sender) && !TerminatingOrDeleted(hostile))
                Say(sender, hostile, null, forward: false);
        }

        _sent.Clear();
    }

    private void OnReceive(Entity<WGCrewRadioComponent> ent, ref RadioReceiveEvent args)
    {
        if (_report is not { } report || args.MessageSource != report.Sender || args.RadioSource != report.Radio
            || args.Channel.ID != Intercom
            || !TryComp<HeadsetComponent>(ent, out var receiver) || !receiver.Enabled
            || !TryComp<WGCrewComponent>(report.Sender, out var sender))
            return;
        var wearer = Transform(ent).ParentUid;
        if (!TryComp<WGCrewComponent>(wearer, out var crew) || !crew.ShareAlerts || !_mobs.IsAlive(wearer)
            || crew.Group != sender.Group
            || HomeGrid(wearer, crew) != HomeGrid(report.Sender, sender)
            || !_inventory.TryGetSlotEntity(wearer, "ears", out var equipped) || equipped != ent.Owner)
            return;
        if (report.Incident is { } incident)
            EntityManager.System<WGRadioOperatorSystem>().ReceiveIncident(wearer, report.Target, incident);
        if (report.Incident is WGRadioLine.CaptainDown or WGRadioLine.HelmDown)
            return;
        // What the listener's senses make of the hostile is numob's; the crew's boarding rule still hears of it.
        EntityManager.System<WGCrewSecuritySystem>().ReceiveSighting(wearer, report.Target);
    }
}
