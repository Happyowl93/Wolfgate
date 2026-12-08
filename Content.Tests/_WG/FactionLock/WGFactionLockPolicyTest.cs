#nullable enable

using Content.Shared._WG.FactionLock;
using NUnit.Framework;

namespace Content.Tests._WG.FactionLock;

[TestFixture]
public sealed class WGFactionLockPolicyTest
{
    [TestCase(null, true, true, null)]
    [TestCase("", true, true, null)]
    [TestCase("None", true, true, null)]
    [TestCase("Colonial", false, true, null)]
    [TestCase("MMC", false, true, null)]
    [TestCase("TSF", false, false, "TSF")]
    [TestCase("TSFCivilian", false, false, "TSF")]
    [TestCase("TSFHighComm", false, false, "TSF")]
    [TestCase("PDV", false, false, "PDV")]
    [TestCase("PDVCivilian", false, false, "PDV")]
    [TestCase("TheViperGroup", false, false, "TheViperGroup")]
    [TestCase("USSP", false, false, "USSP")]
    [TestCase("WGAsf", false, false, "WGAsf")]
    [TestCase("WGUnderground", false, false, "WGUnderground")]
    public void ClassifiesAssignedCompanies(string? assignedCompany, bool vagrant, bool civilian, string? lockedFaction)
    {
        Assert.Multiple(() =>
        {
            Assert.That(WGFactionLockPolicy.IsVagrant(assignedCompany), Is.EqualTo(vagrant));
            Assert.That(WGFactionLockPolicy.IsCivilian(assignedCompany), Is.EqualTo(civilian));
            Assert.That(WGFactionLockPolicy.LockedFactionOf(assignedCompany), Is.EqualTo(lockedFaction));
        });
    }

    [Test]
    public void LockedCharacterCanHopToSameFactionAndCiviliansOnly()
    {
        Assert.Multiple(() =>
        {
            Assert.That(WGFactionLockPolicy.IsAllowed("TSF", "TSF"), Is.True);
            Assert.That(WGFactionLockPolicy.IsAllowed("TSF", "TSFCivilian"), Is.True);
            Assert.That(WGFactionLockPolicy.IsAllowed("TSF", "None"), Is.True);
            Assert.That(WGFactionLockPolicy.IsAllowed("TSF", "Colonial"), Is.True);
            Assert.That(WGFactionLockPolicy.IsAllowed("TSF", "MMC"), Is.True);

            Assert.That(WGFactionLockPolicy.IsAllowed("TSF", "PDV"), Is.False);
            Assert.That(WGFactionLockPolicy.IsAllowed("TSF", "PDVCivilian"), Is.False);
            Assert.That(WGFactionLockPolicy.IsAllowed("TSF", "TheViperGroup"), Is.False);
            Assert.That(WGFactionLockPolicy.IsAllowed("TSF", "USSP"), Is.False);
            Assert.That(WGFactionLockPolicy.IsAllowed("TSF", "WGAsf"), Is.False);
            Assert.That(WGFactionLockPolicy.IsAllowed("TSF", "WGUnderground"), Is.False);

            Assert.That(WGFactionLockPolicy.IsAllowed(null, "PDV"), Is.True);
            Assert.That(WGFactionLockPolicy.IsAllowed("", "WGAsf"), Is.True);
        });
    }
}
