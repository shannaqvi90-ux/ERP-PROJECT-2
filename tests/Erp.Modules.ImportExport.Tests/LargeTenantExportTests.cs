using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Erp.Modules.Attachments.Contracts;

namespace Erp.Modules.ImportExport.Tests;

/// <summary>A workspace of its own for the large export (its files would slow every other export test).</summary>
public sealed class LargeExportFixture : ImportExportFixtureBase;

/// <summary>
/// The full export of a workspace whose attachments hold more than 256 MB (critic round 6: the export was built in memory and kept
/// as one database value, capped at 256 MB, so ten scanned PDFs made it fail). It streams into the file store and downloads whole.
/// </summary>
public sealed class LargeTenantExportTests(LargeExportFixture fixture) : IClassFixture<LargeExportFixture>
{
    private static CancellationToken Cancel => Api.Cancel;

    private const string Root = "/api/importexport/tenant-exports";

    /// <summary>14 files of the largest size an attachment may have: 280 MB, past round 6's 256 MB cap.</summary>
    private const int Files = 14;

    [Fact]
    public async Task A_workspace_with_more_than_256_MB_of_attachments_exports_and_downloads_every_file_whole()
    {
        var env = fixture.Env;
        using var admin = await env.SignInAsync(env.Email(env.TenantA, "admin"));
        var companies = await admin.GetFromJsonAsync<JsonElement>("/api/tenancy/companies", Cancel);
        var company = companies.GetProperty("items")[0].GetProperty("id").GetGuid();
        var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < Files; i++)
        {
            // A PDF header (the type is read from the bytes) and incompressible content, as a scanned document has.
            var bytes = new byte[AttachmentLimits.MaxFileBytes];
            RandomNumberGenerator.Fill(bytes);
            "%PDF-1.4\n"u8.CopyTo(bytes);
            var name = $"scanned-invoice-{i:D2}.pdf";
            hashes[name] = Convert.ToHexStringLower(SHA256.HashData(bytes));
            using var content = new ByteArrayContent(bytes);
            content.Headers.Add("X-File-Name", name);
            using var upload = await admin.PostAsync($"/api/attachments/tenancy.companies/{company}/files", content, Cancel);
            Assert.True(upload.StatusCode == HttpStatusCode.Created, $"{(int)upload.StatusCode} {await upload.Content.ReadAsStringAsync(Cancel)}");
        }

        using var start = await admin.PostAsJsonAsync(Root, new { format = "csv" }, Cancel);
        var id = (await Api.ReadAsync(start, HttpStatusCode.Accepted)).GetProperty("id").GetGuid();
        await fixture.RunJobsAsync();
        var done = await admin.GetFromJsonAsync<JsonElement>($"{Root}/{id}", Cancel);
        Assert.True(done.GetProperty("status").GetString() == "succeeded", done.ToString() + await fixture.JobProblemsAsync());
        var size = done.GetProperty("byteSize").GetInt64();
        Assert.True(size > 256L * 1024 * 1024 + (long)Files * 1024, $"the export holds {size} bytes");

        // The download streams to a file here too (never a byte array), and every attached file comes out whole.
        var zipPath = Path.Combine(fixture.Root, "downloaded-" + Guid.NewGuid().ToString("N") + ".zip");
        try
        {
            using (var response = await admin.PostAsync($"{Root}/{id}/download", null, Cancel))
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.Equal("application/zip", response.Content.Headers.ContentType!.MediaType);
                await using var target = File.Create(zipPath);
                await response.Content.CopyToAsync(target, Cancel);
            }
            Assert.Equal(size, new FileInfo(zipPath).Length);
            using var zip = ZipFile.OpenRead(zipPath);
            foreach (var (name, hash) in hashes)
            {
                var entry = zip.Entries.Single(e => e.FullName.StartsWith("attachments/", StringComparison.Ordinal) && e.FullName.EndsWith(name, StringComparison.Ordinal));
                Assert.Equal(AttachmentLimits.MaxFileBytes, entry.Length);
                await using var stream = entry.Open();
                Assert.Equal(hash, Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, Cancel)));
            }
            var manifest = JsonDocument.Parse(new StreamReader(zip.GetEntry("manifest.json")!.Open()).ReadToEnd()).RootElement;
            // The workspace's seeded files are in it as well as the 14 large ones.
            Assert.True(manifest.GetProperty("attachments").GetProperty("count").GetInt64() >= Files);
            Assert.True(manifest.GetProperty("attachments").GetProperty("bytes").GetInt64() >= (long)Files * AttachmentLimits.MaxFileBytes);
            Assert.Equal(manifest.GetProperty("attachments").GetProperty("count").GetInt64(), zip.Entries.Count(e => e.FullName.StartsWith("attachments/", StringComparison.Ordinal)));
        }
        finally
        {
            File.Delete(zipPath);
        }
    }
}
