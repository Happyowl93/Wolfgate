#nullable enable
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Content.IntegrationTests.Tests._WG.GroundCover;
using Content.Server._WG.Numob;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Damage.Systems;
using Content.Shared.NPC;
using Content.Server.NPC.HTN;
using Content.Shared.Atmos;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Systems;
using Prometheus;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._WG.Numob;

/// <summary>
/// Not a check: spawns armed numob humanoids on an open deck, either idle or as two sides in a gunfight, with a player
/// standing by so they stay awake, and prints what the tick, the numob systems and the NPC systems cost per
/// tick. Run by hand when weighing numob's cost. Its cases run one at a time: the system timings are process-wide.
/// </summary>
[TestFixture, Explicit, NonParallelizable]
public sealed class NumobLoadProfileTest
{
    // An NF mercenary, whose kit is a pistol with magazines.
    private const string Mob = "MobMercenarySoldierPistol";
    private const int Width = 50;
    private const int Height = 30;
    private const int WarmTicks = 150;
    private const int MeasureTicks = 300;

    [TestCase(0, false)]
    [TestCase(25, false)]
    [TestCase(50, false)]
    [TestCase(100, false)]
    [TestCase(25, true)]
    [TestCase(50, true)]
    [TestCase(100, true)]
    public async Task ProfileMobs(int count, bool fight)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var entMan = server.EntMan;
        var map = await pair.CreateTestMap();
        var mobs = new List<EntityUid>();

        await server.WaitPost(() =>
        {
            server.System<AtmosphereSystem>().SetMapAtmosphere(map.MapUid, false, GroundCoverTest.Air(Atmospherics.T20C));
            var tiles = new List<(Vector2i, Tile)>();
            for (var x = -Width / 2; x < Width / 2; x++)
            {
                for (var y = -Height / 2; y < Height / 2; y++)
                {
                    tiles.Add((new Vector2i(x, y), map.Tile.Tile));
                }
            }

            server.System<SharedMapSystem>().SetTiles(map.Grid, map.Grid.Comp, tiles);

            // NPCs with no living player within npc.player_pause_distance sleep, and a ghost doesn't count. The player
            // stands at the top edge with no faction, so no mob takes him for a hostile.
            var factions = server.System<NpcFactionSystem>();
            var godmode = server.System<GodmodeSystem>();
            var player = entMan.SpawnEntity("MobHuman", new EntityCoordinates(map.Grid, new Vector2(0.5f, Height / 2 - 1.5f)));
            factions.ClearFactions(player);
            godmode.EnableGodmode(player);
            server.PlayerMan.SetAttachedEntity(pair.Player!, player);

            // Two blocks five abreast, 16 tiles apart: in sight of each other when they fight.
            for (var i = 0; i < count; i++)
            {
                var side = i % 2;
                var rank = i / 2;
                var tile = new Vector2(side == 0 ? -8 - rank % 5 : 8 + rank % 5, rank / 5 * 2 - Height / 2 + 2);
                var mob = entMan.SpawnEntity(Mob, new EntityCoordinates(map.Grid, tile + new Vector2(0.5f, 0.5f)));
                entMan.AddComponent<NumobComponent>(mob);
                if (fight)
                {
                    // Neither side dies, so the fight lasts the whole measurement.
                    factions.ClearFactions(mob);
                    factions.AddFaction(mob, side == 0 ? "NanoTrasen" : "Syndicate");
                    godmode.EnableGodmode(mob);
                }

                mobs.Add(mob);
            }
        });

        await server.WaitRunTicks(WarmTicks);

        var systems = server.ResolveDependency<IEntitySystemManager>();
        var histogram = (Histogram) typeof(EntitySystemManager)
            .GetField("_tickUsageHistogram", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        var types = systems.GetEntitySystemTypes().GroupBy(t => t.Name).ToDictionary(g => g.Key, g => g.First());
        var before = types.Keys.ToDictionary(n => n, n => histogram.WithLabels(n).Sum);

        // How many mobs wait on a plan and how many see a hostile, sampled through the measurement.
        var planning = 0;
        var engaged = 0;
        var awake = 0;
        var planned = 0;
        var samples = 0;
        void Sample()
        {
            samples++;
            foreach (var mob in mobs)
            {
                if (entMan.TryGetComponent<HTNComponent>(mob, out var htn) && htn.PlanningJob != null)
                    planning++;
                if (entMan.TryGetComponent<MobSensesComponent>(mob, out var senses) && senses.Hostile != null)
                    engaged++;
                if (entMan.HasComponent<ActiveNPCComponent>(mob))
                    awake++;
                if (htn?.Plan != null)
                    planned++;
            }
        }

        systems.MetricsEnabled = true;
        var wall = Stopwatch.StartNew();
        for (var tick = 0; tick < MeasureTicks; tick += 30)
        {
            await server.WaitRunTicks(30);
            await server.WaitPost(Sample);
        }

        wall.Stop();
        systems.MetricsEnabled = false;

        var spent = types.Keys.ToDictionary(n => n, n => (histogram.WithLabels(n).Sum - before[n]) / MeasureTicks * 1000);
        bool Numob(string name) => types[name].Namespace?.StartsWith("Content.Server._WG.Numob") == true;
        bool Npc(string name) => types[name].Namespace?.StartsWith("Content.Server.NPC") == true;
        var alive = 0;
        await server.WaitPost(() => alive = mobs.Count(m => entMan.EntityExists(m) && server.System<MobStateSystem>().IsAlive(m)));

        TestContext.Out.WriteLine($"{count} mobs, {(fight ? "fighting" : "idle")}, {MeasureTicks} ticks at {server.Timing.TickRate} tps, {alive} alive");
        if (count > 0)
            TestContext.Out.WriteLine($"  awake {awake / (double) samples / count * 100:F0}%, holding a plan {planned / (double) samples / count * 100:F0}%");

        TestContext.Out.WriteLine($"  tick (wall)    {wall.Elapsed.TotalMilliseconds / MeasureTicks,8:F3} ms");
        TestContext.Out.WriteLine($"  all systems    {spent.Values.Sum(),8:F3} ms");
        TestContext.Out.WriteLine($"  numob systems  {spent.Where(p => Numob(p.Key)).Sum(p => p.Value),8:F3} ms");
        TestContext.Out.WriteLine($"  NPC systems    {spent.Where(p => Npc(p.Key)).Sum(p => p.Value),8:F3} ms (HTN planning and operators run in NPCSystem)");
        TestContext.Out.WriteLine($"  waiting on a plan {(samples > 0 && count > 0 ? planning / (double) samples / count * 100 : 0),5:F1}% of mobs, seeing a hostile {(samples > 0 && count > 0 ? engaged / (double) samples / count * 100 : 0),5:F1}%");
        foreach (var (name, ms) in spent.Where(p => Numob(p.Key) || Npc(p.Key)).OrderByDescending(p => p.Value).Take(14))
        {
            TestContext.Out.WriteLine($"    {name,-32} {ms,8:F3} ms");
        }

        TestContext.Out.WriteLine("  Top systems overall:");
        foreach (var (name, ms) in spent.OrderByDescending(p => p.Value).Take(10))
        {
            TestContext.Out.WriteLine($"    {name,-32} {ms,8:F3} ms");
        }

        await server.WaitPost(() =>
        {
            foreach (var mob in mobs)
            {
                entMan.DeleteEntity(mob);
            }
        });

        await pair.CleanReturnAsync();
    }
}
