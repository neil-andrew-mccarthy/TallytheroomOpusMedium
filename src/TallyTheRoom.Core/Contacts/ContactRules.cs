using TallyTheRoom.Core.Entities;

namespace TallyTheRoom.Core.Contacts;

/// <summary>Details about a person from an import or a form. Blank values are null.</summary>
public record ContactDetails(
    string? FirstName = null, string? LastName = null, string? Phone = null,
    string? Company = null, string? JobTitle = null, IReadOnlyList<string>? Tags = null);

public static class ContactRules
{
    /// <summary>
    /// Fills the contact's blank fields and adds new tags. Existing values are kept, so an old
    /// spreadsheet cannot overwrite details someone typed more recently. Returns the fields changed.
    /// </summary>
    public static List<string> FillBlanks(Contact contact, ContactDetails details)
    {
        var changed = new List<string>();
        void Fill(string label, string? current, string? value, Action<string> set)
        {
            if (string.IsNullOrEmpty(current) && !string.IsNullOrEmpty(value)) { set(value); changed.Add(label); }
        }
        Fill("first name", contact.FirstName, details.FirstName, v => contact.FirstName = v);
        Fill("last name", contact.LastName, details.LastName, v => contact.LastName = v);
        Fill("phone", contact.Phone, details.Phone, v => contact.Phone = v);
        Fill("company", contact.Company, details.Company, v => contact.Company = v);
        Fill("job title", contact.JobTitle, details.JobTitle, v => contact.JobTitle = v);

        var tags = MergeTags(contact.Tags, details.Tags ?? []);
        if (tags.Count != contact.Tags.Count) { contact.Tags = tags; changed.Add("tags"); }

        if (changed.Count > 0) contact.UpdatedAt = DateTimeOffset.UtcNow;
        return changed;
    }

    /// <summary>Adds tags not already present, ignoring case, up to the limit.</summary>
    public static List<string> MergeTags(IEnumerable<string> existing, IEnumerable<string> added)
    {
        var result = existing.ToList();
        foreach (var tag in added.Select(CleanTag).OfType<string>())
        {
            if (result.Count >= Contact.MaxTags) break;
            if (!result.Contains(tag, StringComparer.OrdinalIgnoreCase)) result.Add(tag);
        }
        return result;
    }

    /// <summary>Trimmed, single-spaced and shortened to the limit. Null when blank.</summary>
    public static string? CleanTag(string? tag)
    {
        var text = string.Join(' ', (tag ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (text.Length > Contact.MaxTagLength) text = text[..Contact.MaxTagLength].TrimEnd();
        return text.Length == 0 ? null : text;
    }

    public static string DisplayName(string? first, string? last, string email)
    {
        var name = $"{first} {last}".Trim();
        return name.Length > 0 ? name : email;
    }
}
