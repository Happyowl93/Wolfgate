using Robust.Client.Graphics;

namespace Content.Client.Clickable;

internal sealed partial class ClickMapManager
{
    /// <summary>Drops the click map of an RSI that is no longer drawn, such as an evicted custom body.</summary>
    public void Forget(RSI rsi)
    {
        if (!_rsiMaps.Remove(rsi))
            return;

        var stale = new List<(RSI, RSI.StateId, Robust.Shared.Graphics.RSI.RsiDirection, int)>();
        foreach (var key in _opaqueFrames.Keys)
        {
            if (key.Item1 == rsi)
                stale.Add(key);
        }

        foreach (var key in stale)
        {
            _opaqueFrames.Remove(key);
        }
    }
}
