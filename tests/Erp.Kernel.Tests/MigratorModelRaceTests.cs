using Erp.Kernel.Data;
using Erp.Modules.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Kernel.Tests;

/// <summary>
/// The migrator's design-time model race (p10's first integration verify, 2026-12-08: both
/// TenantExportFailureTests failed in BrokenStorageFixture.InitializeAsync, inside
/// DatabaseMigrator.MigrateAsync -> Migrator.HasPendingModelChanges, with 'The model must be
/// finalized and its runtime dependencies must be initialized before GetRelationalModel can be
/// used'). Owner contexts of one type share one cached design-time model in a process, and EF Core
/// builds its relational model on first use without a guard. Each round here starts from a fresh
/// EF service provider (so a fresh, never-used design-time model) and lets many contexts reach the
/// model at the same moment, the way parallel test fixtures do, through the migrator's preparation.
/// No database is needed: the model is built from the context alone.
///
/// The race itself cannot be forced from outside EF Core: a thread loses only when it is paused
/// between its two reads (built model, then factory) exactly while another finishes the build.
/// The cause is read from EF Core 10.0.12's own code (docs/decisions/p00-foundation-round-27-two-e2e-workers-and-migrator-race.md);
/// this test holds the migrator's preparation to giving every context the one relational model.
/// </summary>
public sealed class MigratorModelRaceTests
{
    private const int Rounds = 40;
    private const int Contexts = 12;

    private static TContext NewContext<TContext>(IServiceProvider efServices, Func<DbContextOptions<TContext>, TContext> create)
        where TContext : DbContext
    {
        var options = new DbContextOptionsBuilder<TContext>()
            .UseNpgsql("Host=127.0.0.1;Port=1;Database=none;Username=none;Password=none")
            .UseInternalServiceProvider(efServices)
            .Options;
        return create(options);
    }

    private static async Task<List<Exception>> RaceAsync<TContext>(Func<DbContextOptions<TContext>, TContext> create, Action<DbContext> firstUse)
        where TContext : DbContext
    {
        var failures = new List<Exception>();
        for (var round = 0; round < Rounds; round++)
        {
            var efServices = new ServiceCollection().AddEntityFrameworkNpgsql().BuildServiceProvider();
            var contexts = Enumerable.Range(0, Contexts).Select(_ => NewContext(efServices, create)).ToList();
            // Every context's design-time model is the one shared model of this provider.
            var shared = contexts[0].GetService<IDesignTimeModel>().Model;
            Assert.All(contexts, c => Assert.Same(shared, c.GetService<IDesignTimeModel>().Model));
            using var start = new Barrier(Contexts);
            var tasks = contexts.Select(context => Task.Factory.StartNew(() =>
            {
                start.SignalAndWait();
                // Arrivals spread over the build (about 30 ms on this machine), as fixtures arrive.
                Thread.SpinWait(Random.Shared.Next(0, 200_000));
                firstUse(context);
                // What Migrator.HasPendingModelChanges reads next, on every context.
                return context.GetService<IDesignTimeModel>().Model.GetRelationalModel();
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToList();
            try
            {
                await Task.WhenAll(tasks);
            }
            catch
            {
                // Collected below, task by task.
            }
            lock (failures)
            {
                failures.AddRange(tasks.Where(t => t.IsFaulted).Select(t => t.Exception!.GetBaseException()));
            }
            Assert.All(tasks.Where(t => t.IsCompletedSuccessfully), t => Assert.Same(tasks.First(x => x.IsCompletedSuccessfully).Result, t.Result));
            foreach (var context in contexts)
            {
                await context.DisposeAsync();
            }
            await efServices.DisposeAsync();
        }
        return failures;
    }

    [Fact]
    public async Task Many_owner_contexts_reaching_a_fresh_design_time_model_at_once_all_get_its_relational_model()
    {
        var kernel = await RaceAsync<KernelDbContext>(options => new KernelDbContext(options), DatabaseMigrator.PrepareDesignTimeModel);
        Assert.Empty(kernel);
        var identity = await RaceAsync<IdentityDbContext>(options => new IdentityDbContext(options), DatabaseMigrator.PrepareDesignTimeModel);
        Assert.Empty(identity);
    }
}
