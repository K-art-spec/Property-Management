
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using PropertyManagement.Application.Abstractions.Services;
using PropertyManagement.Domain.Entities;

namespace PropertyManagement.Infrastructure.Data;

public class ApplicationDbContext : IdentityDbContext
{
    private readonly ICurrentUserService _currentUserService;

    public ApplicationDbContext(
        DbContextOptions<ApplicationDbContext> options,
        ICurrentUserService currentUserService)
        : base(options)
    {
        _currentUserService = currentUserService;
    }

    public DbSet<Property> Properties { get; set; }
    public DbSet<Tenant> Tenants { get; set; }
    public DbSet<RefreshToken> RefreshTokens { get; set; }
    public DbSet<AuditLog> AuditLogs { get; set; }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.Entity<Property>().HasQueryFilter(x => !x.IsDeleted);
        builder.Entity<Tenant>().HasQueryFilter(x => !x.IsDeleted);

        // Index optimization
        builder.Entity<Property>()
            .HasIndex(p => p.LandlordId);

        builder.Entity<Property>()
            .HasIndex(p => p.Price);

        builder.Entity<Tenant>()
            .HasIndex(t => t.Email);

        builder.Entity<Tenant>()
            .HasIndex(t => t.PropertyId);

        builder.Entity<RefreshToken>()
            .HasIndex(r => r.UserId);

        builder.Entity<RefreshToken>()
            .HasIndex(r => r.Token);

        builder.Entity<AuditLog>()
            .HasIndex(a => a.UserId);

        builder.Entity<AuditLog>()
            .HasIndex(a => new { a.EntityName, a.EntityId });
    }

    public override int SaveChanges()
    {
        ApplyAuditInformation();
        return base.SaveChanges();
    }

    public override Task<int> SaveChangesAsync(
        CancellationToken cancellationToken = default)
    {
        ApplyAuditInformation();
        return base.SaveChangesAsync(cancellationToken);
    }

    private void ApplyAuditInformation()
    {
        var now = DateTime.UtcNow;
        var userId = _currentUserService.UserId ?? "system";

        foreach (var entry in ChangeTracker.Entries<BaseEntity>())
        {
            if (entry.Entity is AuditLog)
            {
                continue;
            }

            string action;

            switch (entry.State)
            {
                case EntityState.Added:
                    entry.Entity.CreatedAt = now;
                    entry.Entity.CreatedBy = userId;
                    action = "Created";
                    break;

                case EntityState.Modified:
                    entry.Entity.UpdatedAt = now;
                    entry.Entity.UpdatedBy = userId;

                    var isDeletedProp = entry.Property(nameof(Domain.Common.BaseEntity.IsDeleted));
                    var isSoftDeleted = isDeletedProp.IsModified &&
                                        isDeletedProp.CurrentValue is bool b &&
                                        b;

                    action = isSoftDeleted ? "SoftDeleted" : "Updated";
                    break;

                case EntityState.Deleted:
                    action = "Deleted";
                    break;

                default:
                    continue;
            }

            var auditLog = new AuditLog
            {
                Action = action,
                UserId = userId,
                EntityName = entry.Entity.GetType().Name,
                EntityId = entry.Entity.Id.ToString(),
                Timestamp = now
            };

            AuditLogs.Add(auditLog);
        }
    }
}
