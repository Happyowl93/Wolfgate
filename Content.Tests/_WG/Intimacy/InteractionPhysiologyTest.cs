using Content.Server._WG.Genitals;
using Content.Shared._WG.Genitals.Profile;
using Content.Shared._WG.Intimacy;
using Moq;
using NUnit.Framework;
using Robust.Shared.Log;

namespace Content.Tests._WG.Intimacy;

/// <summary>Profile migration and bounds for private interaction preferences.</summary>
[TestFixture]
public sealed class InteractionPhysiologyTest
{
    [Test]
    public void PreferencesSurviveStorageAndEdits()
    {
        var log = new Mock<ISawmill>().Object;
        var settings = new InteractionPhysiology(55, 13, 30, 8, 24, InteractionIntensity.Gentle, 12);
        var original = GenitalProfile.Empty;
        var edited = original.WithPhysiology(settings);
        Assert.That(original.MemberwiseEquals(edited), Is.False);
        var saved = edited.Clone().WithKnotting(true, true);
        var restored = GenitalProfileJson.Deserialize(GenitalProfileJson.Serialize(saved), log, 1);
        Assert.That(restored?.Physiology, Is.EqualTo(settings));
        Assert.That(GenitalProfileJson.Deserialize("{}", log, 2)?.Physiology, Is.EqualTo(new InteractionPhysiology()));
        Assert.That(original.Physiology, Is.EqualTo(new InteractionPhysiology()));
    }

    [Test]
    public void OutOfRangePreferencesAreBounded()
    {
        var invalid = new InteractionPhysiology(999, -5, 400, -1, 200, (InteractionIntensity) 255, 400);
        Assert.That(GenitalProfile.Empty.WithPhysiology(invalid).Physiology,
            Is.EqualTo(new InteractionPhysiology(200, 0, 120, 0, 100, InteractionIntensity.Normal, 300)));
    }
}
