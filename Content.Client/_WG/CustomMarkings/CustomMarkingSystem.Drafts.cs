using Content.Shared._WG.CustomMarkings;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;

namespace Content.Client._WG.CustomMarkings;

// Markings being drawn and not saved, for the character studio's dolls to wear. Each lives under a key only this
// client knows, loaded outside the resource cache, which can't drop what it loaded, so forgetting one frees it.
public sealed partial class CustomMarkingSystem
{
    private const string DraftPrefix = "draft-";

    /// <summary>The drafts here, each with the names of the sprites cut from it.</summary>
    private readonly Dictionary<string, List<string>> _drafts = new();

    private int _draftCount;

    /// <summary>Keeps art under a new key, to be worn like a hash. Null when it can't be drawn.</summary>
    public string? RegisterDraft(CustomMarkingArt art)
    {
        var key = $"{DraftPrefix}{++_draftCount}";
        Store(key, art.ToPng(), art.GetFrameTimes(), art.Erase, art.PingPongs, art.HasGlow() ? art.Glow : null);
        if (LoadDraft(key) is not { } rsi)
        {
            _resources.Remove(key);
            return null;
        }

        _drafts[key] = new List<string>();
        _art[key] = rsi;
        return key;
    }

    /// <summary>Forgets a draft and everything made from it.</summary>
    public void ForgetDraft(string key)
    {
        if (!_drafts.Remove(key, out var made))
            return;

        _art.Remove(key);
        _decoded.Remove(key);
        _eraseMasks.Remove(key);
        _resources.Remove(key);
        foreach (var name in made)
        {
            _resources.Remove(name);
        }

        var prefix = $"{key}|";
        foreach (var cut in new List<string>(_cut.Keys))
        {
            if (cut.StartsWith(prefix))
                _cut.Remove(cut);
        }
    }

    private RSI? LoadDraft(string name)
    {
        try
        {
            var resource = new RSIResource();
            resource.Load(IoCManager.Instance!, CustomMarkingResources.PathFor(name));
            return resource.RSI;
        }
        catch (Exception e)
        {
            Log.Error($"Custom marking draft {name} didn't load: {e.Message}");
            return null;
        }
    }
}
