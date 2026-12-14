using System.Linq;
using Content.Shared._WG.VgContracts;
using NUnit.Framework;

namespace Content.Tests._WG.VgContracts;

[TestFixture]
[TestOf(typeof(WGVgContractRules))]
public sealed class WGVgContractRulesTest
{
    private static readonly int[] Sums = { 0, 1, 2, 5, 999, 1_000, 1_001, 3_001, 4_999_999, WGVgContractRules.MaxPrice };

    /// <summary>However a sum divides, the shares are whole, within one of each other, and add to it exactly.</summary>
    [Test]
    public void SharesAddToTheSumExactly()
    {
        foreach (var total in Sums)
        {
            for (var count = 1; count <= WGVgContractRules.MaxTargets; count++)
            {
                var shares = Enumerable.Range(0, count).Select(i => WGVgContractRules.Share(total, i, count)).ToList();
                Assert.Multiple(() =>
                {
                    Assert.That(shares.Sum(), Is.EqualTo(total), $"{total} over {count}");
                    Assert.That(shares.Max() - shares.Min(), Is.LessThanOrEqualTo(1), $"{total} over {count}");
                    Assert.That(shares.Min(), Is.GreaterThanOrEqualTo(0), $"{total} over {count}");
                });
            }
        }
    }

    [Test]
    public void AShareOutsideTheListIsNothing()
    {
        Assert.Multiple(() =>
        {
            Assert.That(WGVgContractRules.Share(1_000, -1, 3), Is.Zero);
            Assert.That(WGVgContractRules.Share(1_000, 3, 3), Is.Zero);
            Assert.That(WGVgContractRules.Share(1_000, 0, 0), Is.Zero);
        });
    }

    /// <summary>Half of an odd price is the larger half first, and the two parts always make the price.</summary>
    [Test]
    public void ThePartPaidBeforeFollowsThePayMode()
    {
        Assert.Multiple(() =>
        {
            Assert.That(WGVgContractRules.Before(1_001, WGVgPayMode.Before), Is.EqualTo(1_001));
            Assert.That(WGVgContractRules.Before(1_001, WGVgPayMode.Half), Is.EqualTo(501));
            Assert.That(WGVgContractRules.Before(1_000, WGVgPayMode.Half), Is.EqualTo(500));
            Assert.That(WGVgContractRules.Before(1_001, WGVgPayMode.After), Is.Zero);
            Assert.That(WGVgContractRules.Before(WGVgContractRules.MaxPrice, WGVgPayMode.Half), Is.EqualTo(WGVgContractRules.MaxPrice / 2));
        });
    }
}
