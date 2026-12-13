namespace Metriquee.QueryApi.Auth;

/// <summary>The one password policy, used wherever a password is set.</summary>
public static class PasswordRules
{
    public const int MinLength = 8;
    public const int MaxLength = 256;

    /// <summary>A message describing what is wrong with the password, or null when it is acceptable.</summary>
    public static string? Check(string? password) => password switch
    {
        null or "" => "Password is required.",
        { Length: < MinLength } => $"Password must be at least {MinLength} characters.",
        { Length: > MaxLength } => $"Password must be at most {MaxLength} characters.",
        _ => null
    };
}
