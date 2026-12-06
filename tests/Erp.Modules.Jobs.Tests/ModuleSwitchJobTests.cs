using Erp.Modules.Jobs.Contracts;

namespace Erp.Modules.Jobs.Tests;

/// <summary>A module that is off for a workspace runs no job there (p17): its kinds of job cannot be queued, a job queued
/// while it was on waits untouched while it is off and runs when it is on again, and another workspace is not held back.</summary>
[Collection(JobsCollection.Name)]
public sealed class ModuleSwitchJobTests(JobsFixture fixture) : IAsyncLifetime
{
    public async ValueTask InitializeAsync() => await fixture.Runner.RunOnceAsync(500);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task A_job_of_a_module_that_is_off_cannot_be_queued_and_one_already_queued_waits_until_the_module_is_on()
    {
        var a = fixture.Env.TenantA;
        var b = fixture.Env.TenantB;
        try
        {
            // B has the demo module off: the kind of job does not exist for it.
            var refused = await Assert.ThrowsAsync<JobRequestException>(() => fixture.EnqueueAsync(b, "demo.digest"));
            Assert.Contains("not a registered kind of job", refused.Message);

            // A job queued while the module was on waits while it is off, and A's own job is not held back by B's switch.
            await fixture.SqlAsync("UPDATE platform.tenant_plans SET modules = '{demo}' WHERE tenant_id = @t", ("t", b.Id));
            var waiting = await fixture.EnqueueAsync(b, "demo.digest");
            var other = await fixture.EnqueueAsync(a, "demo.digest");
            await fixture.SqlAsync("UPDATE platform.tenant_plans SET modules = '{}' WHERE tenant_id = @t", ("t", b.Id));
            await fixture.Runner.RunOnceAsync();
            Assert.Equal("queued", (await fixture.StateAsync(waiting)).Status);
            Assert.Equal("succeeded", (await fixture.StateAsync(other)).Status);
            Assert.Equal(0, (await fixture.StateAsync(waiting)).Attempts);

            await fixture.SqlAsync("UPDATE platform.tenant_plans SET modules = '{demo}' WHERE tenant_id = @t", ("t", b.Id));
            await fixture.Runner.RunOnceAsync();
            Assert.Equal("succeeded", (await fixture.StateAsync(waiting)).Status);
        }
        finally
        {
            await fixture.SqlAsync("UPDATE platform.tenant_plans SET modules = '{}' WHERE tenant_id = @t", ("t", b.Id));
            // The jobs this test made leave with it: other tests of the workspace's job list expect its history as it was seeded.
            await fixture.SqlAsync("DELETE FROM jobs.jobs WHERE type = 'demo.digest'");
        }
    }

    [Fact]
    public async Task A_schedule_of_a_module_that_is_off_queues_nothing()
    {
        var b = fixture.Env.TenantB;
        try
        {
            await fixture.SqlAsync("""
                INSERT INTO jobs.schedules (id, tenant_id, name, type, cron, payload, is_enabled, next_run_at)
                VALUES (gen_random_uuid(), @t, 'Demo digest', 'demo.digest', '* * * * *', '{}'::jsonb, true, now() - interval '1 minute')
                """, ("t", b.Id));
            await fixture.Runner.RunOnceAsync();
            Assert.Equal(0, await fixture.ScalarAsync<long>("SELECT count(*) FROM jobs.jobs WHERE tenant_id = @t AND type = 'demo.digest'", ("t", b.Id)));
        }
        finally
        {
            await fixture.SqlAsync("DELETE FROM jobs.schedules WHERE tenant_id = @t AND type = 'demo.digest'", ("t", b.Id));
        }
    }
}
