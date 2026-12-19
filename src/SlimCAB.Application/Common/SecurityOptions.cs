namespace SlimCAB.Application.Common;

/// <summary>
/// Security and governance hardening settings for self-hosted deployments.
/// </summary>
public sealed class SecurityOptions
{
    public const string SectionName = "Security";

    public int SessionTimeoutMinutes { get; set; } = 60;
    public int AbsoluteSessionTimeoutMinutes { get; set; } = 480;
    public bool PersistentSessions { get; set; }
    public int MaxFailedLoginAttempts { get; set; } = 5;
    public int LockoutMinutes { get; set; } = 15;
    public bool RequireSecureCookies { get; set; }
    public bool EnforceFourEyesPrinciple { get; set; }
    public string BootstrapSetupToken { get; set; } = string.Empty;
    public string[] TrustedProxies { get; set; } = [];
    public string[] TrustedNetworks { get; set; } = [];
    public bool TrustAllProxies { get; set; }
    public int ForwardLimit { get; set; } = 1;
    public int AuthAuditRetentionDays { get; set; }
    public string DataProtectionKeysPath { get; set; } = "data/keys";
    public string DataProtectionCertificatePath { get; set; } = string.Empty;
    public string DataProtectionCertificatePassword { get; set; } = string.Empty;
}
