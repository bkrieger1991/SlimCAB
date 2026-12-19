using Microsoft.Extensions.DependencyInjection;
using SlimCAB.Application.Features.Admin;
using SlimCAB.Application.Features.CabMeeting;
using SlimCAB.Application.Features.Catalog;
using SlimCAB.Application.Features.Changes;
using SlimCAB.Application.Features.Governance;
using SlimCAB.Application.Features.IncidentLookup;
using SlimCAB.Application.Features.Integrations;
using SlimCAB.Domain.Services;

namespace SlimCAB.Application;

/// <summary>
/// Registers domain and application services.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddSlimCabApplication(this IServiceCollection services)
    {
        services.AddSingleton<DependencyGraphResolver>();
        services.AddSingleton<UrlPatternMatcher>();
        services.AddSingleton<ChangeStateMachine>();
        services.AddSingleton<ConflictDetector>();
        services.AddSingleton<CabAgendaBuilder>();
        services.AddSingleton<PasswordPolicyValidator>();
        services.AddSingleton<ExternalMarkerMatcher>();
        services.AddSingleton<ExternalSyncConcurrencyGate>();

        services.AddScoped<CatalogService>();
        services.AddScoped<FreezeWindowService>();
        services.AddScoped<UserAdminService>();
        services.AddScoped<SecurityAuditQueryService>();
        services.AddScoped<ChangeQueryService>();
        services.AddScoped<ChangeCommandService>();
        services.AddScoped<ChangeTemplateService>();
        services.AddScoped<CabMeetingService>();
        services.AddScoped<IncidentLookupService>();
        services.AddScoped<GovernanceReportService>();
        services.AddScoped<CommentSnippetService>();
        services.AddScoped<AuthLogRetentionService>();
        services.AddScoped<ExternalIntegrationAdminService>();
        services.AddScoped<ExternalIntegrationSyncService>();
        services.AddScoped<InboundIntegrationService>();

        return services;
    }
}
