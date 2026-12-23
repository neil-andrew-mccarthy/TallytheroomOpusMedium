using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace TallyTheRoom.Tests;

[Collection("app")]
public class AccountTests(AppFixture app)
{
    private static Task<HttpResponseMessage> Login(HttpClient c, string email, string password) =>
        c.PostAsJsonAsync("/api/auth/login", new { email, password });

    private static async Task<HttpStatusCode> Me(HttpClient c) => (await c.GetAsync("/api/auth/me")).StatusCode;

    [Fact]
    public async Task Signup_signs_in_as_admin_and_logout_ends_the_session()
    {
        var a = await app.SignUpAsync();
        var me = await a.Client.JsonAsync("/api/auth/me");
        Assert.Equal("admin", me.GetProperty("role").GetString());
        Assert.Equal(a.Slug, me.GetProperty("org").GetProperty("slug").GetString());

        Assert.Equal(HttpStatusCode.NoContent, (await a.Client.PostAsync("/api/auth/logout", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await Me(a.Client));
    }

    [Fact]
    public async Task Login_ignores_email_case_and_rejects_a_wrong_password()
    {
        var a = await app.SignUpAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(app.Browser(), a.Email, "wrong password")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(app.Browser(), AppFixture.Email(), AppFixture.Password)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Login(app.Browser(), a.Email.ToUpperInvariant(), AppFixture.Password)).StatusCode);
    }

    [Fact]
    public async Task Signup_reports_a_taken_slug_or_email_against_the_right_field()
    {
        var a = await app.SignUpAsync();
        async Task<JsonElement> Try(string slug, string email)
        {
            var r = await app.Browser().PostAsJsonAsync("/api/auth/register",
                new { orgName = "X", slug, name = "Y", email, password = AppFixture.Password });
            Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
            return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors");
        }
        Assert.True((await Try(a.Slug, AppFixture.Email())).TryGetProperty("slug", out _));
        Assert.True((await Try(AppFixture.Unique("org"), a.Email)).TryGetProperty("email", out _));
    }

    [Fact]
    public async Task Signup_validates_every_field()
    {
        var r = await app.Browser().PostAsJsonAsync("/api/auth/register",
            new { orgName = " ", slug = "Bad Slug", name = "", email = "nope", password = "short" });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        var errors = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors");
        Assert.Equal(5, errors.EnumerateObject().Count());
    }

    [Fact]
    public async Task Password_reset_works_once_and_signs_out_existing_sessions()
    {
        var a = await app.SignUpAsync();
        var browser = app.Browser();
        await browser.PostAsJsonAsync("/api/auth/forgot-password", new { email = a.Email });
        var token = await app.EmailedTokenAsync(a.Email);
        Task<HttpResponseMessage> Reset() =>
            browser.PostAsJsonAsync("/api/auth/reset-password", new { token, password = "a brand new password" });

        Assert.Equal(HttpStatusCode.NoContent, (await Reset()).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Reset()).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await Me(a.Client));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(browser, a.Email, AppFixture.Password)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Login(browser, a.Email, "a brand new password")).StatusCode);
    }

    [Fact]
    public async Task Forgot_password_does_not_reveal_whether_an_account_exists()
    {
        var r = await app.Browser().PostAsJsonAsync("/api/auth/forgot-password", new { email = AppFixture.Email() });
        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);
    }

    [Fact]
    public async Task Changes_without_the_csrf_header_are_refused()
    {
        var r = await app.CreateClient().PostAsJsonAsync("/api/auth/login", new { email = "a@b.com", password = "x" });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Theory]
    [InlineData("/api/org")]
    [InlineData("/api/team")]
    [InlineData("/api/auth/me")]
    public async Task Signed_out_requests_get_401(string url) =>
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.Browser().GetAsync(url)).StatusCode);
}
