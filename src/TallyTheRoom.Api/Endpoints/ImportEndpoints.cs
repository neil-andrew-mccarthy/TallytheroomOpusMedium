using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TallyTheRoom.Api.Auth;
using TallyTheRoom.Api.Spreadsheets;
using TallyTheRoom.Core.Contacts;
using TallyTheRoom.Core.Data;
using TallyTheRoom.Core.Entities;

namespace TallyTheRoom.Api.Endpoints;

/// <summary>
/// Spreadsheet import in two calls. Preview suggests a column mapping. Commit sends the same file
/// again with the mapping the user approved, so nothing is stored between the two.
/// </summary>
public static class ImportEndpoints
{
    public static class Fields
    {
        public const string Email = "email";
        public const string FirstName = "first_name";
        public const string LastName = "last_name";
        public const string FullName = "full_name";
        public const string Phone = "phone";
        public const string Company = "company";
        public const string JobTitle = "job_title";
        public const string Tags = "tags";
        public static readonly string[] All = [Email, FirstName, LastName, FullName, Phone, Company, JobTitle, Tags];
    }

    public record SkippedRow(int Row, string Reason);
    public record ImportSummary(Guid Id, int Created, int Merged, int Skipped, List<SkippedRow> SkippedRows);

    public static void MapImport(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/import").DisableAntiforgery(); // CsrfHeaderMiddleware protects these instead.
        group.MapPost("/preview", Preview);
        group.MapPost("/commit", Commit);
        group.MapGet("/history", async (AppDbContext db, CancellationToken ct) =>
            await db.Imports.OrderByDescending(i => i.CreatedAt).Take(20).Select(i => new
            {
                i.Id, i.Filename, i.CreatedCount, i.MergedCount, i.SkippedCount, i.CreatedAt,
                UserName = i.User == null ? null : i.User.Name,
            }).ToListAsync(ct));
    }

    private static async Task<IResult> Preview(IFormFile? file, CancellationToken ct)
    {
        if (file is null) return Validation.Error("file", "Choose a file to upload.");
        Sheet sheet;
        try { sheet = await SpreadsheetReader.ReadAsync(file, ct); }
        catch (SpreadsheetException ex) { return Validation.Error("file", ex.Message); }

        return Results.Ok(new
        {
            Filename = Path.GetFileName(file.FileName),
            RowCount = sheet.Rows.Count,
            sheet.Headers,
            Mapping = SuggestMapping(sheet.Headers),
            Samples = sheet.Rows.Take(5).Select(r => sheet.Headers.Select((_, i) => i < r.Length ? r[i] : "").ToArray()),
        });
    }

    private static async Task<IResult> Commit(IFormFile? file, [FromForm] string? mapping, [FromForm] bool? confirmPermission,
        ClaimsPrincipal me, ICurrentOrg current, AppDbContext db, CancellationToken ct)
    {
        if (file is null) return Validation.Error("file", "Choose a file to upload.");
        Sheet sheet;
        try { sheet = await SpreadsheetReader.ReadAsync(file, ct); }
        catch (SpreadsheetException ex) { return Validation.Error("file", ex.Message); }

        string?[] fields;
        try { fields = JsonSerializer.Deserialize<string?[]>(mapping ?? "") ?? []; }
        catch (JsonException) { fields = []; }
        if (MappingError(fields, sheet.Headers.Count) is { } error) return Validation.Error("mapping", error);

        // Read every row, then combine rows that share an email address.
        var skipped = new List<SkippedRow>();
        var people = new Dictionary<string, ContactDetails>();
        var order = new List<string>();
        for (var i = 0; i < sheet.Rows.Count; i++)
        {
            var (email, details) = ReadRow(sheet.Rows[i], fields);
            if (email.Length == 0) { skipped.Add(new(i + 2, "No email address")); continue; }
            if (!Validation.IsEmail(email)) { skipped.Add(new(i + 2, $"\"{Shorten(email)}\" is not a valid email address")); continue; }
            if (people.TryGetValue(email, out var earlier)) people[email] = Combine(earlier, details);
            else { people[email] = details; order.Add(email); }
        }

        var confirm = confirmPermission == true;
        var orgId = current.OrgId!.Value;
        var userId = me.UserId();
        var now = DateTimeOffset.UtcNow;
        var filename = Shorten(Path.GetFileName(file.FileName), 255);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // One import per organisation at a time, so two imports of the same people cannot both create them.
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({orgId.ToString()}, 0))", ct);

        var existing = await db.Contacts.Where(c => order.Contains(c.Email)).ToDictionaryAsync(c => c.Email, ct);
        var import = new Import
        {
            UserId = userId, Filename = filename, PermissionConfirmed = confirm,
            MappingJson = JsonSerializer.Serialize(new { headers = sheet.Headers, fields }),
        };
        var metadata = JsonSerializer.Serialize(new { importId = import.Id });
        var created = 0;
        foreach (var email in order)
        {
            var details = people[email];
            if (!existing.TryGetValue(email, out var contact))
            {
                contact = new Contact { Email = email };
                ContactRules.FillBlanks(contact, details);
                db.Contacts.Add(contact);
                created++;
                db.Activities.Add(new Activity
                {
                    Contact = contact, ContactId = contact.Id, UserId = userId, Type = ActivityTypes.Imported,
                    Description = $"Imported from {filename}", MetadataJson = metadata,
                });
            }
            else
            {
                var changed = ContactRules.FillBlanks(contact, details);
                db.Activities.Add(new Activity
                {
                    ContactId = contact.Id, UserId = userId, Type = ActivityTypes.ImportMerged, MetadataJson = metadata,
                    Description = changed.Count == 0 ? $"Matched in {filename}, nothing new"
                        : $"Matched in {filename}, added {string.Join(", ", changed)}",
                });
            }
            if (confirm && contact.MarketingConsentAt is null && contact.UnsubscribedAt is null)
            {
                contact.MarketingConsentAt = now;
                contact.MarketingConsentSource = "import";
            }
        }

        import.CreatedCount = created;
        import.MergedCount = sheet.Rows.Count - skipped.Count - created;
        import.SkippedCount = skipped.Count;
        db.Imports.Add(import);
        db.Activities.Add(new Activity
        {
            UserId = userId, Type = ActivityTypes.ImportCompleted, MetadataJson = metadata,
            Description = $"Imported {filename}: {created} new, {import.MergedCount} merged, {skipped.Count} skipped",
        });

        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (Validation.UniqueViolation(ex) is not null)
        {
            // Someone registered with one of these emails during the import.
            return Results.Problem(title: "Some of these contacts were added while the file was importing. Import it again.", statusCode: 409);
        }
        await tx.CommitAsync(ct);

        return Results.Ok(new ImportSummary(import.Id, created, import.MergedCount, skipped.Count, skipped.Take(100).ToList()));
    }

    private static string? MappingError(string?[] fields, int columns)
    {
        if (fields.Length != columns) return "Choose what each column contains.";
        if (fields.Any(f => f is not null && !Fields.All.Contains(f))) return "Choose what each column contains.";
        var counts = fields.OfType<string>().GroupBy(f => f).ToDictionary(g => g.Key, g => g.Count());
        if (counts.GetValueOrDefault(Fields.Email) != 1) return "Choose exactly one column that contains email addresses.";
        if (counts.FirstOrDefault(c => c.Key != Fields.Tags && c.Value > 1) is { Key: not null } twice)
            return $"Only one column can be {Label(twice.Key)}.";
        return null;
    }

    private static string Label(string field) => field.Replace('_', ' ');

    private static (string Email, ContactDetails Details) ReadRow(string[] row, string?[] fields)
    {
        string? Get(string field, int max)
        {
            var i = Array.IndexOf(fields, field);
            return i < 0 || i >= row.Length ? null : Clean(row[i], max);
        }

        var email = (Get(Fields.Email, 1000) ?? "").ToLowerInvariant();
        // Some spreadsheets write "Name <name@example.com>" or "mailto:name@example.com".
        if (email.StartsWith("mailto:")) email = email[7..];
        if (email.EndsWith('>') && email.LastIndexOf('<') is var lt and >= 0) email = email[(lt + 1)..^1].Trim();

        var (first, last) = (Get(Fields.FirstName, 100), Get(Fields.LastName, 100));
        if (first is null && last is null && Get(Fields.FullName, 201) is { } full) (first, last) = SplitName(full);

        var tags = new List<string>();
        for (var i = 0; i < fields.Length && i < row.Length; i++)
            if (fields[i] == Fields.Tags)
                tags.AddRange(row[i].Split([',', ';', '|'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));

        return (email, new ContactDetails(first, last, Get(Fields.Phone, 40), Get(Fields.Company, 200), Get(Fields.JobTitle, 200), tags));
    }

    /// <summary>"Jo Bloggs" and "Bloggs, Jo" both become Jo and Bloggs.</summary>
    public static (string? First, string? Last) SplitName(string full)
    {
        string? Fit(string s) => Clean(s, 100);
        var comma = full.IndexOf(',');
        if (comma > 0) return (Fit(full[(comma + 1)..]), Fit(full[..comma]));
        var space = full.LastIndexOf(' ');
        return space < 0 ? (Fit(full), null) : (Fit(full[..space]), Fit(full[(space + 1)..]));
    }

    /// <summary>Later rows fill in what earlier rows for the same person left blank.</summary>
    private static ContactDetails Combine(ContactDetails a, ContactDetails b) => new(
        a.FirstName ?? b.FirstName, a.LastName ?? b.LastName, a.Phone ?? b.Phone,
        a.Company ?? b.Company, a.JobTitle ?? b.JobTitle, [.. a.Tags ?? [], .. b.Tags ?? []]);

    private static string? Clean(string? value, int max)
    {
        var text = string.Join(' ', (value ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        text = new string(text.Where(c => !char.IsControl(c)).ToArray());
        if (text.Length > max) text = text[..max].TrimEnd();
        return text.Length == 0 ? null : text;
    }

    private static string Shorten(string text, int max = 60) => text.Length <= max ? text : text[..(max - 1)] + "…";

    private static readonly (string Field, string[] Exact, string[] Contains)[] Rules =
    [
        (Fields.Email, ["email", "emailaddress", "mail", "workemail", "emails"], ["email"]),
        (Fields.FirstName, ["firstname", "first", "forename", "givenname", "fname"], ["firstname", "forename", "givenname"]),
        (Fields.LastName, ["lastname", "last", "surname", "familyname", "lname"], ["lastname", "surname", "familyname"]),
        (Fields.FullName, ["name", "fullname", "delegate", "attendee", "contact", "contactname", "delegatename", "attendeename"], ["fullname"]),
        (Fields.Phone, ["phone", "telephone", "tel", "mobile", "mob", "phonenumber", "mobilenumber", "contactnumber"], ["phone", "mobile", "telephone"]),
        (Fields.Company, ["company", "organisation", "organization", "employer", "companyname", "business", "org", "firm"], ["company", "organisation", "organization", "employer"]),
        (Fields.JobTitle, ["jobtitle", "title", "role", "position", "job", "jobrole"], ["jobtitle", "position"]),
        (Fields.Tags, ["tags", "tag", "labels", "course", "courses", "event", "workshop", "coursename", "eventname"], ["tag"]),
    ];

    /// <summary>Matches headers to fields by name. A field that can appear once goes to the first matching column.</summary>
    public static string?[] SuggestMapping(IReadOnlyList<string> headers)
    {
        var keys = headers.Select(h => new string(h.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray())).ToArray();
        var result = new string?[headers.Count];
        var used = new HashSet<string>();
        foreach (var exact in new[] { true, false })
            foreach (var (field, names, parts) in Rules)
                for (var i = 0; i < keys.Length; i++)
                {
                    if (result[i] is not null || (field != Fields.Tags && used.Contains(field))) continue;
                    if (exact ? names.Contains(keys[i]) : parts.Any(keys[i].Contains))
                    {
                        result[i] = field;
                        used.Add(field);
                    }
                }
        // A full name column is only needed when there are no separate first and last name columns.
        if (used.Contains(Fields.FirstName) || used.Contains(Fields.LastName))
            for (var i = 0; i < result.Length; i++) if (result[i] == Fields.FullName) result[i] = null;
        return result;
    }
}
