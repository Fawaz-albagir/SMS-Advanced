namespace SMS.Application.Security;

/// <summary>Minimum password rules. Kept simple and offline: length plus mixed character classes, no known-password list.</summary>
public static class PasswordPolicy
{
    public const int MinLength = 8;

    /// <returns>Null when acceptable, otherwise a stable error code the UI localizes.</returns>
    public static string? Validate(string? password, string? username = null)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinLength) return "Password.TooShort";
        if (!password.Any(char.IsLetter)) return "Password.NeedsLetter";
        if (!password.Any(char.IsDigit)) return "Password.NeedsDigit";
        if (!string.IsNullOrWhiteSpace(username) && password.Contains(username, StringComparison.OrdinalIgnoreCase))
            return "Password.ContainsUsername";
        return null;
    }
}
