using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TallyTheRoom.Core.Data;
using Testcontainers.PostgreSql;

namespace TallyTheRoom.Tests;

/// <summary>The real API against a real, disposable PostgreSQL database.</summary>
public class AppFixture : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Default", _postgres.GetConnectionString());
        builder.UseSetting("Database:MigrateOnStartup", "true");
        builder.UseSetting("App:BaseUrl", "https://app.test");
        builder.UseSetting("App:AuthRequestsPerMinute", "10000");
    }

    public Task InitializeAsync() => _postgres.StartAsync();
    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    /// <summary>A separate browser: its own cookies, and the header the web app always sends.</summary>
    public HttpClient Browser()
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "test");
        return client;
    }

    public record Account(HttpClient Client, string Email, string Slug);
    public const string Password = "correct horse battery";
    public static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..20].TrimEnd('-');
    public static string Email() => $"{Unique("p")}@example.com";

    public async Task<Account> SignUpAsync()
    {
        var client = Browser();
        var (slug, email) = (Unique("org"), Email());
        var response = await client.PostAsJsonAsync("/api/auth/register",
            new { orgName = "Org " + slug, slug, name = "Sarah", email, password = Password });
        response.EnsureSuccessStatusCode();
        return new(client, email, slug);
    }

    public async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> work)
    {
        await using var scope = Services.CreateAsyncScope();
        return await work(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    public async Task<string> EmailedTokenAsync(string to)
    {
        var html = await WithDbAsync(db => db.OutboxEmails.Where(e => e.ToEmail == to)
            .OrderByDescending(e => e.CreatedAt).Select(e => e.BodyHtml).FirstAsync());
        return Regex.Match(html, "#([A-Za-z0-9_-]{43})\"").Groups[1].Value;
    }
}

[CollectionDefinition("app")]
public class AppCollection : ICollectionFixture<AppFixture>;

public static class HttpExtensions
{
    public static async Task<JsonElement> JsonAsync(this HttpClient client, string url) =>
        await client.GetFromJsonAsync<JsonElement>(url);
}
