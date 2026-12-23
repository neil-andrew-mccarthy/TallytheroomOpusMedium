using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using TallyTheRoom.Core.Data;
using TallyTheRoom.Core.Entities;

namespace TallyTheRoom.Api.Auth;

public class HttpCurrentOrg(IHttpContextAccessor accessor) : ICurrentOrg
{
    public Guid? OrgId =>
        Guid.TryParse(accessor.HttpContext?.User.FindFirstValue(Session.OrgClaim), out var id) ? id : null;
}

public static class Session
{
    public const string OrgClaim = "org_id";
    private const string VersionClaim = "session_version";

    public static Guid UserId(this ClaimsPrincipal user) =>
        Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public static Task SignInAsync(HttpContext http, User user)
    {
        var identity = new ClaimsIdentity(
        [
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Role, user.Role == UserRole.Admin ? "admin" : "staff"),
            new(OrgClaim, user.OrgId.ToString()),
            new(VersionClaim, user.SessionVersion.ToString()),
        ], CookieAuthenticationDefaults.AuthenticationScheme);
        return http.SignInAsync(new ClaimsPrincipal(identity), new AuthenticationProperties { IsPersistent = true });
    }

    /// <summary>Ends a session as soon as its user is removed, changes role or changes password.</summary>
    public static async Task ValidateAsync(CookieValidatePrincipalContext context)
    {
        var db = context.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
        var principal = context.Principal!;
        var id = principal.UserId();
        // Filters are ignored because the request's user, and so its organisation, is not set yet.
        var user = await db.Users.IgnoreQueryFilters().Where(u => u.Id == id)
            .Select(u => new { u.OrgId, u.Role, u.SessionVersion }).SingleOrDefaultAsync();

        if (user is null
            || principal.FindFirstValue(OrgClaim) != user.OrgId.ToString()
            || principal.FindFirstValue(VersionClaim) != user.SessionVersion.ToString()
            || !principal.IsInRole(user.Role == UserRole.Admin ? "admin" : "staff"))
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync();
        }
    }
}

/// <summary>
/// Browsers will not let another site add this header without our permission, so requiring it
/// stops other sites from submitting changes using a signed-in user's cookie.
/// </summary>
public class CsrfHeaderMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext http)
    {
        var path = http.Request.Path;
        var changesData = !HttpMethods.IsGet(http.Request.Method) && !HttpMethods.IsHead(http.Request.Method);
        if (changesData && path.StartsWithSegments("/api") && !path.StartsWithSegments("/api/webhooks")
            && !http.Request.Headers.ContainsKey("X-Requested-With"))
        {
            http.Response.StatusCode = StatusCodes.Status400BadRequest;
            return http.Response.WriteAsJsonAsync(new { title = "Missing X-Requested-With header." });
        }
        return next(http);
    }
}
