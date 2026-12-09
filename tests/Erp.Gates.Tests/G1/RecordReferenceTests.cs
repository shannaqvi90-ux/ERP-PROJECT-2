using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Erp.Gates.Tests.Infrastructure;

namespace Erp.Gates.Tests.G1;

/// <summary>
/// Round 26 (routed from p13 r2): a body field documented as the id of a record of a kind is filled with
/// a real record of that kind, the tenant's own in its own writes (a different one each time) and tenant
/// B's in the attack. These tests pin how the documented references are read and filled.
/// </summary>
public sealed class RecordReferenceTests
{
    private static readonly OpenApiDocument Document = new(JsonDocument.Parse("""
        {
          "paths": {},
          "components": { "schemas": {
            "Submit": { "type": "object", "properties": {
              "recordType": { "type": "string", "examples": ["approvals.demo_requests"] },
              "recordId": { "type": ["null", "string"], "format": "uuid", "x-erp-record-kind-field": "recordType" },
              "ownerId": { "type": "string", "format": "uuid", "x-erp-record-kind": "identity.users" },
              "lines": { "type": "array", "items": { "type": "object", "properties": {
                "kind": { "type": "string", "examples": ["contacts.contacts"] },
                "id": { "type": "string", "format": "uuid", "x-erp-record-kind-field": "kind" },
                "plainId": { "type": "string", "format": "uuid" } } } },
              "comment": { "type": "string" } } } } }
        }
        """).RootElement.Clone());

    private static JsonElement Schema => Document.Root.GetProperty("components").GetProperty("schemas").GetProperty("Submit");

    [Fact]
    public void Every_documented_reference_is_found_with_its_kind_or_the_field_that_names_it()
    {
        var references = Document.RecordReferences(Schema).ToDictionary(r => r.Display);
        Assert.Equal(["lines[].id", "ownerId", "recordId"], references.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("recordType", references["recordId"].KindField);
        Assert.Equal("identity.users", references["ownerId"].Kind);
        Assert.Equal("kind", references["lines[].id"].KindField);
    }

    [Fact]
    public void The_kind_is_read_beside_the_reference_and_every_reference_gets_a_record_of_its_kind()
    {
        var body = Document.BuildBody(Schema, (_, _, _) => JsonValue.Create(Guid.Empty.ToString()), useDocumentedValues: true);
        var references = Document.RecordReferences(Schema);
        Assert.Equal("approvals.demo_requests", OpenApiDocument.KindOf(references.Single(r => r.Display == "recordId"), body));
        Assert.Equal("contacts.contacts", OpenApiDocument.KindOf(references.Single(r => r.Display == "lines[].id"), body));
        var records = new Dictionary<string, string> { ["approvals.demo_requests"] = "d", ["identity.users"] = "u", ["contacts.contacts"] = "c" };
        Assert.Empty(OpenApiDocument.FillRecordReferences(references, body, kind => records[kind]));
        Assert.Equal("d", (string?)body!["recordId"]);
        Assert.Equal("u", (string?)body["ownerId"]);
        Assert.Equal("c", (string?)body["lines"]![0]!["id"]);
        // A uuid not documented as a reference keeps what the generic filler gave it.
        Assert.Equal(Guid.Empty.ToString(), (string?)body["lines"]![0]!["plainId"]);
    }

    [Fact]
    public void A_reference_whose_kind_the_tenant_has_no_record_of_is_reported_unfilled()
    {
        var body = Document.BuildBody(Schema, (_, _, _) => JsonValue.Create("x"), useDocumentedValues: true);
        var unfilled = OpenApiDocument.FillRecordReferences(Document.RecordReferences(Schema), body, kind => kind == "identity.users" ? "u" : null);
        Assert.Equal(["lines[].id", "recordId"], unfilled.Select(u => u.Reference.Display).Order(StringComparer.Ordinal));
        Assert.Contains(unfilled, u => u.Kind == "approvals.demo_requests");
        // The kind field's value is not a text: no kind, still reported.
        body!["recordType"] = 7;
        Assert.Contains(OpenApiDocument.FillRecordReferences(Document.RecordReferences(Schema), body, _ => "r"), u => u.Reference.Display == "recordId" && u.Kind is null);
    }

    [Fact]
    public void Own_writes_take_the_tenant_s_records_of_the_kind_in_turn_and_none_of_another_kind()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var own = new TenantSnapshot
        {
            TenantId = Guid.NewGuid(),
            Canary = null,
            Code = "t",
            IdsByTable = new Dictionary<string, IReadOnlyList<Guid>> { ["approvals.demo_requests"] = [a, b], ["identity.users"] = [] },
            Checksums = new Dictionary<string, string>(),
        };
        var turns = new ConcurrentDictionary<string, int>(StringComparer.Ordinal);
        Assert.Equal([a.ToString(), b.ToString(), a.ToString()],
            Enumerable.Range(0, 3).Select(_ => TenantActivity.OwnRecordOf("approvals.demo_requests", own, turns)).ToList());
        Assert.Null(TenantActivity.OwnRecordOf("identity.users", own, turns));
        Assert.Null(TenantActivity.OwnRecordOf("no.such_table", own, turns));
    }
}
