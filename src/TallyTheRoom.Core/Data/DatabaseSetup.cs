using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace TallyTheRoom.Core.Data;

public static class DatabaseSetup
{
    public static IServiceCollection AddAppDatabase(this IServiceCollection services, IConfiguration config)
    {
        // Read lazily so that tests and hosts can supply configuration after this call.
        services.AddDbContext<AppDbContext>((sp, o) => o
            .UseNpgsql(new NpgsqlConnectionStringBuilder(ConnectionString(sp.GetRequiredService<IConfiguration>()))
            {
                // Kerberos encryption is not used, and its library is missing from the Docker images.
                GssEncryptionMode = GssEncryptionMode.Disable,
            }.ConnectionString)
            .UseSnakeCaseNamingConvention());
        return services;
    }

    /// <summary>
    /// Accepts a normal .NET connection string (ConnectionStrings:Default) or the
    /// postgres:// URL that most hosts provide as DATABASE_URL.
    /// </summary>
    public static string ConnectionString(IConfiguration config)
    {
        var value = config.GetConnectionString("Default");
        if (string.IsNullOrWhiteSpace(value)) value = config["DATABASE_URL"];
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidOperationException("Set ConnectionStrings__Default or DATABASE_URL.");

        if (!value.StartsWith("postgres://") && !value.StartsWith("postgresql://")) return value;

        var uri = new Uri(value);
        var login = uri.UserInfo.Split(':', 2);
        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.Port > 0 ? uri.Port : 5432,
            Database = uri.AbsolutePath.TrimStart('/'),
            Username = Uri.UnescapeDataString(login[0]),
            Password = login.Length > 1 ? Uri.UnescapeDataString(login[1]) : null,
        };
        foreach (var pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = pair.Split('=', 2);
            if (kv[0] == "sslmode" && kv.Length == 2)
                builder.SslMode = Enum.Parse<SslMode>(kv[1].Replace("-", ""), ignoreCase: true);
        }
        return builder.ConnectionString;
    }
}
