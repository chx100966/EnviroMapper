using Microsoft.EntityFrameworkCore;

namespace EnviroMapper.Api.Data;

/// <summary>The enviromapper_app database (users, devices, thresholds, alerts, dashboards, encrypted secrets, AI settings, LLM usage). EF Core migrations in Data/Migrations.</summary>
public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Device> Devices => Set<Device>();
    public DbSet<Threshold> Thresholds => Set<Threshold>();
    public DbSet<Alert> Alerts => Set<Alert>();
    public DbSet<Dashboard> Dashboards => Set<Dashboard>();
    public DbSet<Secret> Secrets => Set<Secret>();
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();
    public DbSet<AiSettings> AiSettings => Set<AiSettings>();
    public DbSet<SettingsAudit> SettingsAudit => Set<SettingsAudit>();
    public DbSet<LlmUsage> LlmUsage => Set<LlmUsage>();
    public DbSet<AgentConversation> AgentConversations => Set<AgentConversation>();
    public DbSet<AgentAudit> AgentAudit => Set<AgentAudit>();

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
            e.Property(a => a.Escalation).HasMaxLength(16);
            e.Property(a => a.EscalationModel).HasMaxLength(64);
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

        model.Entity<Secret>(e =>
        {
            e.ToTable("secrets");
            e.HasKey(x => x.Name);
            e.Property(x => x.Name).HasMaxLength(128);
            e.Property(x => x.Hint).HasMaxLength(32);
        });

        model.Entity<DataProtectionKey>(e => e.ToTable("data_protection_keys"));

        model.Entity<AiSettings>(e =>
        {
            e.ToTable("ai_settings");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Provider).HasMaxLength(32);
            e.Property(x => x.EscalationModel).HasMaxLength(64);
            e.Property(x => x.AgentModel).HasMaxLength(64);
            e.Property(x => x.EscalationFallback).HasMaxLength(16);
            e.Property(x => x.MonthlyBudgetUsd).HasPrecision(12, 2);
            e.Property(x => x.InputPricePerMTokUsd).HasPrecision(12, 4);
            e.Property(x => x.OutputPricePerMTokUsd).HasPrecision(12, 4);
        });

        model.Entity<SettingsAudit>(e =>
        {
            e.ToTable("settings_audit");
            e.HasIndex(x => x.At);
            e.Property(x => x.Area).HasMaxLength(32);
            e.Property(x => x.Change).HasMaxLength(1024);
        });

        model.Entity<LlmUsage>(e =>
        {
            e.ToTable("llm_usage");
            e.HasIndex(x => new { x.Purpose, x.At });
            e.Property(x => x.Purpose).HasMaxLength(16);
            e.Property(x => x.Provider).HasMaxLength(32);
            e.Property(x => x.Model).HasMaxLength(64);
            e.Property(x => x.Error).HasMaxLength(512);
            e.Property(x => x.Subject).HasMaxLength(200);
            e.Property(x => x.CostUsd).HasPrecision(12, 6);
            e.HasIndex(x => new { x.Purpose, x.Subject, x.At });
        });

        model.Entity<AgentConversation>(e =>
        {
            e.ToTable("agent_conversations");
            e.HasIndex(x => new { x.UserId, x.UpdatedAt });
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.Messages).HasColumnType("jsonb");
            e.Property(x => x.PendingAction).HasColumnType("jsonb");
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<AgentAudit>(e =>
        {
            e.ToTable("agent_audit");
            e.HasIndex(x => x.At);
            e.HasIndex(x => x.ConversationId);
            e.Property(x => x.Tool).HasMaxLength(64);
            e.Property(x => x.Status).HasMaxLength(16);
            e.Property(x => x.Input).HasMaxLength(4000);
            e.Property(x => x.Result).HasMaxLength(2000);
        });
    }
}
