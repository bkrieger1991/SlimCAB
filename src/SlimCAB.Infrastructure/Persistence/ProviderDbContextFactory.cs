using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Options;
using SlimCAB.Application.Common;

namespace SlimCAB.Infrastructure.Persistence;

/// <summary>
/// Configuration options selecting between SQLite (default) and PostgreSQL.
/// </summary>
public sealed class DatabaseOptions
{
    public const string SectionName = "Database";
    public string Provider { get; set; } = "Sqlite";
    public string ConnectionString { get; set; } = "Data Source=data/slimcab.db";
}

/// <summary>
/// Creates short-lived <see cref="AppDbContext"/> instances configured for the active database provider.
/// </summary>
public sealed class ProviderDbContextFactory : IDbContextFactory<AppDbContext>, IAppDbContextFactory
{
    private readonly DatabaseOptions _options;

    public ProviderDbContextFactory(IOptions<DatabaseOptions> options)
    {
        _options = options.Value;
    }

    public AppDbContext CreateDbContext()
    {
        if (IsPostgreSql(_options.Provider))
        {
            var pgBuilder = new DbContextOptionsBuilder<PostgreSqlAppDbContext>();
            pgBuilder.UseNpgsql(_options.ConnectionString);
            return new PostgreSqlAppDbContext(pgBuilder.Options);
        }

        var sqliteBuilder = new DbContextOptionsBuilder<SqliteAppDbContext>();
        sqliteBuilder.UseSqlite(_options.ConnectionString);
        return new SqliteAppDbContext(sqliteBuilder.Options);
    }

    public Task<AppDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(CreateDbContext());

    async Task<IAppDbContext> IAppDbContextFactory.CreateDbContextAsync(CancellationToken cancellationToken)
        => await CreateDbContextAsync(cancellationToken);

    public static bool IsPostgreSql(string? provider)
        => string.Equals(provider, "PostgreSQL", StringComparison.OrdinalIgnoreCase)
        || string.Equals(provider, "Postgres", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Design-time factory enabling `dotnet ef migrations` for SQLite.
/// </summary>
public sealed class SqliteDesignTimeFactory : IDesignTimeDbContextFactory<SqliteAppDbContext>
{
    public SqliteAppDbContext CreateDbContext(string[] args)
    {
        var builder = new DbContextOptionsBuilder<SqliteAppDbContext>();
        builder.UseSqlite("Data Source=slimcab-design.db");
        return new SqliteAppDbContext(builder.Options);
    }
}

/// <summary>
/// Design-time factory enabling `dotnet ef migrations` for PostgreSQL.
/// </summary>
public sealed class PostgreSqlDesignTimeFactory : IDesignTimeDbContextFactory<PostgreSqlAppDbContext>
{
    public PostgreSqlAppDbContext CreateDbContext(string[] args)
    {
        var builder = new DbContextOptionsBuilder<PostgreSqlAppDbContext>();
        builder.UseNpgsql("Host=localhost;Port=5432;Database=slimcab;Username=slimcab;Password=slimcab");
        return new PostgreSqlAppDbContext(builder.Options);
    }
}
