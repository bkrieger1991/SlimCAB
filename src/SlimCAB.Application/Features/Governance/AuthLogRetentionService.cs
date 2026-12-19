using Microsoft.EntityFrameworkCore;
using SlimCAB.Application.Common;
using SlimCAB.Domain.Entities;
using SlimCAB.Domain.Enums;

namespace SlimCAB.Application.Features.Governance;

/// <summary>
/// Purges expired authentication/session audit events while preserving all change management,
/// approval, catalog, and administrative audit records.
/// </summary>
public sealed class AuthLogRetentionService
{
    public static readonly AuditEventType[] PurgeableAuthEventTypes =
    [
        AuditEventType.LoginSucceeded,
        AuditEventType.LoginFailed,
        AuditEventType.Logout,
        AuditEventType.AccountLockedOut
    ];

    private readonly IAppDbContextFactory _dbFactory;
    private readonly IAuditWriter _auditWriter;
    private readonly IDateTimeProvider _clock;

    public AuthLogRetentionService(
        IAppDbContextFactory dbFactory,
        IAuditWriter auditWriter,
        IDateTimeProvider clock)
    {
        _dbFactory = dbFactory;
        _auditWriter = auditWriter;
        _clock = clock;
    }

    public async Task<int> PurgeExpiredAuthLogsAsync(
        int retentionDays,
        CurrentUserInfo? actor = null,
        bool isBackgroundJob = false,
        CancellationToken ct = default)
    {
        if (!isBackgroundJob && (actor is null || actor.Role < UserRole.Admin))
        {
            throw new UnauthorizedAccessException("Administrator privileges are required to purge authentication logs.");
        }

        if (retentionDays <= 0)
        {
            return 0;
        }

        var cutoffUtc = _clock.UtcNow.AddDays(-retentionDays);
        await using var db = await _dbFactory.CreateDbContextAsync(ct);

        var expired = await db.AuditEvents
            .Where(a => PurgeableAuthEventTypes.Contains(a.EventType) && a.OccurredAtUtc < cutoffUtc)
            .ToListAsync(ct);

        if (expired.Count == 0)
        {
            return 0;
        }

        db.AuditEvents.RemoveRange(expired);

        var effectiveActor = actor ?? new CurrentUserInfo(
            Guid.Empty,
            "system-retention",
            "Retention Policy Job",
            string.Empty,
            UserRole.Admin,
            null,
            string.Empty);

        _auditWriter.Record(
            db,
            AuditEventType.AuthLogsPurged,
            nameof(AuditEvent),
            Guid.Empty,
            effectiveActor,
            $"Purged {expired.Count} expired auth/session audit event(s) older than {retentionDays} day(s) (cutoff {cutoffUtc:yyyy-MM-dd} UTC)",
            details: new { DeletedCount = expired.Count, RetentionDays = retentionDays, CutoffUtc = cutoffUtc });

        await db.SaveChangesAsync(ct);
        return expired.Count;
    }
}
