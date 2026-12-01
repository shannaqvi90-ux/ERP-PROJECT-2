using System.ComponentModel.DataAnnotations;
using Erp.Kernel.Hosting;
using Erp.Kernel.Http;
using Erp.Kernel.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Validator = Erp.Kernel.Http.Validator;

namespace Erp.Modules.Demo;

public sealed record NoteDto(Guid Id, string Title, string Body, DateTimeOffset CreatedAt);

public sealed record NotesResponse(IReadOnlyList<NoteDto> Notes);

public sealed record CreateNoteRequest(
    [property: StringLength(DemoDbContext.TitleLength), ApiExample("Open-house on Thursday")] string? Title,
    [property: StringLength(DemoDbContext.BodyLength), ApiExample("Bring the signed delivery notes.")] string? Body);

internal static class NoteEndpoints
{
    public const int Shown = 100;

    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/notes", List)
            .WithName("demo.notes.list")
            .WithSummary("The team's latest notes (at most 100), newest first.")
            .RequirePermission(DemoPermissions.NotesRead);

        group.MapPost("/notes", Create)
            .WithName("demo.notes.create")
            .WithSummary("Write a note for the team.")
            .ProducesValidationProblem()
            .RequirePermission(DemoPermissions.NotesCreate);
    }

    private static async Task<Ok<NotesResponse>> List(DemoDbContext db, CancellationToken cancellationToken)
    {
        var notes = await db.Notes.AsNoTracking().OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.Id).Take(Shown)
            .Select(n => new NoteDto(n.Id, n.Title, n.Body, n.CreatedAt)).ToListAsync(cancellationToken);
        return TypedResults.Ok(new NotesResponse(notes));
    }

    private static async Task<Results<Created<NoteDto>, ProblemHttpResult>> Create(CreateNoteRequest request, DemoDbContext db, HttpContext http, CancellationToken cancellationToken)
    {
        var title = request.Title?.Trim();
        var body = request.Body?.Trim() ?? "";
        var validator = new Validator(http).Required("title", title).MaxLength("title", title, DemoDbContext.TitleLength).MaxLength("body", body, DemoDbContext.BodyLength);
        if (!validator.IsValid)
        {
            return validator.ToResult();
        }
        var note = new Note { Title = title!, Body = body };
        db.Notes.Add(note);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Created($"/api/demo/notes/{note.Id}", new NoteDto(note.Id, note.Title, note.Body, note.CreatedAt));
    }
}
