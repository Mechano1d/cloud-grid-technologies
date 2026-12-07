DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM pg_namespace WHERE nspname = 'notifications') THEN
        CREATE SCHEMA notifications;
    END IF;
END $EF$;
CREATE TABLE IF NOT EXISTS notifications."__EFMigrationsHistory" (
    "MigrationId" character varying(150) NOT NULL,
    "ProductVersion" character varying(32) NOT NULL,
    CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY ("MigrationId")
);

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM notifications."__EFMigrationsHistory" WHERE "MigrationId" = '20261128153251_InitialNotificationsSchema') THEN
        IF NOT EXISTS(SELECT 1 FROM pg_namespace WHERE nspname = 'notifications') THEN
            CREATE SCHEMA notifications;
        END IF;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM notifications."__EFMigrationsHistory" WHERE "MigrationId" = '20261128153251_InitialNotificationsSchema') THEN
    CREATE TABLE notifications.client_notification_preferences (
        client_id uuid NOT NULL,
        email character varying(256),
        phone character varying(30),
        is_client_active boolean NOT NULL,
        email_enabled boolean NOT NULL,
        sms_enabled boolean NOT NULL,
        push_enabled boolean NOT NULL,
        in_app_enabled boolean NOT NULL,
        min_amount_threshold numeric(18,2) NOT NULL,
        updated_at_utc timestamp with time zone NOT NULL,
        CONSTRAINT "PK_client_notification_preferences" PRIMARY KEY (client_id),
        CONSTRAINT ck_notification_preferences_threshold_non_negative CHECK (min_amount_threshold >= 0)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM notifications."__EFMigrationsHistory" WHERE "MigrationId" = '20261128153251_InitialNotificationsSchema') THEN
    CREATE TABLE notifications.notification_templates (
        id uuid NOT NULL,
        event_type character varying(100) NOT NULL,
        channel character varying(32) NOT NULL,
        subject_template character varying(200) NOT NULL,
        body_template character varying(2000) NOT NULL,
        is_active boolean NOT NULL,
        updated_at_utc timestamp with time zone NOT NULL,
        CONSTRAINT "PK_notification_templates" PRIMARY KEY (id)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM notifications."__EFMigrationsHistory" WHERE "MigrationId" = '20261128153251_InitialNotificationsSchema') THEN
    CREATE TABLE notifications.notification_logs (
        id uuid NOT NULL,
        event_id uuid NOT NULL,
        client_id uuid NOT NULL,
        event_type character varying(100) NOT NULL,
        channel character varying(32) NOT NULL,
        template_id uuid,
        subject character varying(200) NOT NULL,
        body character varying(2000) NOT NULL,
        status character varying(32) NOT NULL,
        error_message character varying(500),
        created_at_utc timestamp with time zone NOT NULL,
        sent_at_utc timestamp with time zone,
        read_at_utc timestamp with time zone,
        CONSTRAINT "PK_notification_logs" PRIMARY KEY (id),
        CONSTRAINT "FK_notification_logs_notification_templates_template_id" FOREIGN KEY (template_id) REFERENCES notifications.notification_templates (id) ON DELETE SET NULL
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM notifications."__EFMigrationsHistory" WHERE "MigrationId" = '20261128153251_InitialNotificationsSchema') THEN
    CREATE INDEX ix_notification_logs_client_channel_created ON notifications.notification_logs (client_id, channel, created_at_utc);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM notifications."__EFMigrationsHistory" WHERE "MigrationId" = '20261128153251_InitialNotificationsSchema') THEN
    CREATE INDEX ix_notification_logs_client_created ON notifications.notification_logs (client_id, created_at_utc);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM notifications."__EFMigrationsHistory" WHERE "MigrationId" = '20261128153251_InitialNotificationsSchema') THEN
    CREATE INDEX "IX_notification_logs_template_id" ON notifications.notification_logs (template_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM notifications."__EFMigrationsHistory" WHERE "MigrationId" = '20261128153251_InitialNotificationsSchema') THEN
    CREATE UNIQUE INDEX ux_notification_logs_idempotency ON notifications.notification_logs (event_id, client_id, channel);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM notifications."__EFMigrationsHistory" WHERE "MigrationId" = '20261128153251_InitialNotificationsSchema') THEN
    CREATE UNIQUE INDEX ux_notification_templates_event_channel ON notifications.notification_templates (event_type, channel);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM notifications."__EFMigrationsHistory" WHERE "MigrationId" = '20261128153251_InitialNotificationsSchema') THEN
    INSERT INTO notifications."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261128153251_InitialNotificationsSchema', '10.0.15');
    END IF;
END $EF$;
COMMIT;

