using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;

namespace TallyTheRoom.Tests;

[Collection("app")]
public class ContactTests(AppFixture app)
{
    private static MultipartFormDataContent Form(string filename, byte[] file, string? mapping = null, bool confirm = false)
    {
        var form = new MultipartFormDataContent { { new ByteArrayContent(file), "file", filename } };
        if (mapping is not null) form.Add(new StringContent(mapping), "mapping");
        if (confirm) form.Add(new StringContent("true"), "confirmPermission");
        return form;
    }

    private static byte[] Csv(string text) => Encoding.UTF8.GetBytes(text.Replace("\n", "\r\n"));

    private static async Task<JsonElement> PreviewAsync(HttpClient c, string filename, byte[] file)
    {
        var r = await c.PostAsync("/api/import/preview", Form(filename, file));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return await r.Content.ReadFromJsonAsync<JsonElement>();
    }

    /// <summary>Imports with the suggested mapping, as a user who accepts it would.</summary>
    private static async Task<JsonElement> ImportAsync(HttpClient c, string csv, bool confirm = false, string filename = "people.csv")
    {
        var file = Csv(csv);
        var mapping = (await PreviewAsync(c, filename, file)).GetProperty("mapping").GetRawText();
        var r = await c.PostAsync("/api/import/commit", Form(filename, file, mapping, confirm));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return await r.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<string> ContactIdAsync(HttpClient c, string email) =>
        (await c.JsonAsync($"/api/contacts?q={Uri.EscapeDataString(email)}"))
        .GetProperty("items")[0].GetProperty("id").GetString()!;

    [Fact]
    public async Task Preview_maps_common_headers_and_shows_sample_rows()
    {
        var a = await app.SignUpAsync();
        var preview = await PreviewAsync(a.Client, "bookings.csv",
            Csv("Delegate Name,E-mail Address,Organisation,Mobile No,Course,Notes\nJo Bloggs,jo@example.com,Acme,07700 900123,Difficult Conversations,x\n"));

        Assert.Equal(1, preview.GetProperty("rowCount").GetInt32());
        Assert.Equal(new string?[] { "full_name", "email", "company", "phone", "tags", null },
            preview.GetProperty("mapping").EnumerateArray().Select(m => m.GetString()).ToArray());
        Assert.Equal("jo@example.com", preview.GetProperty("samples")[0][1].GetString());
    }

    [Fact]
    public async Task Import_creates_merges_and_skips_without_duplicating_anyone()
    {
        var a = await app.SignUpAsync();
        await ImportAsync(a.Client, "Email,First name,Last name,Company\nsam@example.com,Sam,Smith,Old Co\n");

        var summary = await ImportAsync(a.Client, """
            Email,First name,Last name,Company,Phone,Tags
            SAM@example.com,Samuel,Smith,New Co,0113 496 0000,Leadership
            ana@example.com,Ana,,Beta Ltd,,Leadership; In-house
            ana@example.com,,Silva,,0113 496 0001,Managers
            not-an-email,Bad,Row,,,
            ,No,Email,,,
            """);

        Assert.Equal(1, summary.GetProperty("created").GetInt32());
        Assert.Equal(2, summary.GetProperty("merged").GetInt32());
        Assert.Equal(2, summary.GetProperty("skipped").GetInt32());
        Assert.Equal([5, 6], summary.GetProperty("skippedRows").EnumerateArray().Select(s => s.GetProperty("row").GetInt32()));

        var orgId = Guid.Parse((await a.Client.JsonAsync("/api/auth/me")).GetProperty("org").GetProperty("id").GetString()!);
        var contacts = await app.WithDbAsync(db => db.Contacts.IgnoreQueryFilters().Where(c => c.OrgId == orgId).ToListAsync());
        Assert.Equal(2, contacts.Count);
        var sam = Assert.Single(contacts, c => c.Email == "sam@example.com");
        // Existing details are kept and blanks are filled in.
        Assert.Equal("Sam", sam.FirstName);
        Assert.Equal("Old Co", sam.Company);
        Assert.Equal("0113 496 0000", sam.Phone);
        Assert.Equal(["Leadership"], sam.Tags);

        var ana = Assert.Single(contacts, c => c.Email == "ana@example.com");
        Assert.Equal(("Ana", "Silva", "0113 496 0001"), (ana.FirstName, ana.LastName, ana.Phone));
        Assert.Equal(["Leadership", "In-house", "Managers"], ana.Tags);
        Assert.Null(ana.MarketingConsentAt);
    }

    [Fact]
    public async Task Confirming_permission_on_import_allows_marketing_email()
    {
        var a = await app.SignUpAsync();
        await ImportAsync(a.Client, "Email\nyes@example.com\n", confirm: true);
        var id = await ContactIdAsync(a.Client, "yes@example.com");
        var contact = await a.Client.JsonAsync($"/api/contacts/{id}");
        Assert.NotEqual(JsonValueKind.Null, contact.GetProperty("marketingConsentAt").ValueKind);
        Assert.Equal("import", contact.GetProperty("marketingConsentSource").GetString());
    }

    [Fact]
    public async Task Import_reads_xlsx_files()
    {
        var a = await app.SignUpAsync();
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("Attendees");
        sheet.Cell(1, 1).Value = "Surname";
        sheet.Cell(1, 2).Value = "Forename";
        sheet.Cell(1, 3).Value = "Email";
        sheet.Cell(2, 1).Value = "Patel";
        sheet.Cell(2, 2).Value = "Priya";
        sheet.Cell(2, 3).Value = "priya@example.com";
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);

        var preview = await PreviewAsync(a.Client, "history.xlsx", stream.ToArray());
        var mapping = preview.GetProperty("mapping").GetRawText();
        Assert.Equal("""["last_name","first_name","email"]""", mapping);
        var r = await a.Client.PostAsync("/api/import/commit", Form("history.xlsx", stream.ToArray(), mapping));
        Assert.Equal(1, (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("created").GetInt32());

        var row = (await a.Client.JsonAsync("/api/contacts")).GetProperty("items")[0];
        Assert.Equal("Priya", row.GetProperty("firstName").GetString());
    }

    [Fact]
    public async Task Import_rejects_a_mapping_without_an_email_column_and_unsupported_files()
    {
        var a = await app.SignUpAsync();
        var r = await a.Client.PostAsync("/api/import/commit", Form("x.csv", Csv("Email,Name\na@example.com,A\n"), """[null,"full_name"]"""));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("mapping", await r.Content.ReadAsStringAsync());

        var bad = await a.Client.PostAsync("/api/import/preview", Form("x.pdf", [1, 2, 3]));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    [Fact]
    public async Task Two_thousand_rows_import_in_under_30_seconds()
    {
        var a = await app.SignUpAsync();
        var csv = new StringBuilder("Email,First Name,Last Name,Company,Job Title\n");
        for (var i = 0; i < 2000; i++) csv.Append($"person{i}@example.com,First{i},Last{i},Company {i % 40},Manager\n");
        // A few repeats, which must merge rather than duplicate.
        for (var i = 0; i < 50; i++) csv.Append($"PERSON{i}@example.com,,,,\n");

        var timer = Stopwatch.StartNew();
        var summary = await ImportAsync(a.Client, csv.ToString());
        timer.Stop();

        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(30), $"Took {timer.Elapsed}");
        Assert.Equal(2000, summary.GetProperty("created").GetInt32());
        Assert.Equal(50, summary.GetProperty("merged").GetInt32());
        Assert.Equal(2000, (await a.Client.JsonAsync("/api/contacts")).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Contacts_can_be_searched_filtered_by_tag_and_paged()
    {
        var a = await app.SignUpAsync();
        var csv = new StringBuilder("Email,Name,Company,Tags\n");
        for (var i = 0; i < 60; i++) csv.Append($"p{i}@example.com,Person {i},{(i < 3 ? "Northwind" : "Other")},{(i % 2 == 0 ? "Even" : "Odd")}\n");
        await ImportAsync(a.Client, csv.ToString());

        var all = await a.Client.JsonAsync("/api/contacts");
        Assert.Equal(60, all.GetProperty("total").GetInt32());
        Assert.Equal(50, all.GetProperty("items").GetArrayLength());
        Assert.Equal(10, (await a.Client.JsonAsync("/api/contacts?page=2")).GetProperty("items").GetArrayLength());

        Assert.Equal(3, (await a.Client.JsonAsync("/api/contacts?q=northwind")).GetProperty("total").GetInt32());
        Assert.Equal(30, (await a.Client.JsonAsync("/api/contacts?tag=Even")).GetProperty("total").GetInt32());
        Assert.Equal(0, (await a.Client.JsonAsync("/api/contacts?warmth=hot")).GetProperty("total").GetInt32());
        // % is matched literally, not as a wildcard.
        Assert.Equal(0, (await a.Client.JsonAsync("/api/contacts?q=%25")).GetProperty("total").GetInt32());

        var tags = await a.Client.GetFromJsonAsync<string[]>("/api/contacts/tags") ?? [];
        Assert.Equal(["Even", "Odd"], tags);
    }

    [Fact]
    public async Task Edits_notes_and_tags_appear_on_the_timeline_newest_first()
    {
        var a = await app.SignUpAsync();
        await ImportAsync(a.Client, "Email,Name\nlee@example.com,Lee Jones\ntaken@example.com,T\n");
        var id = await ContactIdAsync(a.Client, "lee@example.com");

        var update = await a.Client.PatchAsJsonAsync($"/api/contacts/{id}", new { company = "Acme", jobTitle = "Head of L&D" });
        Assert.Equal("Acme", (await update.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("company").GetString());
        var conflict = await a.Client.PatchAsJsonAsync($"/api/contacts/{id}", new { email = "Taken@example.com" });
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);

        Assert.Equal(HttpStatusCode.Created,
            (await a.Client.PostAsJsonAsync($"/api/contacts/{id}/notes", new { body = "Asked about in-house training." })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await a.Client.PostAsJsonAsync($"/api/contacts/{id}/notes", new { body = "  " })).StatusCode);
        var tagged = await a.Client.PostAsJsonAsync("/api/contacts/tags", new { ids = new[] { id }, add = new[] { "VIP" } });
        Assert.Equal(1, (await tagged.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("updated").GetInt32());

        var timeline = (await a.Client.JsonAsync($"/api/contacts/{id}/timeline")).GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(["tagged", "note", "contact_updated", "imported"], timeline.Select(t => t.GetProperty("type").GetString()));
        Assert.Equal("Sarah", timeline[1].GetProperty("userName").GetString());
        Assert.Equal("Changed company, job title", timeline[2].GetProperty("description").GetString());
    }

    [Fact]
    public async Task Export_downloads_the_filtered_list_with_uk_dates_and_safe_cells()
    {
        var a = await app.SignUpAsync();
        await ImportAsync(a.Client, "Email,Name,Company,Tags\nx@example.com,Ex Ample,=HYPERLINK(\"http://evil\"),Keep\ny@example.com,Why Not,Fine,Drop\n");

        var r = await a.Client.GetAsync("/api/export/contacts?format=csv&tag=Keep");
        Assert.Equal("text/csv", r.Content.Headers.ContentType?.MediaType);
        var bytes = await r.Content.ReadAsByteArrayAsync();
        Assert.Equal(Encoding.UTF8.GetPreamble(), bytes[..3]);
        var lines = Encoding.UTF8.GetString(bytes[3..]).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.StartsWith("Email,First name,Last name", lines[0]);
        Assert.Contains("'=HYPERLINK", lines[1]);
        var today = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Europe/London"));
        Assert.Contains(today.ToString("dd/MM/yyyy"), lines[1]);

        var xlsx = await a.Client.GetAsync("/api/export/contacts?format=xlsx");
        using var workbook = new XLWorkbook(await xlsx.Content.ReadAsStreamAsync());
        var sheet = workbook.Worksheet(1);
        Assert.Equal(3, sheet.LastRowUsed()!.RowNumber());
        Assert.Equal("dd/mm/yyyy", sheet.Cell(2, 12).Style.DateFormat.Format);
        Assert.DoesNotContain(sheet.CellsUsed(), c => c.HasFormula);

        Assert.Equal(HttpStatusCode.BadRequest, (await a.Client.GetAsync("/api/export/contacts?format=pdf")).StatusCode);
    }

    [Fact]
    public async Task Another_organisations_contacts_return_404_and_never_appear()
    {
        var (a, b) = (await app.SignUpAsync(), await app.SignUpAsync());
        await ImportAsync(b.Client, "Email,Name,Tags\nsecret@example.com,Secret Person,Hidden\n");
        await ImportAsync(a.Client, "Email\nmine@example.com\n");
        var id = await ContactIdAsync(b.Client, "secret@example.com");

        Assert.Equal(HttpStatusCode.NotFound, (await a.Client.GetAsync($"/api/contacts/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await a.Client.GetAsync($"/api/contacts/{id}/timeline")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await a.Client.PatchAsJsonAsync($"/api/contacts/{id}", new { company = "Hacked" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await a.Client.PostAsJsonAsync($"/api/contacts/{id}/notes", new { body = "Hi" })).StatusCode);
        var tag = await a.Client.PostAsJsonAsync("/api/contacts/tags", new { ids = new[] { id }, add = new[] { "Hacked" } });
        Assert.Equal(0, (await tag.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("updated").GetInt32());

        Assert.Equal(1, (await a.Client.JsonAsync("/api/contacts")).GetProperty("total").GetInt32());
        Assert.DoesNotContain("Hidden", await a.Client.GetStringAsync("/api/contacts/tags"));
        Assert.DoesNotContain("secret@", await a.Client.GetStringAsync("/api/export/contacts?format=csv"));
        Assert.Equal(1, (await a.Client.JsonAsync("/api/import/history")).GetArrayLength());

        // B's contact is untouched, and importing the same email into A creates A's own record.
        var theirs = await b.Client.JsonAsync($"/api/contacts/{id}");
        Assert.Equal(JsonValueKind.Null, theirs.GetProperty("company").ValueKind);
        Assert.DoesNotContain("Hacked", theirs.GetProperty("tags").GetRawText());
        Assert.Equal(1, (await ImportAsync(a.Client, "Email\nsecret@example.com\n")).GetProperty("created").GetInt32());
    }
}
