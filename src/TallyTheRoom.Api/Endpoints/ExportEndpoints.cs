using TallyTheRoom.Core.Data;

namespace TallyTheRoom.Api.Endpoints;

/// <summary>GET /api/export/{resource}?format=csv|xlsx, with the same filters as the page being exported.</summary>
public static class ExportEndpoints
{
    public static void MapExport(this RouteGroupBuilder api)
    {
        api.MapGet("/export/contacts", (string? format, [AsParameters] ContactEndpoints.ContactFilter f,
                ICurrentOrg current, AppDbContext db, CancellationToken ct) =>
            Format(format) is { } fmt ? ContactEndpoints.Export(fmt, f, current, db, ct) : Task.FromResult(BadFormat));
        // Attendees and reports are added with events.
    }

    private static string? Format(string? format) => (format ?? "csv").ToLowerInvariant() switch
    {
        "csv" => "csv", "xlsx" => "xlsx", _ => null,
    };

    private static readonly IResult BadFormat = Validation.Error("format", "Choose csv or xlsx.");
}
