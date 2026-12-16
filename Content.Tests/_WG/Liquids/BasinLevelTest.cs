using Content.Shared._WG.Liquids;
using Content.Shared.FixedPoint;
using NUnit.Framework;

namespace Content.Tests._WG.Liquids;

/// <summary>Checks waterline height on flat and stepped beds, including a fractional last unit.</summary>
[TestFixture]
public sealed class BasinLevelTest
{
    [TestCase(0, -1f)]
    [TestCase(250, -0.75f)]
    [TestCase(500, -0.5f)]
    [TestCase(1000, -0.25f)]
    [TestCase(1500, 0f)]
    [TestCase(2000, 0f)]
    public void Stepped(int volume, float expected)
    {
        Assert.That(WGBasinLevel.Surface(new[] { 1000, 500 }, FixedPoint2.New(volume)),
            Is.EqualTo(expected).Within(0.000001));
    }

    [Test]
    public void Flat()
    {
        Assert.That(WGBasinLevel.Surface(new[] { 1000, 1000, 1000 }, FixedPoint2.FromCents(1)),
            Is.EqualTo(-0.999996667f).Within(0.0000001));
    }
}
