using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using TallyTheRoom.Api.Auth;
using TallyTheRoom.Core.Data;
using TallyTheRoom.Core.Entities;

namespace TallyTheRoom.Api.Endpoints;

public static class OrgEndpoints
{
    public record OrgResponse(string Name, string Slug, string BrandColour, string? LogoUrl, string SenderName, string Timezone);
    /// <summary>Fields left out of the request are unchanged.</summary>
    public record OrgUpdate(string? Name, string? Slug, string? BrandColour, string? SenderName);
    public record InviteRequest(string? Email, UserRole Role = UserRole.Staff);

    public static void MapOrg(this RouteGroupBuilder api)
    {
        api.MapGet("/org", async (ICurrentOrg current, AppDbContext db, CancellationToken ct) =>
            ToResponse(await db.Organisations.SingleAsync(o => o.Id == current.OrgId, ct)));

        api.MapPatch("/org", async (OrgUpdate r, ICurrentOrg current, AppDbContext db, CancellationToken ct) =>
        {
            var org = await db.Organisations.SingleAsync(o => o.Id == current.OrgId, ct);
            var v = new Validation();
            if (r.Name is not null) org.Name = v.Text("name", "a name", r.Name, 120);
            if (r.Slug is not null) org.Slug = v.Slug("slug", r.Slug);
            if (r.BrandColour is not null) org.BrandColour = v.Colour("brandColour", r.BrandColour);
            if (r.SenderName is not null) org.SenderName = v.Text("senderName", "a sender name", r.SenderName, 120);
            if (v.Failed) return v.Result;
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException ex) when (Validation.UniqueViolation(ex) is not null)
            {
                return Validation.Error("slug", "This web address is taken. Choose another.", 409);
            }
            return Results.Ok(ToResponse(org));
        }).RequireAuthorization("admin");
    }

    private static OrgResponse ToResponse(Organisation o) =>
        new(o.Name, o.Slug, o.BrandColour, o.LogoUrl, o.SenderName, o.Timezone);

    public static void MapTeam(this RouteGroupBuilder api)
    {
        api.MapGet("/team", async (AppDbContext db, CancellationToken ct) => new
        {
            Members = await db.Users.OrderBy(u => u.Name)
                .Select(u => new { u.Id, u.Name, u.Email, u.Role }).ToListAsync(ct),
            Invites = await db.StaffInvites.OrderBy(i => i.Email)
                .Select(i => new { i.Id, i.Email, i.Role, i.ExpiresAt }).ToListAsync(ct),
        });

        var admin = api.MapGroup("/team").RequireAuthorization("admin");

        // Inviting the same address again replaces the old link.
        admin.MapPost("/invite", async (InviteRequest r, ICurrentOrg current, AppDbContext db, AccountEmails emails, CancellationToken ct) =>
        {
            var v = new Validation();
            var email = v.Email("email", r.Email);
            if (v.Failed) return v.Result;
            if (await db.Users.IgnoreQueryFilters().AnyAsync(u => u.Email == email, ct))
                return Validation.Error("email", "This person already has a TallyTheRoom account.", 409);

            var token = Tokens.Create();
            var invite = await db.StaffInvites.SingleOrDefaultAsync(i => i.Email == email, ct);
            if (invite is null) db.StaffInvites.Add(invite = new StaffInvite { Email = email, TokenHash = "" });
            invite.Role = r.Role;
            invite.TokenHash = Tokens.Hash(token);
            invite.ExpiresAt = DateTimeOffset.UtcNow.AddDays(7);
            var orgName = await db.Organisations.Where(o => o.Id == current.OrgId).Select(o => o.Name).SingleAsync(ct);
            emails.QueueInvite(email, orgName, token);
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException ex) when (Validation.UniqueViolation(ex) is not null)
            {
                return Validation.Error("email", "This person has just been invited.", 409);
            }
            return Results.Created("/api/team", new { invite.Id, invite.Email, invite.Role, invite.ExpiresAt });
        });

        admin.MapDelete("/invites/{id:guid}", async (Guid id, AppDbContext db, CancellationToken ct) =>
            await db.StaffInvites.Where(i => i.Id == id).ExecuteDeleteAsync(ct) == 0
                ? Results.NotFound() : Results.NoContent());

        admin.MapDelete("/{id:guid}", async (Guid id, ClaimsPrincipal me, AppDbContext db, CancellationToken ct) =>
        {
            // Admins cannot remove themselves, so an organisation always keeps at least one.
            if (id == me.UserId()) return Results.Problem(title: "You cannot remove your own account.", statusCode: 400);
            return await db.Users.Where(u => u.Id == id).ExecuteDeleteAsync(ct) == 0
                ? Results.NotFound() : Results.NoContent();
        });
    }
}
