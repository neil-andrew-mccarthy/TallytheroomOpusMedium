using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using TallyTheRoom.Api.Auth;
using TallyTheRoom.Api.Spreadsheets;
using TallyTheRoom.Core;
using TallyTheRoom.Core.Contacts;
using TallyTheRoom.Core.Data;
using TallyTheRoom.Core.Entities;

namespace TallyTheRoom.Api.Endpoints;

public static class ContactEndpoints
{
    public const int PageSize = 50;

    /// <summary>The list's filters, shared with the export so it downloads exactly what is on screen.</summary>
    public record ContactFilter(string? Q, string? Warmth, string? Tag, string? Sort);
    public record ContactUpdate(string? Email, string? FirstName, string? LastName, string? Phone,
        string? Company, string? JobTitle, List<string>? Tags);
    public record NoteRequest(string? Body);
    public record BulkTagRequest(List<Guid>? Ids, List<string>? Add, List<string>? Remove);

    // Init properties rather than a constructor, so EF can sort on them inside the query.
    public record ContactRow
    {
        public Guid Id { get; init; }
        public required string Email { get; init; }
        public string? FirstName { get; init; }
        public string? LastName { get; init; }
        public string? Company { get; init; }
        public WarmthStatus WarmthStatus { get; init; }
        public int WarmthScore { get; init; }
        public List<string> Tags { get; init; } = [];
        public DateTimeOffset LastActivityAt { get; init; }
    }
    public record TimelineItem(Guid Id, string Type, string Description, DateTimeOffset CreatedAt, string? UserName);

    public static void MapContacts(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/contacts");
        group.MapGet("", List);
        group.MapGet("/tags", Tags);
        group.MapPost("/tags", BulkTag);
        group.MapGet("/{id:guid}", Get);
        group.MapPatch("/{id:guid}", Update);
        group.MapGet("/{id:guid}/timeline", Timeline);
        group.MapPost("/{id:guid}/notes", AddNote);
    }

    public static IQueryable<Contact> Apply(this IQueryable<Contact> contacts, ContactFilter f)
    {
        if (!string.IsNullOrWhiteSpace(f.Q))
        {
            var words = f.Q.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(5);
            foreach (var word in words)
            {
                var pattern = "%" + word.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_") + "%";
                contacts = contacts.Where(c => EF.Functions.ILike(c.Email, pattern)
                    || EF.Functions.ILike(c.FirstName ?? "", pattern) || EF.Functions.ILike(c.LastName ?? "", pattern)
                    || EF.Functions.ILike(c.Company ?? "", pattern));
            }
        }
        if (ParseWarmth(f.Warmth) is { } warmth) contacts = contacts.Where(c => c.WarmthStatus == warmth);
        if (!string.IsNullOrWhiteSpace(f.Tag)) contacts = contacts.Where(c => c.Tags.Contains(f.Tag));
        return contacts;
    }

    private static WarmthStatus? ParseWarmth(string? value) => value?.ToLowerInvariant() switch
    {
        "hot" => WarmthStatus.Hot, "warm" => WarmthStatus.Warm, "cold" => WarmthStatus.Cold, _ => null,
    };

    /// <summary>Filtered and sorted rows, with the date of each contact's latest activity.</summary>
    public static IQueryable<ContactRow> Rows(AppDbContext db, ContactFilter f)
    {
        var rows = db.Contacts.Apply(f).Select(c => new ContactRow
        {
            Id = c.Id, Email = c.Email, FirstName = c.FirstName, LastName = c.LastName, Company = c.Company,
            WarmthStatus = c.WarmthStatus, WarmthScore = c.WarmthScore, Tags = c.Tags,
            LastActivityAt = db.Activities.Where(a => a.ContactId == c.Id).Max(a => (DateTimeOffset?)a.CreatedAt) ?? c.CreatedAt,
        });
        return f.Sort switch
        {
            "name" => rows.OrderBy(r => r.FirstName ?? r.Email).ThenBy(r => r.LastName).ThenBy(r => r.Id),
            "score" => rows.OrderByDescending(r => r.WarmthScore).ThenByDescending(r => r.LastActivityAt).ThenBy(r => r.Id),
            "company" => rows.OrderBy(r => r.Company == null).ThenBy(r => r.Company).ThenBy(r => r.FirstName).ThenBy(r => r.Id),
            _ => rows.OrderByDescending(r => r.LastActivityAt).ThenBy(r => r.Id),
        };
    }

    private static async Task<IResult> List([AsParameters] ContactFilter f, int? page, AppDbContext db, CancellationToken ct)
    {
        var p = Math.Max(1, page ?? 1);
        return Results.Ok(new
        {
            Total = await db.Contacts.Apply(f).CountAsync(ct),
            Page = p,
            PageSize,
            Items = await Rows(db, f).Skip((p - 1) * PageSize).Take(PageSize).ToListAsync(ct),
        });
    }

    // Raw SQL skips the automatic organisation filter, so the WHERE clause scopes it explicitly.
    private static async Task<List<string>> Tags(ICurrentOrg current, AppDbContext db, CancellationToken ct) =>
        await db.Database.SqlQuery<string>(
                $"SELECT DISTINCT unnest(tags) AS \"Value\" FROM contacts WHERE org_id = {current.OrgId}")
            .OrderBy(t => t).Take(500).ToListAsync(ct);

    private static async Task<IResult> Get(Guid id, AppDbContext db, CancellationToken ct)
    {
        var contact = await db.Contacts.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct);
        return contact is null ? Results.NotFound() : Results.Ok(ToDetail(contact));
    }

    private static object ToDetail(Contact c) => new
    {
        c.Id, c.Email, c.FirstName, c.LastName, c.Phone, c.Company, c.JobTitle, c.Tags,
        c.WarmthScore, c.WarmthStatus, c.GdprConsentAt, c.MarketingConsentAt, c.MarketingConsentSource,
        c.UnsubscribedAt, c.CreatedAt, c.UpdatedAt,
    };

    private static async Task<IResult> Update(Guid id, ContactUpdate r, ClaimsPrincipal me, AppDbContext db, CancellationToken ct)
    {
        var contact = await db.Contacts.SingleOrDefaultAsync(c => c.Id == id, ct);
        if (contact is null) return Results.NotFound();

        var v = new Validation();
        var changed = new List<string>();
        void Set(string label, string? current, string? value, Action<string?> apply)
        {
            if (value is null || value == current) return;
            apply(value);
            changed.Add(label);
        }
        if (r.Email is not null)
        {
            var email = v.Email("email", r.Email);
            Set("email", contact.Email, email, x => contact.Email = x!);
        }
        if (r.FirstName is not null) Set("first name", contact.FirstName, v.Optional("firstName", r.FirstName, 100) ?? "", x => contact.FirstName = Blank(x));
        if (r.LastName is not null) Set("last name", contact.LastName, v.Optional("lastName", r.LastName, 100) ?? "", x => contact.LastName = Blank(x));
        if (r.Phone is not null) Set("phone", contact.Phone, v.Optional("phone", r.Phone, 40) ?? "", x => contact.Phone = Blank(x));
        if (r.Company is not null) Set("company", contact.Company, v.Optional("company", r.Company, 200) ?? "", x => contact.Company = Blank(x));
        if (r.JobTitle is not null) Set("job title", contact.JobTitle, v.Optional("jobTitle", r.JobTitle, 200) ?? "", x => contact.JobTitle = Blank(x));
        if (r.Tags is not null)
        {
            if (r.Tags.Count > Contact.MaxTags) v.Add("tags", $"Use {Contact.MaxTags} tags or fewer.");
            var tags = ContactRules.MergeTags([], r.Tags);
            if (!tags.SequenceEqual(contact.Tags)) { contact.Tags = tags; changed.Add("tags"); }
        }
        if (v.Failed) return v.Result;
        if (changed.Count == 0) return Results.Ok(ToDetail(contact));

        contact.UpdatedAt = DateTimeOffset.UtcNow;
        db.Activities.Add(new Activity
        {
            ContactId = contact.Id, UserId = me.UserId(), Type = ActivityTypes.ContactUpdated,
            Description = $"Changed {string.Join(", ", changed)}",
        });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (Validation.UniqueViolation(ex) is not null)
        {
            return Validation.Error("email", "Another contact already has this email address.", 409);
        }
        return Results.Ok(ToDetail(contact));
    }

    // An empty string from the form means the field was cleared.
    private static string? Blank(string? value) => string.IsNullOrEmpty(value) ? null : value;

    private static async Task<IResult> Timeline(Guid id, DateTimeOffset? before, AppDbContext db, CancellationToken ct)
    {
        if (!await db.Contacts.AnyAsync(c => c.Id == id, ct)) return Results.NotFound();
        var query = db.Activities.Where(a => a.ContactId == id);
        if (before is { } b) query = query.Where(a => a.CreatedAt < b);
        var items = await query.OrderByDescending(a => a.CreatedAt).Take(PageSize + 1)
            .Select(a => new TimelineItem(a.Id, a.Type, a.Description, a.CreatedAt, a.User == null ? null : a.User.Name))
            .ToListAsync(ct);
        var more = items.Count > PageSize;
        return Results.Ok(new { Items = items.Take(PageSize), More = more });
    }

    private static async Task<IResult> AddNote(Guid id, NoteRequest r, ClaimsPrincipal me, AppDbContext db, CancellationToken ct)
    {
        if (!await db.Contacts.AnyAsync(c => c.Id == id, ct)) return Results.NotFound();
        var body = r.Body?.Trim() ?? "";
        if (body.Length == 0) return Validation.Error("body", "Write a note.");
        if (body.Length > 5000) return Validation.Error("body", "Use 5,000 characters or fewer.");

        var note = new Activity { ContactId = id, UserId = me.UserId(), Type = ActivityTypes.Note, Description = body };
        db.Activities.Add(note);
        await db.SaveChangesAsync(ct);
        var userName = await db.Users.Where(u => u.Id == note.UserId).Select(u => u.Name).SingleOrDefaultAsync(ct);
        return Results.Created($"/api/contacts/{id}/timeline",
            new TimelineItem(note.Id, note.Type, note.Description, note.CreatedAt, userName));
    }

    private static async Task<IResult> BulkTag(BulkTagRequest r, ClaimsPrincipal me, AppDbContext db, CancellationToken ct)
    {
        var ids = r.Ids?.Distinct().ToList() ?? [];
        var add = (r.Add ?? []).Select(ContactRules.CleanTag).OfType<string>().ToList();
        var remove = (r.Remove ?? []).Select(ContactRules.CleanTag).OfType<string>().ToList();
        if (ids.Count == 0) return Validation.Error("ids", "Select at least one contact.");
        if (ids.Count > 1000) return Validation.Error("ids", "Select 1,000 contacts or fewer.");
        if (add.Count + remove.Count == 0) return Validation.Error("add", "Enter a tag.");

        // Other organisations' contacts are filtered out, so their ids are silently ignored.
        var contacts = await db.Contacts.Where(c => ids.Contains(c.Id)).ToListAsync(ct);
        var userId = me.UserId();
        var updated = 0;
        foreach (var contact in contacts)
        {
            var tags = ContactRules.MergeTags(
                contact.Tags.Where(t => !remove.Contains(t, StringComparer.OrdinalIgnoreCase)), add);
            if (tags.SequenceEqual(contact.Tags)) continue;
            var added = tags.Except(contact.Tags).ToList();
            var removed = contact.Tags.Except(tags).ToList();
            contact.Tags = tags;
            contact.UpdatedAt = DateTimeOffset.UtcNow;
            updated++;
            db.Activities.Add(new Activity
            {
                ContactId = contact.Id, UserId = userId, Type = ActivityTypes.Tagged,
                Description = string.Join("; ", new[]
                {
                    added.Count > 0 ? $"Tagged {string.Join(", ", added)}" : null,
                    removed.Count > 0 ? $"Removed tag {string.Join(", ", removed)}" : null,
                }.OfType<string>()),
            });
        }
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { Updated = updated });
    }

    public static async Task<IResult> Export(string format, ContactFilter f, ICurrentOrg current, AppDbContext db, CancellationToken ct)
    {
        var zone = Clock.Zone(await db.Organisations.Where(o => o.Id == current.OrgId).Select(o => o.Timezone).SingleAsync(ct));
        // The order and dates come from the list's own query, the remaining columns from the contacts.
        var ordered = await Rows(db, f).Select(r => new { r.Id, r.LastActivityAt }).ToListAsync(ct);
        var contacts = await db.Contacts.Apply(f).AsNoTracking().ToDictionaryAsync(c => c.Id, ct);

        string[] headers = ["Email", "First name", "Last name", "Phone", "Company", "Job title", "Tags",
            "Warmth", "Score", "Can email marketing", "Unsubscribed", "Added", "Last activity"];
        var rows = ordered.Where(r => contacts.ContainsKey(r.Id)).Select(r =>
        {
            var c = contacts[r.Id];
            return new object?[]
            {
                c.Email, c.FirstName, c.LastName, c.Phone, c.Company, c.JobTitle, string.Join("; ", c.Tags),
                c.WarmthStatus.ToString(), c.WarmthScore,
                c.MarketingConsentAt is not null && c.UnsubscribedAt is null ? "Yes" : "No",
                c.UnsubscribedAt is null ? "No" : "Yes",
                Clock.LocalDate(c.CreatedAt, zone), Clock.LocalDate(r.LastActivityAt, zone),
            };
        });
        return SpreadsheetWriter.File(format, "contacts", headers, rows);
    }
}
