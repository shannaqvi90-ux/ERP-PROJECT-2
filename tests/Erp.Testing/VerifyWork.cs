using System.Collections.Concurrent;
using System.Text.Json;

namespace Erp.Testing;

/// <summary>
/// The work a test process did, for the verify's efficiency lines (round 29, owner decision #86: the
/// processor-time ratchet judges cost per unit of attack work, not the size of the suite). Every request
/// any test host of this process served is counted (in <see cref="RequestInputRecorder.StartupFilter"/>,
/// which runs first in every test host's pipeline), and a test may add named units of its own (for
/// example the G2 grant matrix's permission-endpoint cells). Inside <c>./erp verify</c>, where
/// <see cref="DirectoryVariable"/> and <see cref="GroupVariable"/> are set by build/test-groups.sh, the
/// counts are written to <c>&lt;dir&gt;/work-&lt;group&gt;-&lt;pid&gt;.json</c> when an environment is
/// disposed and when the process ends; build/efficiency.mjs divides the group's own processor time by
/// them. Outside the verify nothing is written. It only counts: it changes no request and no answer,
/// and it lives in the test assembly, outside every product assembly the process-state gates walk.
/// </summary>
public static class VerifyWork
{
    /// <summary>The folder the counts go to (set by build/test-groups.sh for each group's dotnet test).</summary>
    public const string DirectoryVariable = "ERP_VERIFY_WORK_DIR";

    /// <summary>The test group this process runs for (set the same way).</summary>
    public const string GroupVariable = "ERP_VERIFY_GROUP";

    private static long _requests;
    private static readonly ConcurrentDictionary<string, long> Units = new(StringComparer.Ordinal);
    private static readonly object WriteLock = new();
    private static int _hooked;

    /// <summary>Requests served by this process's test hosts so far.</summary>
    public static long Requests => Interlocked.Read(ref _requests);

    /// <summary>The named units added so far.</summary>
    public static IReadOnlyDictionary<string, long> NamedUnits => new Dictionary<string, long>(Units, StringComparer.Ordinal);

    /// <summary>One request served by a test host.</summary>
    public static void RequestServed()
    {
        Interlocked.Increment(ref _requests);
        Hook();
    }

    /// <summary>Adds <paramref name="count"/> units of work called <paramref name="unit"/> (lower-case,
    /// dotted, for example <c>g2.grantMatrixCells</c>).</summary>
    public static void Add(string unit, long count)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(unit);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        Units.AddOrUpdate(unit, count, (_, before) => before + count);
        Hook();
    }

    /// <summary>Writes the counts so far, inside ./erp verify only (both variables set); never throws, a
    /// count that cannot be written leaves the efficiency line blind, which the ratchet check reports.</summary>
    public static void Flush()
    {
        var directory = Environment.GetEnvironmentVariable(DirectoryVariable);
        var group = Environment.GetEnvironmentVariable(GroupVariable);
        if (string.IsNullOrEmpty(directory) || string.IsNullOrEmpty(group))
        {
            return;
        }
        try
        {
            Write(directory, group, Environment.ProcessId, Requests, NamedUnits);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Writes one process's counts to <c>&lt;directory&gt;/work-&lt;group&gt;-&lt;pid&gt;.json</c>,
    /// replacing what it wrote before (a whole file at a time: written beside it, then moved over it).</summary>
    public static string Write(string directory, string group, int processId, long requests, IReadOnlyDictionary<string, long> units)
    {
        if (group.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.')))
        {
            throw new ArgumentException($"Group name '{group}' is not a plain name.", nameof(group));
        }
        var path = Path.Combine(directory, $"work-{group}-{processId}.json");
        var json = JsonSerializer.Serialize(new WorkFile(group, processId, requests, units.OrderBy(u => u.Key, StringComparer.Ordinal).ToDictionary(u => u.Key, u => u.Value)));
        lock (WriteLock)
        {
            Directory.CreateDirectory(directory);
            var scratch = path + ".writing";
            File.WriteAllText(scratch, json);
            File.Move(scratch, path, overwrite: true);
        }
        return path;
    }

    private static void Hook()
    {
        if (Interlocked.Exchange(ref _hooked, 1) == 0)
        {
            AppDomain.CurrentDomain.ProcessExit += (_, _) => Flush();
        }
    }

    /// <summary>What one process's file holds (property names as written: group, processId, requests, units).</summary>
    public sealed record WorkFile(
        [property: System.Text.Json.Serialization.JsonPropertyName("group")] string Group,
        [property: System.Text.Json.Serialization.JsonPropertyName("processId")] int ProcessId,
        [property: System.Text.Json.Serialization.JsonPropertyName("requests")] long Requests,
        [property: System.Text.Json.Serialization.JsonPropertyName("units")] IReadOnlyDictionary<string, long> Units);
}
