using Microsoft.EntityFrameworkCore;
using SlimCAB.Application.Common;
using SlimCAB.Domain.Entities;
using SlimCAB.Domain.Enums;

namespace SlimCAB.Application.Features.Governance;

public sealed record CommentSnippetDto(
    Guid Id,
    string Label,
    string Content,
    int SortOrder,
    bool IsActive);

public sealed record UpsertCommentSnippetRequest(
    Guid? Id,
    string Label,
    string Content,
    int SortOrder);

/// <summary>
/// Manages admin-maintained reusable text snippets for change and CAB meeting comments.
/// </summary>
public sealed class CommentSnippetService
{
    private readonly IAppDbContextFactory _dbFactory;
    private readonly IAuditWriter? _auditWriter;

    public CommentSnippetService(IAppDbContextFactory dbFactory, IAuditWriter? auditWriter = null)
    {
        _dbFactory = dbFactory;
        _auditWriter = auditWriter;
    }

    public async Task<IReadOnlyList<CommentSnippetDto>> GetSnippetsAsync(bool includeInactive = false, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        return await db.CommentSnippets.AsNoTracking()
            .Where(s => includeInactive || s.IsActive)
            .OrderBy(s => s.SortOrder)
            .ThenBy(s => s.Label)
            .Select(s => new CommentSnippetDto(s.Id, s.Label, s.Content, s.SortOrder, s.IsActive))
            .ToListAsync(ct);
    }

    public async Task<(bool Success, Guid? SnippetId, string? Error)> UpsertSnippetAsync(
        UpsertCommentSnippetRequest request,
        CancellationToken ct = default,
        CurrentUserInfo? actor = null)
    {
        if (actor is not null && actor.Role < UserRole.Admin)
        {
            return (false, null, "Administrator privileges are required to modify comment snippets.");
        }

        if (string.IsNullOrWhiteSpace(request.Label))
        {
            return (false, null, "Snippet label is required.");
        }

        if (string.IsNullOrWhiteSpace(request.Content))
        {
            return (false, null, "Snippet text is required.");
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        CommentSnippet entity;
        if (request.Id.HasValue)
        {
            var existing = await db.CommentSnippets.FirstOrDefaultAsync(s => s.Id == request.Id.Value, ct);
            if (existing is null)
            {
                return (false, null, "Comment snippet not found.");
            }
            entity = existing;
        }
        else
        {
            entity = new CommentSnippet();
            db.CommentSnippets.Add(entity);
        }

        var isNew = !request.Id.HasValue;
        entity.Label = request.Label.Trim();
        entity.Content = request.Content.Trim();
        entity.SortOrder = request.SortOrder;
        entity.IsActive = true;

        if (_auditWriter is not null && actor is not null)
        {
            _auditWriter.Record(
                db,
                AuditEventType.CatalogUpdated,
                nameof(CommentSnippet),
                entity.Id,
                actor,
                $"{(isNew ? "Created" : "Updated")} comment snippet '{entity.Label}'");
        }

        await db.SaveChangesAsync(ct);
        return (true, entity.Id, null);
    }

    public async Task ArchiveSnippetAsync(Guid id, CancellationToken ct = default, CurrentUserInfo? actor = null)
    {
        if (actor is not null && actor.Role < UserRole.Admin)
        {
            throw new UnauthorizedAccessException("Administrator privileges are required to archive comment snippets.");
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var entity = await db.CommentSnippets.FirstOrDefaultAsync(s => s.Id == id, ct);
        if (entity is null) return;
        entity.IsActive = false;

        if (_auditWriter is not null && actor is not null)
        {
            _auditWriter.Record(
                db,
                AuditEventType.CatalogUpdated,
                nameof(CommentSnippet),
                entity.Id,
                actor,
                $"Archived comment snippet '{entity.Label}'");
        }

        await db.SaveChangesAsync(ct);
    }
}
