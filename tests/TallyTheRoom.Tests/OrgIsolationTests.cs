using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TallyTheRoom.Core.Data;
using TallyTheRoom.Core.Entities;

namespace TallyTheRoom.Tests;

[Collection("app")]
public class OrgIsolationTests(AppFixture app)
{
    private async Task<HttpClient> AddStaffAsync(AppFixture.Account admin, string email, string role = "staff")
    {
        (await admin.Client.PostAsJsonAsync("/api/team/invite", new { email, role })).EnsureSuccessStatusCode();
        var staff = app.Browser();
        var r = await staff.PostAsJsonAsync("/api/auth/accept-invite",
            new { token = await app.EmailedTokenAsync(email), name = "Tom", password = AppFixture.Password });
        r.EnsureSuccessStatusCode();
        return staff;
    }

    [Fact]
    public async Task One_organisation_cannot_see_or_remove_anything_in_another()
    {
        var (a, b) = (await app.SignUpAsync(), await app.SignUpAsync());
        await b.Client.PostAsJsonAsync("/api/team/invite", new { email = AppFixture.Email(), role = "staff" });
        var teamB = await b.Client.JsonAsync("/api/team");
        var memberId = teamB.GetProperty("members")[0].GetProperty("id").GetString();
        var inviteId = teamB.GetProperty("invites")[0].GetProperty("id").GetString();

        var teamA = await a.Client.JsonAsync("/api/team");
        Assert.Equal(a.Email, Assert.Single(teamA.GetProperty("members").EnumerateArray()).GetProperty("email").GetString());
        Assert.Empty(teamA.GetProperty("invites").EnumerateArray());

        Assert.Equal(HttpStatusCode.NotFound, (await a.Client.DeleteAsync($"/api/team/{memberId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await a.Client.DeleteAsync($"/api/team/invites/{inviteId}")).StatusCode);

        // Organisation B is untouched.
        var after = await b.Client.JsonAsync("/api/team");
        Assert.Equal(1, after.GetProperty("members").GetArrayLength());
        Assert.Equal(1, after.GetProperty("invites").GetArrayLength());
    }

    [Fact]
    public async Task Every_organisation_owned_table_is_filtered()
    {
        var unfiltered = await app.WithDbAsync(db => Task.FromResult(db.Model.GetEntityTypes()
            .Where(t => t.FindProperty("OrgId") is not null && t.GetDeclaredQueryFilters().Count == 0)
            .Select(t => t.Name).ToList()));
        Assert.Empty(unfiltered);
    }

    private sealed class FixedOrg(Guid id) : ICurrentOrg { public Guid? OrgId => id; }

    [Fact]
    public async Task The_database_layer_refuses_writes_to_another_organisation()
    {
        var connection = await app.WithDbAsync(db => Task.FromResult(db.Database.GetConnectionString()));
        var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection).UseSnakeCaseNamingConvention().Options;
        await using var db = new AppDbContext(options, new FixedOrg(Guid.NewGuid()));
        db.Users.Add(new User { OrgId = Guid.NewGuid(), Email = AppFixture.Email(), Name = "X" });
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Invited_staff_join_the_right_organisation_but_cannot_use_admin_actions()
    {
        var a = await app.SignUpAsync();
        var email = AppFixture.Email();
        var staff = await AddStaffAsync(a, email);

        var me = await staff.JsonAsync("/api/auth/me");
        Assert.Equal("staff", me.GetProperty("role").GetString());
        Assert.Equal(a.Slug, me.GetProperty("org").GetProperty("slug").GetString());

        Assert.Equal(HttpStatusCode.Forbidden, (await staff.PatchAsJsonAsync("/api/org", new { name = "Nope" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await staff.PostAsJsonAsync("/api/team/invite", new { email = AppFixture.Email() })).StatusCode);
    }

    [Fact]
    public async Task Removing_a_team_member_ends_their_session()
    {
        var a = await app.SignUpAsync();
        var staff = await AddStaffAsync(a, AppFixture.Email());
        var id = (await staff.JsonAsync("/api/auth/me")).GetProperty("id").GetString();
        Assert.Equal(HttpStatusCode.NoContent, (await a.Client.DeleteAsync($"/api/team/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await staff.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Admin_can_update_settings_but_not_take_another_slug()
    {
        var (a, b) = (await app.SignUpAsync(), await app.SignUpAsync());
        var ok = await a.Client.PatchAsJsonAsync("/api/org", new { name = "Leeds Training", brandColour = "#0e7490" });
        var org = await ok.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Leeds Training", org.GetProperty("name").GetString());
        Assert.Equal("#0E7490", org.GetProperty("brandColour").GetString());
        Assert.Equal(a.Slug, org.GetProperty("slug").GetString());

        Assert.Equal(HttpStatusCode.Conflict, (await a.Client.PatchAsJsonAsync("/api/org", new { slug = b.Slug })).StatusCode);
    }
}
