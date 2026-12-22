namespace Deydotci.Platform.Shared;

/// <summary>
/// The one rule for a person's or an organisation's name, shared by every form and every decision, so that an endpoint
/// can reject a name before it changes anything that a later step would also reject.
/// </summary>
public static class DisplayName
{
    public const int MaxLength = 80;

    /// <summary>Returns the trimmed name, or throws when it is empty or too long.</summary>
    public static string Validate(string? name, string what = "A display name")
    {
        var trimmed = (name ?? "").Trim();
        return trimmed.Length is 0 or > MaxLength
            ? throw new InvalidCommandException($"{what} must have 1 to {MaxLength} characters.")
            : trimmed;
    }
}
