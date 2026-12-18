namespace SlimCAB.Domain.Services;

/// <summary>
/// Validates local user passwords against enterprise complexity requirements.
/// </summary>
public sealed class PasswordPolicyValidator
{
    public const int MinimumLength = 12;
    public const int MaximumLength = 256;

    public (bool IsValid, IReadOnlyList<string> Errors) Validate(string? password)
    {
        var errors = new List<string>();
        if (string.IsNullOrEmpty(password) || password.Length < MinimumLength)
        {
            errors.Add($"Password must be at least {MinimumLength} characters long.");
        }
        else if (password.Length > MaximumLength)
        {
            errors.Add($"Password must be at most {MaximumLength} characters long.");
            return (false, errors);
        }

        if (!string.IsNullOrEmpty(password))
        {
            if (!password.Any(char.IsUpper))
            {
                errors.Add("Password must contain at least one uppercase letter.");
            }
            if (!password.Any(char.IsLower))
            {
                errors.Add("Password must contain at least one lowercase letter.");
            }
            if (!password.Any(char.IsDigit))
            {
                errors.Add("Password must contain at least one digit.");
            }
            if (!password.Any(ch => !char.IsLetterOrDigit(ch)))
            {
                errors.Add("Password must contain at least one special character.");
            }
        }

        return (errors.Count == 0, errors);
    }
}
