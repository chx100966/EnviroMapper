using Microsoft.EntityFrameworkCore;

namespace EnviroMapper.Api.Data;

/// <summary>The enviromapper_app database (users, devices, thresholds, alerts, dashboards). EF Core migrations in Data/Migrations.</summary>
public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Device> Devices => Set<Device>();
    public DbSet<Threshold> Thresholds => Set<Threshold>();
    public DbSet<Alert> Alerts => Set<Alert>();
    public DbSet<Dashboard> Dashboards => Set<Dashboard>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<User>(e =>
        {
            e.ToTable("users");
            e.HasIndex(u => u.Email).IsUnique();
            e.Property(u => u.Email).HasMaxLength(256);
            e.Property(u => u.DisplayName).HasMaxLength(128);
            e.Property(u => u.Role).HasMaxLength(32);
        });

        model.Entity<Device>(e =>
        {
            e.ToTable("devices");
            e.Property(d => d.Id).HasMaxLength(128);
            e.Property(d => d.Name).HasMaxLength(128);
            e.Property(d => d.Mode).HasMaxLength(32);
            e.Property(d => d.Location).HasMaxLength(256);
            e.HasMany(d => d.Thresholds).WithOne().HasForeignKey(t => t.DeviceId).OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<Threshold>(e =>
        {
            e.ToTable("thresholds");
            e.HasIndex(t => new { t.DeviceId, t.Sensor }).IsUnique();
            e.Property(t => t.Sensor).HasMaxLength(64);
        });

        model.Entity<Alert>(e =>
        {
            e.ToTable("alerts");
            e.HasIndex(a => new { a.DeviceId, a.Sensor, a.Source, a.Status });
            e.HasIndex(a => a.StartedAt);
            e.Property(a => a.DeviceId).HasMaxLength(128);
            e.Property(a => a.Sensor).HasMaxLength(64);
            e.Property(a => a.Source).HasMaxLength(32);
            e.Property(a => a.Status).HasMaxLength(32);
            e.Property(a => a.Kind).HasMaxLength(16);
            e.Property(a => a.Message).HasMaxLength(512);
        });

        model.Entity<Dashboard>(e =>
        {
            e.ToTable("dashboards");
            e.HasIndex(d => d.OwnerId);
            e.Property(d => d.Name).HasMaxLength(128);
            e.Property(d => d.Description).HasMaxLength(512);
            e.Property(d => d.Definition).HasColumnType("jsonb");
            e.HasOne<User>().WithMany().HasForeignKey(d => d.OwnerId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
