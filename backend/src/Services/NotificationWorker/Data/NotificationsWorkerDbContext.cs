using Microsoft.EntityFrameworkCore;
using OnlineBanking.Module.Notifications.Domain;

namespace OnlineBanking.NotificationWorker.Data;

public sealed class NotificationsWorkerDbContext(DbContextOptions<NotificationsWorkerDbContext> options) : DbContext(options)
{
    public DbSet<NotificationTemplate> NotificationTemplates => Set<NotificationTemplate>();
    public DbSet<ClientNotificationPreference> ClientNotificationPreferences => Set<ClientNotificationPreference>();
    public DbSet<NotificationLog> NotificationLogs => Set<NotificationLog>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<NotificationTemplate>(builder =>
        {
            builder.ToTable("notification_templates", "notifications");
            builder.HasKey(t => t.Id);
            builder.Property(t => t.Id).HasColumnName("id");
            builder.Property(t => t.EventType).HasColumnName("event_type").HasMaxLength(100).IsRequired();
            builder.Property(t => t.Channel).HasColumnName("channel").HasConversion<string>().HasMaxLength(32).IsRequired();
            builder.Property(t => t.SubjectTemplate).HasColumnName("subject_template").HasMaxLength(200).IsRequired();
            builder.Property(t => t.BodyTemplate).HasColumnName("body_template").HasMaxLength(2000).IsRequired();
            builder.Property(t => t.IsActive).HasColumnName("is_active").IsRequired();
            builder.Property(t => t.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();
            builder.HasIndex(t => new { t.EventType, t.Channel }).IsUnique().HasDatabaseName("ux_notification_templates_event_channel");
        });

        modelBuilder.Entity<ClientNotificationPreference>(builder =>
        {
            builder.ToTable("client_notification_preferences", "notifications", t =>
            {
                t.HasCheckConstraint("ck_notification_preferences_threshold_non_negative", "min_amount_threshold >= 0");
            });
            builder.HasKey(p => p.ClientId);
            builder.Property(p => p.ClientId).HasColumnName("client_id").ValueGeneratedNever();
            builder.Property(p => p.Email).HasColumnName("email").HasMaxLength(256);
            builder.Property(p => p.Phone).HasColumnName("phone").HasMaxLength(30);
            builder.Property(p => p.IsClientActive).HasColumnName("is_client_active").IsRequired();
            builder.Property(p => p.EmailEnabled).HasColumnName("email_enabled").IsRequired();
            builder.Property(p => p.SmsEnabled).HasColumnName("sms_enabled").IsRequired();
            builder.Property(p => p.PushEnabled).HasColumnName("push_enabled").IsRequired();
            builder.Property(p => p.InAppEnabled).HasColumnName("in_app_enabled").IsRequired();
            builder.Property(p => p.MinAmountThreshold).HasColumnName("min_amount_threshold").HasPrecision(18, 2).IsRequired();
            builder.Property(p => p.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();
        });

        modelBuilder.Entity<NotificationLog>(builder =>
        {
            builder.ToTable("notification_logs", "notifications");
            builder.HasKey(l => l.Id);
            builder.Property(l => l.Id).HasColumnName("id");
            builder.Property(l => l.EventId).HasColumnName("event_id").IsRequired();
            builder.Property(l => l.ClientId).HasColumnName("client_id").IsRequired();
            builder.Property(l => l.EventType).HasColumnName("event_type").HasMaxLength(100).IsRequired();
            builder.Property(l => l.Channel).HasColumnName("channel").HasConversion<string>().HasMaxLength(32).IsRequired();
            builder.Property(l => l.TemplateId).HasColumnName("template_id");
            builder.Property(l => l.Subject).HasColumnName("subject").HasMaxLength(200).IsRequired();
            builder.Property(l => l.Body).HasColumnName("body").HasMaxLength(2000).IsRequired();
            builder.Property(l => l.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(32).IsRequired();
            builder.Property(l => l.ErrorMessage).HasColumnName("error_message").HasMaxLength(500);
            builder.Property(l => l.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
            builder.Property(l => l.SentAtUtc).HasColumnName("sent_at_utc");
            builder.Property(l => l.ReadAtUtc).HasColumnName("read_at_utc");

            builder.HasOne<NotificationTemplate>()
                .WithMany()
                .HasForeignKey(l => l.TemplateId)
                .OnDelete(DeleteBehavior.SetNull);

            builder.HasIndex(l => new { l.EventId, l.ClientId, l.Channel }).IsUnique().HasDatabaseName("ux_notification_logs_idempotency");
            builder.HasIndex(l => new { l.ClientId, l.CreatedAtUtc }).HasDatabaseName("ix_notification_logs_client_created");
            builder.HasIndex(l => new { l.ClientId, l.Channel, l.CreatedAtUtc }).HasDatabaseName("ix_notification_logs_client_channel_created");
        });
    }
}
