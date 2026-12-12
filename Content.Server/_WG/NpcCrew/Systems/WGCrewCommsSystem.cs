using Content.Shared._WG.NpcCrew;
using System.Linq;
using Content.Server._WG.NpcCrew.Components;
using Content.Server._WG.Numob;
using Content.Server.Radio;
using Content.Server.Radio.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Mobs.Systems;
using Content.Shared.Radio.Components;
using Robust.Shared.Timing;

namespace Content.Server._WG.NpcCrew.Systems;

/// <summary>Shares sightings only with crew whose equipped radios actually receive the report.</summary>
public sealed partial class WGCrewCommsSystem : EntitySystem
{
    [Dependency] private RadioSystem _radio = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private MobStateSystem _mobs = default!;
    [Dependency] private NumobSystem _numob = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    private (EntityUid Sender, EntityUid Target, EntityUid Radio, WGRadioLine? Incident)? _report;
    private readonly Dictionary<(EntityUid Grid, string Group, WGRadioLine? Kind, EntityUid Subject), TimeSpan> _incidents = new();
    private readonly List<EntityUid> _stale = new();
    private TimeSpan _nextPrune;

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
    }

    /// <summary>A numob radio report reaches a crewman only through a working headset on the crew intercom.</summary>
    private void OnDeliver(Entity<WGCrewComponent> ent, ref MobCommsDeliverEvent args)
    {
        if (args.Kind == MobCommsKind.Radio && !Hears(ent))
            args.Cancelled = true;
    }

    /// <summary>Whether the crewman wears a crew headset that is on and tuned to the crew intercom.</summary>
    private bool Hears(EntityUid uid)
    {
        return _inventory.TryGetSlotEntity(uid, "ears", out var headset)
            && TryComp<HeadsetComponent>(headset, out var receiver) && receiver.Enabled
            && HasComp<WGCrewRadioComponent>(headset)
            && TryComp<ActiveRadioComponent>(headset, out var active) && active.Channels.Contains(Intercom);
    }

    /// <summary>Whether a recent sighting reached this crew member over radio.</summary>
    public bool Knows(EntityUid uid, EntityUid target) => TryComp<WGCrewComponent>(uid, out var crew)
        && crew.RadioSightings.TryGetValue(target, out var until) && _timing.CurTime < until;

    /// <summary>
    /// Relays a witnessed contact or incident over the crew intercom. One line goes out per crew, kind and subject every ten
    /// seconds; true when this call sent it or an earlier witness already had, false when this crewman could not.
    /// </summary>
    public bool Report(EntityUid sender, EntityUid target, WGRadioLine? incident = null)
    {
        if (!TryComp<WGCrewComponent>(sender, out var crew) || !crew.ShareAlerts || !_mobs.IsAlive(sender)
            || incident == null && (_timing.CurTime < crew.NextReport
                || !EntityManager.System<WGCrewSecuritySystem>().IsBoardingCandidate(target))
            || !_inventory.TryGetSlotEntity(sender, "ears", out var headset)
            || !TryComp<HeadsetComponent>(headset, out var transmitter) || !transmitter.Enabled
            || !HasComp<WGCrewRadioComponent>(headset) || !TryComp<ActiveRadioComponent>(headset, out var active)
            || !active.Channels.Contains(Intercom))
            return false;
        // A crew that doesn't call for help keeps its losses off the air.
        if (!crew.CallsForHelp && incident is WGRadioLine.CaptainDown or WGRadioLine.HelmDown)
            return false;
        var key = (HomeGrid(sender, crew), crew.Group, incident, target);
        if (_incidents.TryGetValue(key, out var until) && _timing.CurTime < until)
            return true;
        _incidents[key] = _timing.CurTime + TimeSpan.FromSeconds(10);
        crew.NextReport = _timing.CurTime + TimeSpan.FromSeconds(10);
        var previous = _report;
        _report = (sender, target, headset.Value, incident);
        try
        {
            // Such a crew passes an attack on as a plain contact, never as a cry of hostile fire.
            var line = incident switch
            {
                WGRadioLine.Mayday when crew.CallsForHelp => "wg-crew-radio-contact-under-fire",
                WGRadioLine.CaptainDown or WGRadioLine.HelmDown => "wg-crew-radio-contact-down",
                _ => "wg-crew-radio-contact",
            };
            _radio.SendRadioMessage(sender, Loc.GetString(line, ("target", Name(target))), Intercom, headset.Value);
        }
        finally
        {
            _report = previous;
        }
        return true;
    }

    private EntityUid HomeGrid(EntityUid uid, WGCrewComponent crew) => crew.Post?.EntityId ?? Transform(uid).GridUid ?? EntityUid.Invalid;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = _timing.CurTime;
        if (now < _nextPrune)
            return;
        _nextPrune = now + TimeSpan.FromSeconds(1);
        foreach (var key in _incidents.Where(entry => entry.Value <= now).Select(entry => entry.Key).ToArray())
            _incidents.Remove(key);
        var query = EntityQueryEnumerator<WGCrewComponent>();
        while (query.MoveNext(out _, out var crew))
        {
            if (crew.RadioSightings.Count == 0)
            {
                crew.RadioSightingsAt.Clear();
                continue;
            }
            _stale.Clear();
            foreach (var (seen, until) in crew.RadioSightings)
            {
                if (now >= until || TerminatingOrDeleted(seen))
                    _stale.Add(seen);
            }
            foreach (var seen in crew.RadioSightingsAt.Keys)
            {
                if (!crew.RadioSightings.ContainsKey(seen))
                    _stale.Add(seen);
            }
            foreach (var seen in _stale)
            {
                crew.RadioSightings.Remove(seen);
                crew.RadioSightingsAt.Remove(seen);
            }
        }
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
        crew.RadioSightings[report.Target] = _timing.CurTime + TimeSpan.FromSeconds(30);
        // Where the report placed it: the listener knows it there, not wherever it goes after.
        crew.RadioSightingsAt[report.Target] = (_numob.Anchor(_transform.GetMapCoordinates(report.Target)), _timing.CurTime);
        EntityManager.System<WGCrewSecuritySystem>().ReceiveSighting(wearer, report.Target);
    }
}
