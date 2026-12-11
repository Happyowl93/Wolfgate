using System.Collections.Generic;
using System.Linq;
using Content.Server._WG.Numob;
using Content.Server._WG.Numob.HTN.Preconditions;
using Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Points;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.Preconditions;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._WG.Numob;

/// <summary>Every job node in the trees names a job some system registers, and only steps that job has.</summary>
[TestFixture]
[TestOf(typeof(MobJobSystem))]
public sealed class MobJobTest
{
    [Test]
    public async Task JobNodesNameRealJobsTest()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;

        await server.WaitAssertion(() =>
        {
            var jobs = server.EntMan.System<MobJobSystem>();
            var protos = server.ResolveDependency<IPrototypeManager>();
            var problems = new List<string>();
            var used = new HashSet<string>();

            void CheckJob(string compound, string job, IEnumerable<string> stages)
            {
                used.Add(job);
                if (!jobs.TryGet(job, out var registered))
                {
                    problems.Add($"{compound}: no system registers the job {job}");
                    return;
                }

                foreach (var stage in stages.Where(s => !registered.Stages.Contains(s)))
                    problems.Add($"{compound}: the {job} job has no step {stage}");
            }

            void CheckPreconditions(string compound, IEnumerable<HTNPrecondition> preconditions)
            {
                foreach (var precondition in preconditions.OfType<MobJobPrecondition>())
                    CheckJob(compound, precondition.Job, precondition.Stages);
            }

            foreach (var compound in protos.EnumeratePrototypes<HTNCompoundPrototype>())
            {
                foreach (var branch in compound.Branches)
                {
                    CheckPreconditions(compound.ID, branch.Preconditions);
                    foreach (var task in branch.Tasks.OfType<HTNPrimitiveTask>())
                    {
                        CheckPreconditions(compound.ID, task.Preconditions);
                        if (task.Operator is MobPickJobGoalOperator pick)
                            CheckJob(compound.ID, pick.Job, []);
                    }
                }
            }

            Assert.Multiple(() =>
            {
                Assert.That(problems, Is.Empty);
                Assert.That(jobs.Jobs.Keys, Is.SupersetOf(used));
                Assert.That(used, Is.Not.Empty, "no tree uses a job node");
            });
        });

        await pair.CleanReturnAsync();
    }
}
