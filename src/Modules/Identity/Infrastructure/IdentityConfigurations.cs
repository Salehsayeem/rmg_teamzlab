using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rmg.Modules.Identity.Domain;

namespace Rmg.Modules.Identity.Infrastructure;

// Baseline columns are mapped inline per entity (P-2); the shared TenantEntity base arrives in Task 7.
public sealed class AppUserConfiguration : IEntityTypeConfiguration<AppUser>
{
    public void Configure(EntityTypeBuilder<AppUser> b)
    {
        b.ToTable("app_user");
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.Email).HasColumnName("email");
        b.Property(x => x.PasswordHash).HasColumnName("password_hash");
        b.Property(x => x.DisplayName).HasColumnName("display_name");
        b.Property(x => x.IsActive).HasColumnName("is_active");
        b.Property(x => x.EmailVerifiedAtUtc).HasColumnName("email_verified_at_utc");
        b.Property(x => x.VerificationTokenHash).HasColumnName("verification_token_hash");
        b.Property(x => x.VerificationTokenExpiresUtc).HasColumnName("verification_token_expires_utc");
        b.HasIndex(x => new { x.TenantId, x.Email }).IsUnique();
        // The anonymous verify lookup filters by token hash alone — indexed so it is not a table scan.
        b.HasIndex(x => x.VerificationTokenHash);
        b.Property(x => x.Revision).HasColumnName("revision").HasDefaultValue(1);
        b.Property(x => x.CreatedAtUtc).HasColumnName("created_at_utc");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.Property(x => x.UpdatedAtUtc).HasColumnName("updated_at_utc");
        b.Property(x => x.UpdatedBy).HasColumnName("updated_by");

        // xmin optimistic concurrency, like every TenantEntity (the TenantEntityConfiguration
        // convention): a writer that lost a race to another write of the same user row misses the
        // token and saves zero rows. Mutations therefore load the row TRACKED — an entity attached
        // as modified straight from a no-tracking find carries no xmin and can never match.
        b.Property<uint>("xmin").IsConcurrencyToken().ValueGeneratedOnAddOrUpdate();
    }
}

// One active invite per (tenant, email) is a service rule backed by this partial index; the token
// hash is unique (lookup key). Cross-module FK invite.tenant_id → tenant(id) is raw SQL in the
// migration (the 002_CrossModuleFks pattern — the model cannot reference across modules).
public sealed class InviteConfiguration : IEntityTypeConfiguration<Invite>
{
    public void Configure(EntityTypeBuilder<Invite> b)
    {
        b.ToTable("invite");
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.Email).HasColumnName("email");
        b.Property(x => x.RoleCodes).HasColumnName("role_codes").HasColumnType("jsonb")
            .HasConversion(
                v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null),
                v => JsonSerializer.Deserialize<List<string>>(v, (JsonSerializerOptions?)null) ?? new List<string>());
        b.Property(x => x.TokenHash).HasColumnName("token_hash");
        b.HasIndex(x => x.TokenHash).IsUnique();
        b.Property(x => x.ExpiresAtUtc).HasColumnName("expires_at_utc");
        b.Property(x => x.RevokedAtUtc).HasColumnName("revoked_at_utc");
        b.Property(x => x.AcceptedAtUtc).HasColumnName("accepted_at_utc");
        b.Property(x => x.AcceptedUserId).HasColumnName("accepted_user_id");
        b.HasIndex(x => x.TenantId)
            .HasFilter("accepted_at_utc IS NULL AND revoked_at_utc IS NULL");
        b.Property(x => x.Revision).HasColumnName("revision").HasDefaultValue(1);
        b.Property(x => x.CreatedAtUtc).HasColumnName("created_at_utc");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.Property(x => x.UpdatedAtUtc).HasColumnName("updated_at_utc");
        b.Property(x => x.UpdatedBy).HasColumnName("updated_by");

        // xmin optimistic concurrency (the TenantEntityConfiguration convention): an accept's stamp
        // and a revoke race for the same row and the loser saves zero rows. Accept commits its new
        // user in that same SaveChanges, so an accept that lost to a revoke creates nobody.
        b.Property<uint>("xmin").IsConcurrencyToken().ValueGeneratedOnAddOrUpdate();
    }
}

public sealed class RoleConfiguration : IEntityTypeConfiguration<Role>
{
    public void Configure(EntityTypeBuilder<Role> b)
    {
        b.ToTable("role");
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.Code).HasColumnName("code");
        b.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
        b.Property(x => x.Revision).HasColumnName("revision").HasDefaultValue(1);
        b.Property(x => x.CreatedAtUtc).HasColumnName("created_at_utc");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.Property(x => x.UpdatedAtUtc).HasColumnName("updated_at_utc");
        b.Property(x => x.UpdatedBy).HasColumnName("updated_by");
    }
}

// Global catalogue: no tenant scoping, code is the key.
public sealed class PermissionConfiguration : IEntityTypeConfiguration<Permission>
{
    public void Configure(EntityTypeBuilder<Permission> b)
    {
        b.ToTable("permission");
        b.HasKey(x => x.Code);
        b.Property(x => x.Code).HasColumnName("code");
        b.Property(x => x.Description).HasColumnName("description");
    }
}

public sealed class RolePermissionConfiguration : IEntityTypeConfiguration<RolePermission>
{
    public void Configure(EntityTypeBuilder<RolePermission> b)
    {
        b.ToTable("role_permission");
        b.HasKey(x => new { x.RoleId, x.PermissionCode });
        b.Property(x => x.RoleId).HasColumnName("role_id");
        b.Property(x => x.PermissionCode).HasColumnName("permission_id");
        b.HasOne<Role>().WithMany().HasForeignKey(x => x.RoleId);
        b.HasOne<Permission>().WithMany().HasForeignKey(x => x.PermissionCode);
    }
}

public sealed class UserRoleConfiguration : IEntityTypeConfiguration<UserRole>
{
    public void Configure(EntityTypeBuilder<UserRole> b)
    {
        b.ToTable("user_role");

        // R-6: tenant_id inside the PK and both composite FKs — a user and their role must
        // belong to the same tenant, enforced at the constraint level (no RLS in the pilot).
        b.HasKey(x => new { x.TenantId, x.UserId, x.RoleId });
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.UserId).HasColumnName("user_id");
        b.Property(x => x.RoleId).HasColumnName("role_id");
        b.HasOne<AppUser>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.UserId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id });
        b.HasOne<Role>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.RoleId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id });
    }
}
