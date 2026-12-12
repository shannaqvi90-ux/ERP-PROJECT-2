using System.Text.Json;
using Erp.Testing;

namespace Erp.Gates.Tests.Infrastructure;

/// <summary>
/// The work counts behind the verify's efficiency lines (round 29, owner decision #86;
/// build/efficiency.mjs): every request a test host serves is counted, and a process's counts are written
/// whole, under its group's name, for the ratchet check to divide the group's processor time by.
/// </summary>
public sealed class VerifyWorkTests(GateFixture fixture) : IClassFixture<GateFixture>
{
    [Fact]
    public async Task Every_request_a_test_host_serves_is_counted_signed_in_or_not_and_whatever_it_answers()
    {
        var env = fixture.Env;
        using var client = await env.SignInAsync(env.Email(env.TenantA, "admin"));
        using var anonymous = env.Factory.CreateClient();
        var before = VerifyWork.Requests;
        // 200, 401 and 404: the count is of requests served, not of successes.
        using (await client.GetAsync("/api/identity/roles")) { }
        using (await anonymous.GetAsync("/api/identity/roles")) { }
        using (await client.GetAsync("/api/no-such-endpoint")) { }
        // Other tests of the process may serve requests meanwhile: at least these three.
        Assert.True(VerifyWork.Requests - before >= 3, $"{VerifyWork.Requests - before} requests counted for 3 sent");
    }

    [Fact]
    public void A_process_writes_its_counts_whole_under_its_group_and_replaces_what_it_wrote_before()
    {
        var directory = Path.Combine(Path.GetTempPath(), "erp-verify-work-" + Guid.NewGuid().ToString("N"));
        try
        {
            var path = VerifyWork.Write(directory, "gates-rest", 4242, 10, new Dictionary<string, long> { ["g2.grantMatrixCells"] = 7 });
            Assert.Equal(Path.Combine(directory, "work-gates-rest-4242.json"), path);
            VerifyWork.Write(directory, "gates-rest", 4242, 25, new Dictionary<string, long> { ["g2.grantMatrixCells"] = 9, ["g2.denyMatrixCells"] = 3 });
            using var json = JsonDocument.Parse(File.ReadAllText(path));
            var root = json.RootElement;
            Assert.Equal("gates-rest", root.GetProperty("group").GetString());
            Assert.Equal(4242, root.GetProperty("processId").GetInt32());
            Assert.Equal(25, root.GetProperty("requests").GetInt64());
            Assert.Equal(9, root.GetProperty("units").GetProperty("g2.grantMatrixCells").GetInt64());
            Assert.Equal(3, root.GetProperty("units").GetProperty("g2.denyMatrixCells").GetInt64());
            // Only the finished file is left (the scratch copy was moved over it).
            Assert.Equal(["work-gates-rest-4242.json"], Directory.GetFiles(directory).Select(Path.GetFileName));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData("../outside")]
    [InlineData("a/b")]
    [InlineData("group with spaces")]
    public void A_group_name_that_is_not_a_plain_name_is_refused(string group)
    {
        Assert.Throws<ArgumentException>(() => VerifyWork.Write(Path.GetTempPath(), group, 1, 0, new Dictionary<string, long>()));
    }

    [Fact]
    public void Named_units_add_up_and_a_negative_count_is_refused()
    {
        var unit = "test.units." + Guid.NewGuid().ToString("N");
        VerifyWork.Add(unit, 2);
        VerifyWork.Add(unit, 5);
        Assert.Equal(7, VerifyWork.NamedUnits[unit]);
        Assert.Throws<ArgumentOutOfRangeException>(() => VerifyWork.Add(unit, -1));
        Assert.Throws<ArgumentException>(() => VerifyWork.Add(" ", 1));
    }
}
