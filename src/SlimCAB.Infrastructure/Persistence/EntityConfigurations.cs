using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SlimCAB.Domain.Entities;

namespace SlimCAB.Infrastructure.Persistence.Configurations;

internal sealed class TeamConfiguration : IEntityTypeConfiguration<Team>
{
    public void Configure(EntityTypeBuilder<Team> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Name).HasMaxLength(120).IsRequired();
        builder.Property(x => x.ShortCode).HasMaxLength(20).IsRequired();
        builder.Property(x => x.ColorHex).HasMaxLength(16).IsRequired();
        builder.HasIndex(x => x.ShortCode).IsUnique();
    }
}

internal sealed class SiteConfiguration : IEntityTypeConfiguration<Site>
{
    public void Configure(EntityTypeBuilder<Site> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Name).HasMaxLength(120).IsRequired();
        builder.Property(x => x.Code).HasMaxLength(32).IsRequired();
        builder.HasIndex(x => x.Code).IsUnique();
    }
}

internal sealed class ManagedSystemConfiguration : IEntityTypeConfiguration<ManagedSystem>
{
    public void Configure(EntityTypeBuilder<ManagedSystem> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Name).HasMaxLength(150).IsRequired();
        builder.Property(x => x.Code).HasMaxLength(40).IsRequired();
        builder.Property(x => x.Description).HasMaxLength(500);
        builder.Property(x => x.Criticality).HasConversion<string>().HasMaxLength(32);
        builder.HasIndex(x => x.Code).IsUnique();

        builder.HasOne(x => x.OwnerTeam)
            .WithMany(x => x.OwnedSystems)
            .HasForeignKey(x => x.OwnerTeamId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class SystemSiteConfiguration : IEntityTypeConfiguration<SystemSite>
{
    public void Configure(EntityTypeBuilder<SystemSite> builder)
    {
        builder.HasKey(x => new { x.ManagedSystemId, x.SiteId });
        builder.HasOne(x => x.ManagedSystem)
            .WithMany(x => x.SystemSites)
            .HasForeignKey(x => x.ManagedSystemId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(x => x.Site)
            .WithMany(x => x.SystemSites)
            .HasForeignKey(x => x.SiteId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class SystemDependencyConfiguration : IEntityTypeConfiguration<SystemDependency>
{
    public void Configure(EntityTypeBuilder<SystemDependency> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.DependencyType).HasConversion<string>().HasMaxLength(32);
        builder.Property(x => x.Notes).HasMaxLength(300);
        builder.HasIndex(x => new { x.SourceSystemId, x.TargetSystemId }).IsUnique();

        builder.HasOne(x => x.SourceSystem)
            .WithMany(x => x.OutgoingDependencies)
            .HasForeignKey(x => x.SourceSystemId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.TargetSystem)
            .WithMany(x => x.IncomingDependencies)
            .HasForeignKey(x => x.TargetSystemId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class UrlMatchRuleConfiguration : IEntityTypeConfiguration<UrlMatchRule>
{
    public void Configure(EntityTypeBuilder<UrlMatchRule> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Pattern).HasMaxLength(400).IsRequired();
        builder.Property(x => x.PatternType).HasConversion<string>().HasMaxLength(24);
        builder.Property(x => x.LabelTemplate).HasMaxLength(120);

        builder.HasOne(x => x.ManagedSystem)
            .WithMany(x => x.UrlMatchRules)
            .HasForeignKey(x => x.ManagedSystemId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class SystemChecklistItemConfiguration : IEntityTypeConfiguration<SystemChecklistItem>
{
    public void Configure(EntityTypeBuilder<SystemChecklistItem> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Label).HasMaxLength(160).IsRequired();
        builder.HasIndex(x => x.ManagedSystemId);

        builder.HasOne(x => x.ManagedSystem)
            .WithMany(x => x.ChecklistItems)
            .HasForeignKey(x => x.ManagedSystemId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class ChangeRequestConfiguration : IEntityTypeConfiguration<ChangeRequest>
{
    public void Configure(EntityTypeBuilder<ChangeRequest> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Title).HasMaxLength(200).IsRequired();
        builder.Property(x => x.Summary).HasMaxLength(2000).IsRequired();
        builder.Property(x => x.Category).HasConversion<string>().HasMaxLength(24);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(32);
        builder.Property(x => x.ImpactLevel).HasConversion<string>().HasMaxLength(32);
        builder.Property(x => x.RiskLevel).HasConversion<string>().HasMaxLength(24);
        builder.Property(x => x.TestStatus).HasConversion<string>().HasMaxLength(32);
        builder.Property(x => x.RollbackCapability).HasConversion<string>().HasMaxLength(32);
        builder.Property(x => x.RollbackNotes).HasMaxLength(2000);
        builder.Property(x => x.StakeholdersToNotify).HasMaxLength(500);
        builder.Property(x => x.FreezeExceptionReason).HasMaxLength(1000);
        builder.Property(x => x.IncidentReferenceUrl).HasMaxLength(500);
        builder.Property(x => x.IncidentNotes).HasMaxLength(1000);
        builder.Property(x => x.ExternalItemId).HasMaxLength(200);
        builder.Property(x => x.ExternalDisplayKey).HasMaxLength(80);
        builder.Property(x => x.ExternalStatus).HasMaxLength(80);

        builder.HasIndex(x => new { x.PlannedStartUtc, x.PlannedEndUtc });
        builder.HasIndex(x => x.ActualCompletedAtUtc);
        builder.HasIndex(x => x.Status);
        builder.HasIndex(x => new { x.SubmittingTeamId, x.Status });
        builder.HasIndex(x => new { x.ExternalIntegrationId, x.ExternalItemId }).IsUnique();
        builder.HasIndex(x => new { x.InboundApiKeyId, x.ExternalItemId }).IsUnique();

        builder.HasOne(x => x.SubmittingTeam)
            .WithMany()
            .HasForeignKey(x => x.SubmittingTeamId)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.ExternalIntegration)
            .WithMany()
            .HasForeignKey(x => x.ExternalIntegrationId)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(x => x.InboundApiKey)
            .WithMany()
            .HasForeignKey(x => x.InboundApiKeyId)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(x => x.CreatedByUser)
            .WithMany()
            .HasForeignKey(x => x.CreatedByUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ChangeAffectedSystemConfiguration : IEntityTypeConfiguration<ChangeAffectedSystem>
{
    public void Configure(EntityTypeBuilder<ChangeAffectedSystem> builder)
    {
        builder.HasKey(x => new { x.ChangeRequestId, x.ManagedSystemId });
        builder.HasIndex(x => x.ManagedSystemId);
        builder.HasOne(x => x.ChangeRequest)
            .WithMany(x => x.AffectedSystems)
            .HasForeignKey(x => x.ChangeRequestId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(x => x.ManagedSystem)
            .WithMany()
            .HasForeignKey(x => x.ManagedSystemId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ChangeAffectedSiteConfiguration : IEntityTypeConfiguration<ChangeAffectedSite>
{
    public void Configure(EntityTypeBuilder<ChangeAffectedSite> builder)
    {
        builder.HasKey(x => new { x.ChangeRequestId, x.SiteId });
        builder.HasOne(x => x.ChangeRequest)
            .WithMany(x => x.AffectedSites)
            .HasForeignKey(x => x.ChangeRequestId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(x => x.Site)
            .WithMany()
            .HasForeignKey(x => x.SiteId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ChangeReferenceLinkConfiguration : IEntityTypeConfiguration<ChangeReferenceLink>
{
    public void Configure(EntityTypeBuilder<ChangeReferenceLink> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Url).HasMaxLength(1000).IsRequired();
        builder.Property(x => x.Label).HasMaxLength(200);
        builder.HasOne(x => x.ChangeRequest)
            .WithMany(x => x.ReferenceLinks)
            .HasForeignKey(x => x.ChangeRequestId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class ChangeCommentConfiguration : IEntityTypeConfiguration<ChangeComment>
{
    public void Configure(EntityTypeBuilder<ChangeComment> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.AuthorDisplayName).HasMaxLength(150).IsRequired();
        builder.Property(x => x.AuthorTeamName).HasMaxLength(120);
        builder.Property(x => x.Body).HasMaxLength(2000).IsRequired();
        builder.HasIndex(x => new { x.ChangeRequestId, x.CreatedAtUtc });

        builder.HasOne(x => x.ChangeRequest)
            .WithMany(x => x.Comments)
            .HasForeignKey(x => x.ChangeRequestId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class ChangeTemplateConfiguration : IEntityTypeConfiguration<ChangeTemplate>
{
    public void Configure(EntityTypeBuilder<ChangeTemplate> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Name).HasMaxLength(150).IsRequired();
        builder.Property(x => x.DefaultCategory).HasConversion<string>().HasMaxLength(24);
        builder.Property(x => x.DefaultImpactLevel).HasConversion<string>().HasMaxLength(32);
        builder.Property(x => x.DefaultRiskLevel).HasConversion<string>().HasMaxLength(24);
        builder.Property(x => x.RecurrencePattern).HasConversion<string>().HasMaxLength(24);
        builder.Property(x => x.DayOfWeek).HasConversion<string>().HasMaxLength(16);
        builder.Property(x => x.DefaultTitle).HasMaxLength(200);
        builder.Property(x => x.DefaultSummary).HasMaxLength(2000);
        builder.Property(x => x.DefaultRollbackNotes).HasMaxLength(2000);
        builder.Property(x => x.SkippedDatesCsv).HasMaxLength(2000);

        builder.HasOne(x => x.Team)
            .WithMany()
            .HasForeignKey(x => x.TeamId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ChangeTemplateAffectedSystemConfiguration : IEntityTypeConfiguration<ChangeTemplateAffectedSystem>
{
    public void Configure(EntityTypeBuilder<ChangeTemplateAffectedSystem> builder)
    {
        builder.HasKey(x => new { x.ChangeTemplateId, x.ManagedSystemId });
        builder.HasOne(x => x.ChangeTemplate)
            .WithMany(x => x.AffectedSystems)
            .HasForeignKey(x => x.ChangeTemplateId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(x => x.ManagedSystem)
            .WithMany()
            .HasForeignKey(x => x.ManagedSystemId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CabMeetingConfiguration : IEntityTypeConfiguration<CabMeeting>
{
    public void Configure(EntityTypeBuilder<CabMeeting> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
        builder.Property(x => x.Notes).HasMaxLength(2000);
    }
}

internal sealed class CabMeetingItemConfiguration : IEntityTypeConfiguration<CabMeetingItem>
{
    public void Configure(EntityTypeBuilder<CabMeetingItem> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Section).HasMaxLength(64);
        builder.Property(x => x.Decision).HasConversion<string>().HasMaxLength(32);
        builder.Property(x => x.ConditionsCsv).HasMaxLength(1000);
        builder.Property(x => x.ModeratorNotes).HasMaxLength(1000);
        builder.Property(x => x.ClarificationTeamsCsv).HasMaxLength(1000);
        builder.Property(x => x.CheckedChecklistItemsJson).HasMaxLength(4000);

        builder.HasOne(x => x.CabMeeting)
            .WithMany(x => x.Items)
            .HasForeignKey(x => x.CabMeetingId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(x => x.ChangeRequest)
            .WithMany()
            .HasForeignKey(x => x.ChangeRequestId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CabMeetingTeamAttendanceConfiguration : IEntityTypeConfiguration<CabMeetingTeamAttendance>
{
    public void Configure(EntityTypeBuilder<CabMeetingTeamAttendance> builder)
    {
        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.CabMeetingId, x.TeamId }).IsUnique();

        builder.HasOne(x => x.CabMeeting)
            .WithMany(x => x.TeamAttendances)
            .HasForeignKey(x => x.CabMeetingId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(x => x.Team)
            .WithMany()
            .HasForeignKey(x => x.TeamId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class FreezeWindowConfiguration : IEntityTypeConfiguration<FreezeWindow>
{
    public void Configure(EntityTypeBuilder<FreezeWindow> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Title).HasMaxLength(160).IsRequired();
        builder.Property(x => x.Reason).HasMaxLength(1000);
        builder.Property(x => x.Severity).HasConversion<string>().HasMaxLength(24);
        builder.HasIndex(x => new { x.StartUtc, x.EndUtc });
    }
}

internal sealed class FreezeWindowSiteConfiguration : IEntityTypeConfiguration<FreezeWindowSite>
{
    public void Configure(EntityTypeBuilder<FreezeWindowSite> builder)
    {
        builder.HasKey(x => new { x.FreezeWindowId, x.SiteId });
        builder.HasOne(x => x.FreezeWindow)
            .WithMany(x => x.TargetSites)
            .HasForeignKey(x => x.FreezeWindowId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(x => x.Site)
            .WithMany()
            .HasForeignKey(x => x.SiteId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class FreezeWindowSystemConfiguration : IEntityTypeConfiguration<FreezeWindowSystem>
{
    public void Configure(EntityTypeBuilder<FreezeWindowSystem> builder)
    {
        builder.HasKey(x => new { x.FreezeWindowId, x.ManagedSystemId });
        builder.HasOne(x => x.FreezeWindow)
            .WithMany(x => x.TargetSystems)
            .HasForeignKey(x => x.FreezeWindowId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(x => x.ManagedSystem)
            .WithMany()
            .HasForeignKey(x => x.ManagedSystemId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class AuditEventConfiguration : IEntityTypeConfiguration<AuditEvent>
{
    public void Configure(EntityTypeBuilder<AuditEvent> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.EntityType).HasMaxLength(64).IsRequired();
        builder.Property(x => x.ActorDisplayName).HasMaxLength(150).IsRequired();
        builder.Property(x => x.ActorTeamName).HasMaxLength(120);
        builder.Property(x => x.EventType).HasConversion<string>().HasMaxLength(48);
        builder.Property(x => x.Summary).HasMaxLength(500).IsRequired();
        builder.HasIndex(x => new { x.ChangeRequestId, x.OccurredAtUtc });
        builder.HasIndex(x => x.OccurredAtUtc);

        builder.HasOne(x => x.ChangeRequest)
            .WithMany(x => x.AuditEvents)
            .HasForeignKey(x => x.ChangeRequestId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class AppUserConfiguration : IEntityTypeConfiguration<AppUser>
{
    public void Configure(EntityTypeBuilder<AppUser> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.ExternalSubject).HasMaxLength(200);
        builder.Property(x => x.Username).HasMaxLength(120).IsRequired();
        builder.Property(x => x.DisplayName).HasMaxLength(150).IsRequired();
        builder.Property(x => x.Email).HasMaxLength(200);
        builder.Property(x => x.Role).HasConversion<string>().HasMaxLength(24);
        builder.Property(x => x.PasswordHash).HasMaxLength(500);
        builder.Property(x => x.SecurityStamp).HasMaxLength(64).IsRequired();
        builder.HasIndex(x => x.Username).IsUnique();

        builder.HasOne(x => x.Team)
            .WithMany(x => x.Members)
            .HasForeignKey(x => x.TeamId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

internal sealed class CommentSnippetConfiguration : IEntityTypeConfiguration<CommentSnippet>
{
    public void Configure(EntityTypeBuilder<CommentSnippet> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Label).HasMaxLength(80).IsRequired();
        builder.Property(x => x.Content).HasMaxLength(500).IsRequired();
    }
}

internal sealed class ExternalIntegrationConfiguration : IEntityTypeConfiguration<ExternalIntegration>
{
    public void Configure(EntityTypeBuilder<ExternalIntegration> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Name).HasMaxLength(150).IsRequired();
        builder.Property(x => x.ProviderType).HasConversion<string>().HasMaxLength(32);
        builder.Property(x => x.BaseUrl).HasMaxLength(500).IsRequired();
        builder.Property(x => x.AuthMode).HasConversion<string>().HasMaxLength(32);
        builder.Property(x => x.AuthUsername).HasMaxLength(200);
        builder.Property(x => x.EncryptedToken).HasMaxLength(4000).IsRequired();
        builder.Property(x => x.MaskedTokenHint).HasMaxLength(32);
        builder.Property(x => x.ScopeFilter).HasMaxLength(1000);
        builder.Property(x => x.LabelMarkersCsv).HasMaxLength(500);
        builder.Property(x => x.TitleMarkersCsv).HasMaxLength(500);
        builder.Property(x => x.BodyMarkersCsv).HasMaxLength(500);
        builder.Property(x => x.ImportMode).HasConversion<string>().HasMaxLength(32);
        builder.Property(x => x.DefaultCategory).HasConversion<string>().HasMaxLength(24);
        builder.Property(x => x.LastSyncOutcome).HasConversion<string>().HasMaxLength(32);
        builder.Property(x => x.LastSyncMessage).HasMaxLength(1000);

        builder.HasIndex(x => x.IsActive);

        builder.HasOne(x => x.DefaultTeam)
            .WithMany()
            .HasForeignKey(x => x.DefaultTeamId)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(x => x.DefaultManagedSystem)
            .WithMany()
            .HasForeignKey(x => x.DefaultManagedSystemId)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

internal sealed class InboundApiKeyConfiguration : IEntityTypeConfiguration<InboundApiKey>
{
    public void Configure(EntityTypeBuilder<InboundApiKey> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Name).HasMaxLength(150).IsRequired();
        builder.Property(x => x.KeyPrefix).HasMaxLength(24).IsRequired();
        builder.Property(x => x.KeyHashSha256).HasMaxLength(128).IsRequired();
        builder.Property(x => x.DefaultImportMode).HasConversion<string>().HasMaxLength(32);
        builder.Property(x => x.DefaultCategory).HasConversion<string>().HasMaxLength(24);

        builder.HasIndex(x => x.KeyPrefix);
        builder.HasIndex(x => x.KeyHashSha256).IsUnique();

        builder.HasOne(x => x.DefaultTeam)
            .WithMany()
            .HasForeignKey(x => x.DefaultTeamId)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(x => x.DefaultManagedSystem)
            .WithMany()
            .HasForeignKey(x => x.DefaultManagedSystemId)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
