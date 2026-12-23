using System.Net.Mail;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace TallyTheRoom.Api.Endpoints;

/// <summary>Collects field errors, returned in the standard validation problem format.</summary>
public partial class Validation
{
    private static readonly HashSet<string> ReservedSlugs =
        ["admin", "api", "app", "assets", "help", "login", "public", "signup", "support", "www", "tallytheroom"];

    private readonly Dictionary<string, string[]> _errors = [];

    public bool Failed => _errors.Count > 0;
    public IResult Result => Results.ValidationProblem(_errors);
    public static IResult Error(string field, string message, int status = 400) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] }, statusCode: status);

    public string Text(string field, string label, string? value, int max)
    {
        var text = value?.Trim() ?? "";
        if (text.Length == 0) _errors[field] = [$"Enter {label}."];
        else if (text.Length > max) _errors[field] = [$"Use {max} characters or fewer."];
        else if (text.Any(char.IsControl)) _errors[field] = ["Remove line breaks and special characters."];
        return text;
    }

    public string Email(string field, string? value)
    {
        var email = value?.Trim().ToLowerInvariant() ?? "";
        if (!IsEmail(email)) _errors[field] = ["Enter a valid email address."];
        return email;
    }

    /// <summary>Expects a trimmed, lower-case address.</summary>
    public static bool IsEmail(string email) =>
        email.Length <= 254 && EmailPattern().IsMatch(email) && MailAddress.TryCreate(email, out _);

    /// <summary>For optional fields: trimmed, null when blank.</summary>
    public string? Optional(string field, string? value, int max)
    {
        var text = value?.Trim() ?? "";
        if (text.Length > max) _errors[field] = [$"Use {max} characters or fewer."];
        else if (text.Any(char.IsControl)) _errors[field] = ["Remove line breaks and special characters."];
        return text.Length == 0 ? null : text;
    }

    public void Add(string field, string message) => _errors[field] = [message];

    public string Password(string field, string? value)
    {
        if (value is null || value.Length < 10) _errors[field] = ["Use at least 10 characters."];
        else if (value.Length > 128) _errors[field] = ["Use 128 characters or fewer."];
        return value ?? "";
    }

    public string Slug(string field, string? value)
    {
        var slug = value?.Trim().ToLowerInvariant() ?? "";
        if (slug.Length is < 3 or > 50 || !SlugPattern().IsMatch(slug))
            _errors[field] = ["Use 3 to 50 lower-case letters, numbers and single hyphens."];
        else if (ReservedSlugs.Contains(slug)) _errors[field] = ["This web address is reserved. Choose another."];
        return slug;
    }

    public string Colour(string field, string? value)
    {
        var colour = value?.Trim().ToUpperInvariant() ?? "";
        if (!ColourPattern().IsMatch(colour)) _errors[field] = ["Enter a colour such as #047857."];
        return colour;
    }

    /// <summary>The name of the unique index that rejected a save, or null if it failed for another reason.</summary>
    public static string? UniqueViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg ? pg.ConstraintName : null;

    [GeneratedRegex(@"^[^\s@<>,;""]+@[^\s@<>,;""]+\.[^\s@<>,;""]+\z")] private static partial Regex EmailPattern();
    [GeneratedRegex(@"^[a-z0-9]+(-[a-z0-9]+)*\z")] private static partial Regex SlugPattern();
    [GeneratedRegex(@"^#[0-9A-F]{6}\z")] private static partial Regex ColourPattern();
}
