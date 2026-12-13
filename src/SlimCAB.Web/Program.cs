using MudBlazor.Services;
using SlimCAB.Application;
using SlimCAB.Application.Common;
using SlimCAB.Infrastructure;
using SlimCAB.Infrastructure.Persistence;
using SlimCAB.Web.Components;
using SlimCAB.Web.Endpoints;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();
builder.Services.AddMudServices();
builder.Services.AddSlimCabApplication();
builder.Services.AddSlimCabInfrastructure(builder.Configuration);
builder.Services.Configure<FeedOptions>(builder.Configuration.GetSection(FeedOptions.SectionName));

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var initializer = scope.ServiceProvider.GetRequiredService<DatabaseInitializer>();
    await initializer.InitializeAsync();

    var shouldSeedSample = args.Contains("--seed-sample-data", StringComparer.OrdinalIgnoreCase)
        || builder.Configuration.GetValue<bool>("Seed:SampleData");

    if (shouldSeedSample)
    {
        var seeder = scope.ServiceProvider.GetRequiredService<ISampleDataSeeder>();
        await seeder.SeedAsync();
    }
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}

app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

app.MapAuthAndHealthEndpoints();
app.MapReportEndpoints();
app.MapFeedEndpoints();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
