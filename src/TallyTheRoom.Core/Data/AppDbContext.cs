using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using TallyTheRoom.Core.Entities;

namespace TallyTheRoom.Core.Data;

/// <summary>The organisation the current work is for. Null when nobody is signed in.</summary>
public interface ICurrentOrg
{
    Guid? OrgId { get; }
}

/// <summary>Used by the worker and by tooling, where there is no signed-in user.</summary>
public sealed class NoCurrentOrg : ICurrentOrg
{
    public Guid? OrgId => null;
}

public class AppDbContext(DbContextOptions<AppDbContext> options, ICurrentOrg currentOrg)
    : DbContext(options), IDataProtectionKeyContext
{
    public DbSet<Organisation> Organisations => Set<Organisation>();
    public DbSet<User> Users => Set<User>();
    public DbSet<StaffInvite> StaffInvites => Set<StaffInvite>();
    public DbSet<PasswordReset> PasswordResets => Set<PasswordReset>();
    public DbSet<OutboxEmail> OutboxEmails => Set<OutboxEmail>();
    public DbSet<Contact> Contacts => Set<Contact>();
    public DbSet<Activity> Activities => Set<Activity>();
    public DbSet<Import> Imports => Set<Import>();
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    private Guid? CurrentOrgId => currentOrg.OrgId;

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Organisation>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(120);
            e.Property(x => x.Slug).HasMaxLength(50);
            e.Property(x => x.BrandColour).HasMaxLength(7);
            e.Property(x => x.SenderName).HasMaxLength(120);
            e.Property(x => x.Timezone).HasMaxLength(64);
            e.HasIndex(x => x.Slug).IsUnique();
        });

        var role = new ValueConverter<UserRole, string>(
            v => v == UserRole.Admin ? "admin" : "staff",
            v => v == "admin" ? UserRole.Admin : UserRole.Staff);

        model.Entity<User>(e =>
        {
            e.Property(x => x.Email).HasMaxLength(254);
            e.Property(x => x.Name).HasMaxLength(120);
            e.Property(x => x.Role).HasConversion(role).HasMaxLength(10);
            e.HasIndex(x => x.Email).IsUnique();
        });

        model.Entity<StaffInvite>(e =>
        {
            e.Property(x => x.Email).HasMaxLength(254);
            e.Property(x => x.Role).HasConversion(role).HasMaxLength(10);
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => new { x.OrgId, x.Email }).IsUnique();
        });

        model.Entity<PasswordReset>(e =>
        {
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            // Matches the filter on User. Reset links are used signed out, so callers ignore filters explicitly.
            e.HasQueryFilter(x => x.User!.OrgId == CurrentOrgId);
        });

        model.Entity<OutboxEmail>(e =>
            e.HasIndex(x => x.NextAttemptAt).HasFilter("sent_at IS NULL AND failed_at IS NULL"));

        model.Entity<Contact>(e =>
        {
            e.Property(x => x.Email).HasMaxLength(254);
            e.Property(x => x.FirstName).HasMaxLength(100);
            e.Property(x => x.LastName).HasMaxLength(100);
            e.Property(x => x.Phone).HasMaxLength(40);
            e.Property(x => x.Company).HasMaxLength(200);
            e.Property(x => x.JobTitle).HasMaxLength(200);
            e.Property(x => x.MarketingConsentSource).HasMaxLength(20);
            e.Property(x => x.WarmthStatus).HasConversion(new ValueConverter<WarmthStatus, string>(
                v => v == WarmthStatus.Hot ? "hot" : v == WarmthStatus.Warm ? "warm" : "cold",
                v => v == "hot" ? WarmthStatus.Hot : v == "warm" ? WarmthStatus.Warm : WarmthStatus.Cold)).HasMaxLength(10);
            e.HasIndex(x => new { x.OrgId, x.Email }).IsUnique();
            e.HasIndex(x => x.Tags).HasMethod("gin");
        });

        model.Entity<Activity>(e =>
        {
            e.Property(x => x.Type).HasMaxLength(40);
            e.Property(x => x.Description).HasMaxLength(5000);
            e.Property(x => x.MetadataJson).HasColumnType("jsonb");
            e.HasOne(x => x.Contact).WithMany().HasForeignKey(x => x.ContactId).OnDelete(DeleteBehavior.Cascade);
            // The record stays when a team member is removed.
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(x => new { x.ContactId, x.CreatedAt });
            e.HasIndex(x => new { x.OrgId, x.CreatedAt });
        });

        model.Entity<Import>(e =>
        {
            e.Property(x => x.Filename).HasMaxLength(255);
            e.Property(x => x.MappingJson).HasColumnType("jsonb");
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.SetNull);
        });

        // Applied by convention, so a new org-owned table cannot be added without its filter.
        foreach (var type in model.Model.GetEntityTypes().Select(t => t.ClrType)
                     .Where(t => typeof(IOrgScoped).IsAssignableFrom(t)).ToList())
        {
            typeof(AppDbContext)
                .GetMethod(nameof(ScopeToOrg), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .MakeGenericMethod(type).Invoke(this, [model]);
        }
    }

    private void ScopeToOrg<T>(ModelBuilder model) where T : class, IOrgScoped
    {
        model.Entity<T>().HasQueryFilter(x => x.OrgId == CurrentOrgId);
        model.Entity<T>().HasOne(typeof(Organisation), "Org").WithMany()
            .HasForeignKey(nameof(IOrgScoped.OrgId)).OnDelete(DeleteBehavior.Cascade);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        EnforceOrg();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken ct = default)
    {
        EnforceOrg();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, ct);
    }

    private void EnforceOrg()
    {
        foreach (var entry in ChangeTracker.Entries<IOrgScoped>())
        {
            if (entry.State is EntityState.Unchanged or EntityState.Detached) continue;

            if (entry.State == EntityState.Added && entry.Entity.OrgId == Guid.Empty && CurrentOrgId is { } org)
                entry.Entity.OrgId = org;

            if (entry.State == EntityState.Modified && entry.Property(x => x.OrgId).IsModified)
                throw new InvalidOperationException($"{entry.Metadata.ClrType.Name} cannot move between organisations.");

            if (entry.Entity.OrgId == Guid.Empty || (CurrentOrgId is { } current && entry.Entity.OrgId != current))
                throw new InvalidOperationException($"{entry.Metadata.ClrType.Name} does not belong to the current organisation.");
        }
    }
}
