using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SlimCAB.Application.Common;
using SlimCAB.Application.Features.Admin;
using SlimCAB.Application.Features.CabMeeting;
using SlimCAB.Application.Features.Changes;
using SlimCAB.Application.Features.Governance;
using SlimCAB.Application.Features.Integrations;
using SlimCAB.Infrastructure.Auth;
using SlimCAB.Infrastructure.Exports;
using SlimCAB.Infrastructure.Integrations;
using SlimCAB.Infrastructure.Integrations.Providers;
using SlimCAB.Infrastructure.Persistence;
using SlimCAB.Infrastructure.Realtime;

namespace SlimCAB.Infrastructure;

/// <summary>
/// Registers database, authentication, audit, and infrastructure services.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddSlimCabInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.Configure<DatabaseOptions>(configuration.GetSection(DatabaseOptions.SectionName));
        services.Configure<AuthOptions>(configuration.GetSection(AuthOptions.SectionName));
        services.Configure<SecurityOptions>(configuration.GetSection(SecurityOptions.SectionName));
        services.Configure<ChangeSchedulingOptions>(configuration.GetSection(ChangeSchedulingOptions.SectionName));
        services.Configure<BrandingOptions>(configuration.GetSection(BrandingOptions.SectionName));
        services.Configure<IntegrationSecurityOptions>(configuration.GetSection(IntegrationSecurityOptions.SectionName));

        services.AddSingleton<ProviderDbContextFactory>();
        services.AddSingleton<IDbContextFactory<AppDbContext>>(sp => sp.GetRequiredService<ProviderDbContextFactory>());
        services.AddSingleton<IAppDbContextFactory>(sp => sp.GetRequiredService<ProviderDbContextFactory>());
        services.AddSingleton<DatabaseInitializer>();
        services.AddScoped<ISampleDataSeeder, SampleDataSeeder>();

        services.AddSingleton<IDateTimeProvider, SystemDateTimeProvider>();
        services.AddSingleton<IPasswordHasherService, PasswordHasherService>();
        services.AddSingleton<IMeetingSyncService, InMemoryMeetingSyncService>();
        services.AddSingleton<ICsvAuditExporter, CsvAuditExporter>();
        services.AddSingleton<IPdfManagementReportExporter, PdfManagementReportExporter>();
        services.AddSingleton<IIcsFeedGenerator, IcsFeedGenerator>();
        services.AddScoped<IAuditWriter, AuditWriter>();

        services.AddSingleton<ITokenProtector, DataProtectionTokenProtector>();
        services.AddSingleton<IExternalUrlValidator, ExternalUrlValidator>();
        services.AddSingleton<ISafeExternalHttpClientFactory, SafeExternalHttpClientFactory>();
        services.AddSingleton<IExternalChangeSource, GitHubChangeSource>();
        services.AddSingleton<IExternalChangeSource, AzureDevOpsChangeSource>();
        services.AddSingleton<IExternalChangeSource, JiraChangeSource>();
        services.AddSingleton<IExternalChangeSource, BitbucketChangeSource>();
        services.AddSingleton<IExternalChangeSource, GitLabChangeSource>();
        services.AddSingleton<IExternalChangeSource, YouTrackChangeSource>();
        services.AddSingleton<IExternalChangeSource, OpenProjectChangeSource>();
        services.AddHostedService<ExternalIntegrationPollingHostedService>();
        services.AddHostedService<AuthLogRetentionHostedService>();

        services.AddSlimCabAuth(configuration);

        return services;
    }
}
