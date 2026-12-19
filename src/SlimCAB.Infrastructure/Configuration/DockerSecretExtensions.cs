using Microsoft.Extensions.Configuration;

namespace SlimCAB.Infrastructure.Configuration;

/// <summary>
/// Loads *_FILE environment variables (Docker secrets convention) into configuration.
/// </summary>
public static class DockerSecretExtensions
{
    private static readonly (string EnvFileVar, string ConfigKey)[] SupportedSecretMappings =
    [
        ("Database__ConnectionString_FILE", "Database:ConnectionString"),
        ("Auth__Oidc__ClientSecret_FILE", "Auth:Oidc:ClientSecret"),
        ("Feeds__ReadOnlyToken_FILE", "Feeds:ReadOnlyToken"),
        ("Security__BootstrapSetupToken_FILE", "Security:BootstrapSetupToken"),
        ("Security__DataProtectionCertificatePassword_FILE", "Security:DataProtectionCertificatePassword")
    ];

    public static IConfigurationBuilder AddDockerSecrets(this IConfigurationBuilder builder)
    {
        var overrides = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

        foreach (var (envVar, configKey) in SupportedSecretMappings)
        {
            var filePath = Environment.GetEnvironmentVariable(envVar);
            if (!string.IsNullOrWhiteSpace(filePath) && File.Exists(filePath))
            {
                overrides[configKey] = File.ReadAllText(filePath).Trim();
            }
        }

        if (overrides.Count > 0)
        {
            builder.AddInMemoryCollection(overrides);
        }

        return builder;
    }
}
