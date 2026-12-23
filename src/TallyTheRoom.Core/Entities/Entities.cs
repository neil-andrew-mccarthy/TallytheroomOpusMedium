namespace TallyTheRoom.Core.Entities;

/// <summary>
/// Implemented by every table that belongs to one organisation. AppDbContext filters
/// these by the signed-in user's organisation and refuses cross-organisation writes.
/// </summary>
public interface IOrgScoped
{
    Guid OrgId { get; set; }
}

public class Organisation
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public required string Name { get; set; }
    public required string Slug { get; set; }
    public string BrandColour { get; set; } = "#047857";
    public string? LogoUrl { get; set; }
    public required string SenderName { get; set; }
    public string Timezone { get; set; } = "Europe/London";
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
}

public enum UserRole { Admin, Staff }

public class User : IOrgScoped
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid OrgId { get; set; }
    public Organisation? Org { get; set; }
    /// <summary>Always lower case. Unique across all organisations, because it is the login name.</summary>
    public required string Email { get; set; }
    public required string Name { get; set; }
    public string PasswordHash { get; set; } = "";
    public UserRole Role { get; set; }
    /// <summary>Increased on password change, which signs out every existing session.</summary>
    public int SessionVersion { get; set; } = 1;
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
}

public class StaffInvite : IOrgScoped
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid OrgId { get; set; }
    public Organisation? Org { get; set; }
    public required string Email { get; set; }
    public UserRole Role { get; set; }
    /// <summary>SHA-256 of the emailed token. The token itself is never stored here.</summary>
    public required string TokenHash { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
}

public class PasswordReset
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public required string TokenHash { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
}

/// <summary>
/// Account emails (invites, password resets) queued by the API and sent by the worker.
/// Emails to contacts will use email_sends, which also records opens and clicks.
/// </summary>
public class OutboxEmail
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public required string ToEmail { get; set; }
    public required string Subject { get; set; }
    /// <summary>Cleared once sent or abandoned, because it contains a single-use link.</summary>
    public required string BodyHtml { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset NextAttemptAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? SentAt { get; set; }
    public DateTimeOffset? FailedAt { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
}

public enum WarmthStatus { Cold, Warm, Hot }

/// <summary>One record per email address in each organisation.</summary>
public class Contact : IOrgScoped
{
    public const int MaxTags = 30;
    public const int MaxTagLength = 50;

    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid OrgId { get; set; }
    public Organisation? Org { get; set; }
    /// <summary>Always lower case. Unique within the organisation.</summary>
    public required string Email { get; set; }
    public string? FirstName { get; set; }
    public string? LastName { get; set; }
    public string? Phone { get; set; }
    public string? Company { get; set; }
    public string? JobTitle { get; set; }
    public List<string> Tags { get; set; } = [];
    public int WarmthScore { get; set; }
    public WarmthStatus WarmthStatus { get; set; } = WarmthStatus.Cold;
    /// <summary>Hour of the day, in the organisation's time zone, when this contact usually opens email.</summary>
    public int? BestSendHour { get; set; }
    /// <summary>When they accepted the booking terms on a public form.</summary>
    public DateTimeOffset? GdprConsentAt { get; set; }
    /// <summary>
    /// When they opted in to marketing, or when staff confirmed on import that they have permission
    /// to email them. Campaigns go only to contacts with this set and no unsubscribe.
    /// </summary>
    public DateTimeOffset? MarketingConsentAt { get; set; }
    public string? MarketingConsentSource { get; set; }
    public DateTimeOffset? UnsubscribedAt { get; set; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>Activity types. Stored as text so new ones need no migration.</summary>
public static class ActivityTypes
{
    public const string Imported = "imported";
    public const string ImportMerged = "import_merged";
    /// <summary>One per import, with no contact, for the staff activity feed.</summary>
    public const string ImportCompleted = "import_completed";
    public const string Note = "note";
    public const string ContactUpdated = "contact_updated";
    public const string Tagged = "tagged";
}

/// <summary>
/// Everything that happens, for contact timelines and the staff activity feed.
/// Never edited after it is written.
/// </summary>
public class Activity : IOrgScoped
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid OrgId { get; set; }
    public Organisation? Org { get; set; }
    public Guid? ContactId { get; set; }
    public Contact? Contact { get; set; }
    /// <summary>The staff member who did it. Null for the public and the system.</summary>
    public Guid? UserId { get; set; }
    public User? User { get; set; }
    public required string Type { get; set; }
    public required string Description { get; set; }
    public string? MetadataJson { get; set; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
}

public class Import : IOrgScoped
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid OrgId { get; set; }
    public Organisation? Org { get; set; }
    public Guid? UserId { get; set; }
    public User? User { get; set; }
    public required string Filename { get; set; }
    public required string MappingJson { get; set; }
    public bool PermissionConfirmed { get; set; }
    public int CreatedCount { get; set; }
    public int MergedCount { get; set; }
    public int SkippedCount { get; set; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
}
