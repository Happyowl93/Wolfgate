using Content.Shared._WG.InnateOrgans;

namespace Content.Server.Radiation.Systems;

public sealed partial class GeigerSystem
{
    [Dependency] private SharedTransformSystem _wgTransform = default!;

    /// <summary>What a counter reads near someone who sets it off: enough to click slowly.</summary>
    private const float WgNoiseRads = 0.5f;

    private const float WgNoiseRange = 2f;

    private readonly List<EntityUid> _wgNoisy = new();

    /// <summary>Finds everyone who sets counters off, once for all counters.</summary>
    private void WgFindNoisy()
    {
        _wgNoisy.Clear();
        var query = EntityQueryEnumerator<WGGeigerNoiseComponent>();
        while (query.MoveNext(out var uid, out _))
        {
            _wgNoisy.Add(uid);
        }
    }

    /// <summary>What a counter shows: the radiation it gets, or the noise of someone near it if that is more.</summary>
    private float WgReading(EntityUid counter, float rads)
    {
        if (rads >= WgNoiseRads)
            return rads;

        foreach (var uid in _wgNoisy)
        {
            var there = _wgTransform.GetMapCoordinates(uid);
            if (there.InRange(_wgTransform.GetMapCoordinates(counter), WgNoiseRange))
                return WgNoiseRads;
        }

        return rads;
    }
}
