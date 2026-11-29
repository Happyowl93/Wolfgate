using System.Linq;
using Content.Server._WG.BodyRig;
using Content.Server.Database;

namespace Content.IntegrationTests.Tests._WG.BodyRig;

/// <summary>What a player's library takes, and what is kept of what they saved over.</summary>
[TestFixture]
[TestOf(typeof(BodyRigSystem))]
public sealed class BodyRigLibraryTest
{
    private static readonly byte[] Data = { 1 };

    private static string NewHash()
    {
        return (Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N")).ToLowerInvariant();
    }

    [Test]
    public async Task SavingOverIsFree()
    {
        await using var pair = await PoolManager.GetServerClient();
        var db = pair.Server.ResolveDependency<IServerDbManager>();
        var user = Guid.NewGuid();

        var first = NewHash();
        var made = await db.SaveBodyRigAsync(user, 0, "One", first, Data, 8, 1);
        Assert.That(made.Error, Is.Null);

        // A day's one new body is spent, but that one can be worked on for as long as it takes.
        Assert.That((await db.SaveBodyRigAsync(user, 0, "Two", NewHash(), Data, 8, 1)).Error, Is.EqualTo("wg-body-rig-error-daily"));
        var worn = NewHash();
        var second = NewHash();
        for (var i = 0; i < 20; i++)
        {
            var hash = i == 0 ? worn : i == 1 ? second : NewHash();
            var saved = await db.SaveBodyRigAsync(user, made.Entry!.Id, "One", hash, Data, 8, 1, worn: new[] { worn });
            Assert.That(saved.Error, Is.Null);
            Assert.That(saved.Entry!.BodyHash, Is.EqualTo(hash));
        }

        // What was saved over goes, but for the last few and what somebody has on.
        Assert.That(await db.GetBodyRigDataAsync(second), Is.Null, "An early version is still stored.");
        Assert.That(await db.GetBodyRigDataAsync(first), Is.Not.Null, "What counts towards the daily limit was deleted.");
        Assert.That(await db.GetBodyRigDataAsync(worn), Is.Not.Null, "A body worn in the round was deleted.");
        var entry = (await db.GetBodyRigsAsync(user)).Single();
        Assert.That(await db.GetBodyRigDataAsync(entry.BodyHash), Is.Not.Null);

        // Parts have a limit of their own, and neither becomes the other.
        Assert.That((await db.SaveBodyRigAsync(user, 0, "Part", NewHash(), Data, 1, part: true)).Error, Is.Null);
        Assert.That((await db.SaveBodyRigAsync(user, 0, "Part", NewHash(), Data, 1, part: true)).Error, Is.EqualTo("wg-body-rig-error-full-parts"));
        Assert.That((await db.SaveBodyRigAsync(user, entry.Id, "Part", NewHash(), Data, 8, part: true)).Error, Is.EqualTo("wg-body-rig-error-missing"));
        Assert.That((await db.SaveBodyRigAsync(user, 0, "Three", NewHash(), Data, 2)).Error, Is.Null);

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task SharedIsListedNewestFirst()
    {
        await using var pair = await PoolManager.GetServerClient();
        var db = pair.Server.ResolveDependency<IServerDbManager>();
        var user = Guid.NewGuid();
        var name = $"Shared {Guid.NewGuid().ToString("N")[..8]}";
        var hashes = new[] { NewHash(), NewHash(), NewHash() };
        var ids = new int[hashes.Length];
        for (var i = 0; i < hashes.Length; i++)
        {
            ids[i] = (await db.SaveBodyRigAsync(user, 0, name, hashes[i], Data, 8)).Entry!.Id;
            Assert.That(await db.SetBodyRigPublishedAsync(user, ids[i], true), Is.EqualTo(hashes[i]));
        }

        async Task<string[]> Listed(int skip = 0, bool part = false)
        {
            return (await db.GetSharedBodyRigsAsync(part, name.ToUpperInvariant(), skip, 2)).Select(row => row.Hash).ToArray();
        }

        Assert.That(await Listed(), Is.EqualTo(new[] { hashes[2], hashes[1] }));
        Assert.That(await Listed(2), Is.EqualTo(new[] { hashes[0] }));
        Assert.That(await Listed(0, true), Is.Empty);

        Assert.That(await db.SetBodyRigPublishedAsync(Guid.NewGuid(), ids[0], false), Is.Null, "Only its owner stops sharing it.");
        await db.SetBodyRigPublishedAsync(user, ids[2], false);
        await db.SetBodyRigBlockedAsync(hashes[1], true);
        Assert.That(await Listed(), Is.EqualTo(new[] { hashes[0] }));
        Assert.That(await db.SetBodyRigPublishedAsync(user, ids[1], true), Is.Null, "A blocked body isn't shared.");

        await pair.CleanReturnAsync();
    }
}
