using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TallyTheRoom.Api.Auth;
using TallyTheRoom.Core.Data;
using TallyTheRoom.Core.Entities;

namespace TallyTheRoom.Api.Endpoints;

public static class AuthEndpoints
{
    public record RegisterRequest(string? OrgName, string? Slug, string? Name, string? Email, string? Password);
    public record LoginRequest(string? Email, string? Password);
    public record ForgotRequest(string? Email);
    public record ResetRequest(string? Token, string? Password);
    public record InviteLookup(string? Token);
    public record AcceptInviteRequest(string? Token, string? Name, string? Password);
    public record OrgSummary(Guid Id, string Name, string Slug, string BrandColour, string? LogoUrl);
    public record MeResponse(Guid Id, string Name, string Email, UserRole Role, OrgSummary Org);

    private const string BadLink = "This link has expired or has already been used.";
    private static string? _dummyHash;

    // These run signed out, so they look users up across organisations with IgnoreQueryFilters.
    public static void MapAuth(this RouteGroupBuilder api)
    {
        var open = api.MapGroup("/auth").AllowAnonymous().RequireRateLimiting("auth");
        open.MapPost("/register", Register);
        open.MapPost("/login", Login);
        open.MapPost("/forgot-password", ForgotPassword);
        open.MapPost("/reset-password", ResetPassword);
        open.MapPost("/invite-details", InviteDetails);
        open.MapPost("/accept-invite", AcceptInvite);

        api.MapPost("/auth/logout", async (HttpContext http) =>
        {
            await http.SignOutAsync();
            return Results.NoContent();
        }).AllowAnonymous();

        api.MapGet("/auth/me", async (ClaimsPrincipal principal, AppDbContext db, CancellationToken ct) =>
        {
            var id = principal.UserId();
            var user = await db.Users.Include(u => u.Org).SingleAsync(u => u.Id == id, ct);
            return ToMe(user);
        });
    }

    private static MeResponse ToMe(User u) => new(u.Id, u.Name, u.Email, u.Role,
        new(u.Org!.Id, u.Org.Name, u.Org.Slug, u.Org.BrandColour, u.Org.LogoUrl));

    private static async Task<IResult> Register(RegisterRequest r, HttpContext http, AppDbContext db,
        IPasswordHasher<User> hasher, CancellationToken ct)
    {
        var v = new Validation();
        var orgName = v.Text("orgName", "your organisation's name", r.OrgName, 120);
        var slug = v.Slug("slug", r.Slug);
        var name = v.Text("name", "your name", r.Name, 120);
        var email = v.Email("email", r.Email);
        var password = v.Password("password", r.Password);
        if (v.Failed) return v.Result;

        // Start from a clean identity, in case someone signs up while already signed in.
        http.User = new ClaimsPrincipal();
        var org = new Organisation { Name = orgName, Slug = slug, SenderName = orgName };
        var user = new User { Org = org, OrgId = org.Id, Email = email, Name = name, Role = UserRole.Admin };
        user.PasswordHash = hasher.HashPassword(user, password);
        db.Add(user);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (Validation.UniqueViolation(ex) is { } index)
        {
            return index.Contains("slug")
                ? Validation.Error("slug", "This web address is taken. Choose another.", 409)
                : Validation.Error("email", "An account with this email already exists.", 409);
        }

        await Session.SignInAsync(http, user);
        return Results.Created("/api/auth/me", ToMe(user));
    }

    private static async Task<IResult> Login(LoginRequest r, HttpContext http, AppDbContext db,
        IPasswordHasher<User> hasher, CancellationToken ct)
    {
        var email = r.Email?.Trim().ToLowerInvariant() ?? "";
        var password = r.Password ?? "";
        var user = password.Length > 128 ? null
            : await db.Users.IgnoreQueryFilters().Include(u => u.Org).SingleOrDefaultAsync(u => u.Email == email, ct);

        // Do the same work when the account does not exist, so response times do not reveal which emails do.
        var placeholder = new User { Email = "", Name = "" };
        var hash = user?.PasswordHash ?? (_dummyHash ??= hasher.HashPassword(placeholder, Tokens.Create()));
        var result = hasher.VerifyHashedPassword(user ?? placeholder, hash, password);
        if (user is null || result == PasswordVerificationResult.Failed)
            return Results.Problem(title: "The email or password is incorrect.", statusCode: 401);

        await Session.SignInAsync(http, user);
        return Results.Ok(ToMe(user));
    }

    private static async Task<IResult> ForgotPassword(ForgotRequest r, AppDbContext db, AccountEmails emails, CancellationToken ct)
    {
        var v = new Validation();
        var email = v.Email("email", r.Email);
        if (v.Failed) return v.Result;

        var userId = await db.Users.IgnoreQueryFilters().Where(u => u.Email == email)
            .Select(u => (Guid?)u.Id).SingleOrDefaultAsync(ct);
        if (userId is { } id)
        {
            var token = Tokens.Create();
            db.PasswordResets.Add(new PasswordReset
            {
                UserId = id, TokenHash = Tokens.Hash(token), ExpiresAt = DateTimeOffset.UtcNow.AddHours(1),
            });
            emails.QueueReset(email, token);
            await db.SaveChangesAsync(ct);
        }
        // Same answer either way, so this cannot be used to discover who has an account.
        return Results.NoContent();
    }

    private static async Task<IResult> ResetPassword(ResetRequest r, AppDbContext db, IPasswordHasher<User> hasher,
        HttpContext http, CancellationToken ct)
    {
        var v = new Validation();
        var password = v.Password("password", r.Password);
        if (v.Failed) return v.Result;

        http.User = new ClaimsPrincipal();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var hash = Tokens.Hash(r.Token ?? "");
        var now = DateTimeOffset.UtcNow;
        var userId = await db.PasswordResets.IgnoreQueryFilters()
            .Where(x => x.TokenHash == hash && x.ExpiresAt > now).Select(x => (Guid?)x.UserId).SingleOrDefaultAsync(ct);
        // Deleting every link for this user is what makes the link single use: only one request can win.
        if (userId is not { } id
            || await db.PasswordResets.IgnoreQueryFilters().Where(x => x.UserId == id).ExecuteDeleteAsync(ct) == 0)
            return Results.Problem(title: BadLink, statusCode: 400);

        var user = await db.Users.IgnoreQueryFilters().SingleAsync(u => u.Id == id, ct);
        user.PasswordHash = hasher.HashPassword(user, password);
        user.SessionVersion++;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> InviteDetails(InviteLookup r, AppDbContext db, CancellationToken ct)
    {
        var hash = Tokens.Hash(r.Token ?? "");
        var now = DateTimeOffset.UtcNow;
        var invite = await db.StaffInvites.IgnoreQueryFilters().Where(i => i.TokenHash == hash && i.ExpiresAt > now)
            .Select(i => new { i.Email, OrgName = i.Org!.Name }).SingleOrDefaultAsync(ct);
        return invite is null ? Results.Problem(title: BadLink, statusCode: 404) : Results.Ok(invite);
    }

    private static async Task<IResult> AcceptInvite(AcceptInviteRequest r, HttpContext http, AppDbContext db,
        IPasswordHasher<User> hasher, CancellationToken ct)
    {
        var v = new Validation();
        var name = v.Text("name", "your name", r.Name, 120);
        var password = v.Password("password", r.Password);
        if (v.Failed) return v.Result;

        http.User = new ClaimsPrincipal();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var hash = Tokens.Hash(r.Token ?? "");
        var now = DateTimeOffset.UtcNow;
        var invite = await db.StaffInvites.IgnoreQueryFilters().Include(i => i.Org).AsNoTracking()
            .SingleOrDefaultAsync(i => i.TokenHash == hash && i.ExpiresAt > now, ct);
        if (invite is null
            || await db.StaffInvites.IgnoreQueryFilters().Where(i => i.Id == invite.Id).ExecuteDeleteAsync(ct) == 0)
            return Results.Problem(title: BadLink, statusCode: 400);

        var user = new User { OrgId = invite.OrgId, Email = invite.Email, Name = name, Role = invite.Role };
        user.PasswordHash = hasher.HashPassword(user, password);
        db.Users.Add(user);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (Validation.UniqueViolation(ex) is not null)
        {
            return Results.Problem(title: "An account with this email already exists.", statusCode: 409);
        }
        await tx.CommitAsync(ct);

        await Session.SignInAsync(http, user);
        user.Org = invite.Org;
        return Results.Ok(ToMe(user));
    }
}
