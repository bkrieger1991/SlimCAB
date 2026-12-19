using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SlimCAB.Application.Common;
using SlimCAB.Application.Features.Catalog;
using SlimCAB.Application.Features.Governance;
using SlimCAB.Domain.Enums;
using SlimCAB.Domain.Services;
using SlimCAB.Infrastructure.Persistence;

namespace SlimCAB.Tests.Features;

public class CatalogAndFreezeEditTests
{
    [Fact]
    public async Task CatalogService_UpdatesSystemDependencyUrlRuleSiteAndTeam()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<SqliteAppDbContext>().UseSqlite(connection).Options;

        await using (var db = new SqliteAppDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
        }

        var catalog = new CatalogService(new TestFactory(options), new DependencyGraphResolver());
        var admin = new CurrentUserInfo(Guid.NewGuid(), "admin", "Admin", "admin@corp.local", UserRole.Admin, null, string.Empty);

        // Teams: create + edit
        var teamId = await catalog.UpsertTeamAsync(new UpsertTeamRequest(null, "Platform", "PLAT", "#111111"), actor: admin);
        await catalog.UpsertTeamAsync(new UpsertTeamRequest(teamId, "Core Platform", "CORE", "#222222"), actor: admin);
        var teams = await catalog.GetTeamsAsync();
        var team = Assert.Single(teams);
        Assert.Equal("Core Platform", team.Name);
        Assert.Equal("CORE", team.ShortCode);
        Assert.Equal("#222222", team.ColorHex);

        // Sites: create + edit
        var site1Id = await catalog.UpsertSiteAsync(new UpsertSiteRequest(null, "Plant One", "P1", false), actor: admin);
        var site2Id = await catalog.UpsertSiteAsync(new UpsertSiteRequest(null, "Plant Two", "P2", false), actor: admin);
        await catalog.UpsertSiteAsync(new UpsertSiteRequest(site1Id, "Global HQ", "HQ", true), actor: admin);
        var sites = await catalog.GetSitesAsync();
        var editedSite = sites.Single(s => s.Id == site1Id);
        Assert.Equal("Global HQ", editedSite.Name);
        Assert.Equal("HQ", editedSite.Code);
        Assert.True(editedSite.IsGlobal);

        // Systems: create with site1, edit keeping site1 and adding site2 (composite key reconciliation)
        var sys1Id = await catalog.UpsertSystemAsync(new UpsertSystemRequest(
            null, "ERP Core", "ERP", "Main ERP", teamId, SystemCriticality.High, [site1Id]), actor: admin);
        var sys2Id = await catalog.UpsertSystemAsync(new UpsertSystemRequest(
            null, "WMS Core", "WMS", "Warehouse", teamId, SystemCriticality.Medium, [site1Id]), actor: admin);
        var sys3Id = await catalog.UpsertSystemAsync(new UpsertSystemRequest(
            null, "Portal", "PORT", "Web portal", teamId, SystemCriticality.Low, [site1Id]), actor: admin);

        await catalog.UpsertSystemAsync(new UpsertSystemRequest(
            sys1Id, "ERP Enterprise", "ERP-ENT", "Updated ERP", teamId, SystemCriticality.Critical, [site1Id, site2Id],
            ["Unit Tests", "e2e tests", "UNIT TESTS", "Runbook Update"]), actor: admin);
        var editedSys = (await catalog.GetSystemsAsync()).Single(s => s.Id == sys1Id);
        Assert.Equal("ERP Enterprise", editedSys.Name);
        Assert.Equal("ERP-ENT", editedSys.Code);
        Assert.Equal(SystemCriticality.Critical, editedSys.Criticality);
        Assert.Equal(2, editedSys.SiteIds.Count);
        Assert.Equal(["Unit Tests", "e2e tests", "Runbook Update"], editedSys.ChecklistItems);

        // Dependencies: create + edit + duplicate/cycle guard
        var addDep1 = await catalog.AddDependencyAsync(new CreateDependencyRequest(sys1Id, sys2Id, DependencyType.DependsOn, "initial"), actor: admin);
        var addDep2 = await catalog.AddDependencyAsync(new CreateDependencyRequest(sys2Id, sys3Id, DependencyType.DependsOn, "chain"), actor: admin);
        Assert.True(addDep1.Success);
        Assert.True(addDep2.Success);

        var dep1 = (await catalog.GetDependenciesAsync()).Single(d => d.SourceSystemId == sys1Id && d.TargetSystemId == sys2Id);
        var dep2 = (await catalog.GetDependenciesAsync()).Single(d => d.SourceSystemId == sys2Id && d.TargetSystemId == sys3Id);

        // Updating dep2 to sys2 -> sys1 creates a cycle (sys1 -> sys2 -> sys1) and fails
        var cycleResult = await catalog.UpdateDependencyAsync(new UpdateDependencyRequest(dep2.Id, sys2Id, sys1Id, DependencyType.Impacts, "cycle"), actor: admin);
        Assert.False(cycleResult.Success);

        // Updating to duplicate existing dep (sys2 -> sys3) fails
        var dupResult = await catalog.UpdateDependencyAsync(new UpdateDependencyRequest(dep1.Id, sys2Id, sys3Id, DependencyType.DependsOn, "dup"), actor: admin);
        Assert.False(dupResult.Success);

        // Valid edit succeeds
        var validDepEdit = await catalog.UpdateDependencyAsync(new UpdateDependencyRequest(dep1.Id, sys1Id, sys2Id, DependencyType.Impacts, "updated notes"), actor: admin);
        Assert.True(validDepEdit.Success);
        var updatedDep = (await catalog.GetDependenciesAsync()).Single(d => d.Id == dep1.Id);
        Assert.Equal(DependencyType.Impacts, updatedDep.DependencyType);
        Assert.Equal("updated notes", updatedDep.Notes);

        // URL Match Rules: create + edit
        var ruleId = await catalog.UpsertUrlRuleAsync(new UpsertUrlRuleRequest(
            null, sys1Id, "git.local/erp/*", UrlPatternType.Prefix, "ERP #{last}", 100), actor: admin);
        await catalog.UpsertUrlRuleAsync(new UpsertUrlRuleRequest(
            ruleId, sys2Id, @"tracker\.local/WMS-(\d+)", UrlPatternType.Regex, "WMS-$1", 50), actor: admin);
        var updatedRule = Assert.Single(await catalog.GetUrlRulesAsync());
        Assert.Equal(sys2Id, updatedRule.ManagedSystemId);
        Assert.Equal(UrlPatternType.Regex, updatedRule.PatternType);
        Assert.Equal("WMS-$1", updatedRule.LabelTemplate);
        Assert.Equal(50, updatedRule.Priority);
    }

    [Fact]
    public async Task FreezeWindowService_UpsertAsync_UpdatesExistingAndReconcilesTargets()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<SqliteAppDbContext>().UseSqlite(connection).Options;

        await using (var db = new SqliteAppDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
        }

        var factory = new TestFactory(options);
        var catalog = new CatalogService(factory, new DependencyGraphResolver());
        var freezeService = new FreezeWindowService(factory);
        var admin = new CurrentUserInfo(Guid.NewGuid(), "admin", "Admin", "admin@corp.local", UserRole.Admin, null, string.Empty);

        var teamId = await catalog.UpsertTeamAsync(new UpsertTeamRequest(null, "Ops", "OPS", "#333333"), actor: admin);
        var site1Id = await catalog.UpsertSiteAsync(new UpsertSiteRequest(null, "Plant A", "PA", false), actor: admin);
        var site2Id = await catalog.UpsertSiteAsync(new UpsertSiteRequest(null, "Plant B", "PB", false), actor: admin);
        var sys1Id = await catalog.UpsertSystemAsync(new UpsertSystemRequest(null, "ERP", "ERP", "", teamId, SystemCriticality.High, []), actor: admin);
        var sys2Id = await catalog.UpsertSystemAsync(new UpsertSystemRequest(null, "WMS", "WMS", "", teamId, SystemCriticality.Medium, []), actor: admin);

        var start = new DateTime(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc);
        var end = start.AddDays(2);

        var freezeId = await freezeService.UpsertAsync(new UpsertFreezeWindowRequest(
            null, "Year-End Freeze", "Closing", start, end, FreezeSeverity.HardFreeze,
            false, [site1Id], [sys1Id]), actor: admin);

        // Edit keeping site1 & sys1 while adding site2 & sys2 (must not fail with duplicate composite key)
        await freezeService.UpsertAsync(new UpsertFreezeWindowRequest(
            freezeId, "Extended Freeze", "Extended closing", start, end.AddDays(1), FreezeSeverity.SoftWarning,
            false, [site1Id, site2Id], [sys1Id, sys2Id]), actor: admin);

        var updated = Assert.Single(await freezeService.GetFreezeWindowsAsync());
        Assert.Equal("Extended Freeze", updated.Title);
        Assert.Equal(FreezeSeverity.SoftWarning, updated.Severity);
        Assert.Equal(2, updated.TargetSiteIds.Count);
        Assert.Equal(2, updated.TargetSystemIds.Count);

        // Switching to AppliesToAllSystems clears specific site/system targets
        await freezeService.UpsertAsync(new UpsertFreezeWindowRequest(
            freezeId, "Global Freeze", "All systems", start, end.AddDays(1), FreezeSeverity.HardFreeze,
            true, [site1Id], [sys1Id]), actor: admin);

        var globalUpdated = Assert.Single(await freezeService.GetFreezeWindowsAsync());
        Assert.True(globalUpdated.AppliesToAllSystems);
        Assert.Empty(globalUpdated.TargetSiteIds);
        Assert.Empty(globalUpdated.TargetSystemIds);
    }

    [Fact]
    public async Task CommentSnippetService_SupportsCreateEditAndArchive()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<SqliteAppDbContext>().UseSqlite(connection).Options;

        await using (var db = new SqliteAppDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
        }

        var snippets = new CommentSnippetService(new TestFactory(options));
        var admin = new CurrentUserInfo(Guid.NewGuid(), "admin", "Admin", "admin@corp.local", UserRole.Admin, null, string.Empty);
        var created = await snippets.UpsertSnippetAsync(new UpsertCommentSnippetRequest(null, "Backup", "Verify backup.", 10), actor: admin);
        Assert.True(created.Success);
        var id = created.SnippetId!.Value;

        var edited = await snippets.UpsertSnippetAsync(new UpsertCommentSnippetRequest(id, "Verify Backup", "Verify latest backup and rollback.", 5), actor: admin);
        Assert.True(edited.Success);

        var active = Assert.Single(await snippets.GetSnippetsAsync());
        Assert.Equal("Verify Backup", active.Label);
        Assert.Equal("Verify latest backup and rollback.", active.Content);
        Assert.Equal(5, active.SortOrder);

        await snippets.ArchiveSnippetAsync(id, actor: admin);
        Assert.Empty(await snippets.GetSnippetsAsync());
    }

    private sealed class TestFactory(DbContextOptions<SqliteAppDbContext> options) : IAppDbContextFactory
    {
        public Task<IAppDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IAppDbContext>(new SqliteAppDbContext(options));
    }
}
