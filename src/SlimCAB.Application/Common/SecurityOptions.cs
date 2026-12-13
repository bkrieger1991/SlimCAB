namespace SlimCAB.Application.Common;

/// <summary>
/// Security and governance hardening settings for self-hosted deployments.
/// </summary>
public sealed class SecurityOptions
{
    public const string SectionName = "Security";

    public int SessionTimeoutMinutes { get; set; } = 60;
    public int MaxFailedLoginAttempts { get; set; } = 5;
    public int LockoutMinutes { get; set; } = 15;
    public bool RequireSecureCookies { get; set; }
    public bool EnforceFourEyesPrinciple { get; set; }
    public string DataProtectionKeysPath { get; set; } = "data/keys";
}
