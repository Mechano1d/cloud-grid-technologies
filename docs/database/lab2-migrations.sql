CREATE TABLE IF NOT EXISTS public."__EFMigrationsHistory" (
    "MigrationId" character varying(150) NOT NULL,
    "ProductVersion" character varying(32) NOT NULL,
    CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY ("MigrationId")
);

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261121090515_InitialCreate') THEN
        IF NOT EXISTS(SELECT 1 FROM pg_namespace WHERE nspname = 'accounts') THEN
            CREATE SCHEMA accounts;
        END IF;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261121090515_InitialCreate') THEN
        IF NOT EXISTS(SELECT 1 FROM pg_namespace WHERE nspname = 'clients') THEN
            CREATE SCHEMA clients;
        END IF;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261121090515_InitialCreate') THEN
        IF NOT EXISTS(SELECT 1 FROM pg_namespace WHERE nspname = 'transactions') THEN
            CREATE SCHEMA transactions;
        END IF;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261121090515_InitialCreate') THEN
    CREATE TABLE accounts.accounts (
        id uuid NOT NULL,
        client_id uuid NOT NULL,
        iban character varying(34) NOT NULL,
        currency character varying(16) NOT NULL,
        balance numeric(18,2) NOT NULL,
        blocked_amount numeric(18,2) NOT NULL,
        status character varying(16) NOT NULL,
        opened_at_utc timestamp with time zone NOT NULL,
        CONSTRAINT "PK_accounts" PRIMARY KEY (id),
        CONSTRAINT ck_accounts_balance_non_negative CHECK (balance >= 0),
        CONSTRAINT ck_accounts_blocked_non_negative CHECK (blocked_amount >= 0)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261121090515_InitialCreate') THEN
    CREATE TABLE clients.clients (
        id uuid NOT NULL,
        full_name character varying(200) NOT NULL,
        email character varying(256) NOT NULL,
        phone character varying(30) NOT NULL,
        birth_date date NOT NULL,
        tax_id character varying(20) NOT NULL,
        password_hash character varying(512) NOT NULL,
        role character varying(32) NOT NULL,
        status character varying(32) NOT NULL,
        status_reason character varying(500),
        created_at_utc timestamp with time zone NOT NULL,
        CONSTRAINT "PK_clients" PRIMARY KEY (id)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261121090515_InitialCreate') THEN
    CREATE TABLE transactions.transactions (
        id uuid NOT NULL,
        initiated_by_client_id uuid NOT NULL,
        from_account_id uuid NOT NULL,
        to_account_id uuid NOT NULL,
        to_iban character varying(34) NOT NULL,
        amount numeric(18,2) NOT NULL,
        currency character varying(16) NOT NULL,
        status character varying(32) NOT NULL,
        type character varying(32) NOT NULL,
        description character varying(250),
        idempotency_key character varying(100),
        failure_reason character varying(500),
        created_at_utc timestamp with time zone NOT NULL,
        completed_at_utc timestamp with time zone,
        CONSTRAINT "PK_transactions" PRIMARY KEY (id),
        CONSTRAINT ck_transactions_amount_positive CHECK (amount > 0)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261121090515_InitialCreate') THEN
    CREATE INDEX ix_accounts_client_id ON accounts.accounts (client_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261121090515_InitialCreate') THEN
    CREATE UNIQUE INDEX ux_accounts_iban ON accounts.accounts (iban);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261121090515_InitialCreate') THEN
    CREATE UNIQUE INDEX ux_clients_email ON clients.clients (email);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261121090515_InitialCreate') THEN
    CREATE UNIQUE INDEX ux_clients_tax_id ON clients.clients (tax_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261121090515_InitialCreate') THEN
    CREATE INDEX ix_transactions_created_at_utc ON transactions.transactions (created_at_utc);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261121090515_InitialCreate') THEN
    CREATE INDEX ix_transactions_from_account_id ON transactions.transactions (from_account_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261121090515_InitialCreate') THEN
    CREATE INDEX ix_transactions_to_account_id ON transactions.transactions (to_account_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261121090515_InitialCreate') THEN
    CREATE UNIQUE INDEX ux_transactions_client_idempotency_key ON transactions.transactions (initiated_by_client_id, idempotency_key) WHERE idempotency_key IS NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261121090515_InitialCreate') THEN
    INSERT INTO public."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261121090515_InitialCreate', '10.0.15');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261121095216_AddFailureMetadataAndClientIndex') THEN
    ALTER TABLE transactions.transactions ADD failure_code character varying(100);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261121095216_AddFailureMetadataAndClientIndex') THEN
    ALTER TABLE transactions.transactions ADD failure_error_type character varying(32);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261121095216_AddFailureMetadataAndClientIndex') THEN
    CREATE INDEX ix_clients_created_at_utc ON clients.clients (created_at_utc);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261121095216_AddFailureMetadataAndClientIndex') THEN
    INSERT INTO public."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261121095216_AddFailureMetadataAndClientIndex', '10.0.15');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128003456_Lab2DomainExpansion') THEN
        IF NOT EXISTS(SELECT 1 FROM pg_namespace WHERE nspname = 'notifications') THEN
            CREATE SCHEMA notifications;
        END IF;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128003456_Lab2DomainExpansion') THEN
    ALTER TABLE transactions.transactions ADD category_id uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128003456_Lab2DomainExpansion') THEN
    ALTER TABLE transactions.transactions ADD fee_amount numeric(18,2) NOT NULL DEFAULT 0.0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128003456_Lab2DomainExpansion') THEN
    ALTER TABLE clients.clients ADD kyc_status character varying(32) NOT NULL DEFAULT 'Unverified';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128003456_Lab2DomainExpansion') THEN
    ALTER TABLE clients.clients ADD updated_at_utc timestamp with time zone NOT NULL DEFAULT TIMESTAMPTZ '-infinity';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128003456_Lab2DomainExpansion') THEN
    UPDATE clients.clients SET updated_at_utc = created_at_utc WHERE updated_at_utc < '1970-01-01 00:00:00+00';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128003456_Lab2DomainExpansion') THEN
    ALTER TABLE accounts.accounts ADD account_type character varying(32) NOT NULL DEFAULT 'Checking';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128003456_Lab2DomainExpansion') THEN
    ALTER TABLE accounts.accounts ADD closed_at_utc timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128003456_Lab2DomainExpansion') THEN
    ALTER TABLE accounts.accounts ADD frozen_reason character varying(500);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128003456_Lab2DomainExpansion') THEN
    CREATE TABLE accounts.account_holds (
        id uuid NOT NULL,
        account_id uuid NOT NULL,
        amount numeric(18,2) NOT NULL,
        reason character varying(250) NOT NULL,
        status character varying(32) NOT NULL,
        created_at_utc timestamp with time zone NOT NULL,
        expires_at_utc timestamp with time zone,
        resolved_at_utc timestamp with time zone,
        CONSTRAINT "PK_account_holds" PRIMARY KEY (id),
        CONSTRAINT ck_account_holds_amount_positive CHECK (amount > 0),
        CONSTRAINT "FK_account_holds_accounts_account_id" FOREIGN KEY (account_id) REFERENCES accounts.accounts (id) ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128003456_Lab2DomainExpansion') THEN
    CREATE TABLE accounts.account_limits (
        id uuid NOT NULL,
        account_id uuid NOT NULL,
        single_transfer_limit numeric(18,2) NOT NULL,
        daily_transfer_limit numeric(18,2) NOT NULL,
        updated_at_utc timestamp with time zone NOT NULL,
        CONSTRAINT "PK_account_limits" PRIMARY KEY (id),
        CONSTRAINT ck_account_limits_daily_gte_single CHECK (daily_transfer_limit >= single_transfer_limit),
        CONSTRAINT ck_account_limits_single_positive CHECK (single_transfer_limit > 0),
        CONSTRAINT "FK_account_limits_accounts_account_id" FOREIGN KEY (account_id) REFERENCES accounts.accounts (id) ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128003456_Lab2DomainExpansion') THEN
    CREATE TABLE accounts.balance_entries (
        id uuid NOT NULL,
        account_id uuid NOT NULL,
        transaction_id uuid,
        entry_type character varying(32) NOT NULL,
        amount numeric(18,2) NOT NULL,
        balance_after numeric(18,2) NOT NULL,
        created_at_utc timestamp with time zone NOT NULL,
        CONSTRAINT "PK_balance_entries" PRIMARY KEY (id),
        CONSTRAINT ck_balance_entries_amount_positive CHECK (amount > 0),
        CONSTRAINT ck_balance_entries_balance_after_non_negative CHECK (balance_after >= 0),
        CONSTRAINT "FK_balance_entries_accounts_account_id" FOREIGN KEY (account_id) REFERENCES accounts.accounts (id) ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128003456_Lab2DomainExpansion') THEN
    CREATE TABLE clients.client_kyc_documents (
        id uuid NOT NULL,
        client_id uuid NOT NULL,
        document_type character varying(32) NOT NULL,
        document_number character varying(64) NOT NULL,
        status character varying(32) NOT NULL,
        submitted_at_utc timestamp with time zone NOT NULL,
        reviewed_at_utc timestamp with time zone,
        reviewed_by_client_id uuid,
        review_note character varying(500),
        CONSTRAINT "PK_client_kyc_documents" PRIMARY KEY (id),
        CONSTRAINT "FK_client_kyc_documents_clients_client_id" FOREIGN KEY (client_id) REFERENCES clients.clients (id) ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128003456_Lab2DomainExpansion') THEN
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
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128003456_Lab2DomainExpansion') THEN
    CREATE TABLE clients.client_sessions (
        id uuid NOT NULL,
        client_id uuid NOT NULL,
        refresh_token_hash character varying(128) NOT NULL,
        created_at_utc timestamp with time zone NOT NULL,
        expires_at_utc timestamp with time zone NOT NULL,
        revoked_at_utc timestamp with time zone,
        CONSTRAINT "PK_client_sessions" PRIMARY KEY (id),
        CONSTRAINT "FK_client_sessions_clients_client_id" FOREIGN KEY (client_id) REFERENCES clients.clients (id) ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128003456_Lab2DomainExpansion') THEN
    CREATE TABLE clients.client_status_history (
        id uuid NOT NULL,
        client_id uuid NOT NULL,
        previous_status character varying(32) NOT NULL,
        new_status character varying(32) NOT NULL,
        reason character varying(500),
        changed_by_client_id uuid NOT NULL,
        changed_at_utc timestamp with time zone NOT NULL,
        CONSTRAINT "PK_client_status_history" PRIMARY KEY (id),
        CONSTRAINT "FK_client_status_history_clients_client_id" FOREIGN KEY (client_id) REFERENCES clients.clients (id) ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128003456_Lab2DomainExpansion') THEN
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
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128003456_Lab2DomainExpansion') THEN
    CREATE TABLE transactions.outbox_messages (
        id bigint GENERATED BY DEFAULT AS IDENTITY,
        event_id uuid NOT NULL,
        event_type character varying(100) NOT NULL,
        routing_key character varying(100) NOT NULL,
        payload_json text NOT NULL,
        correlation_id character varying(64),
        occurred_at_utc timestamp with time zone NOT NULL,
        processed_at_utc timestamp with time zone,
        retry_count integer NOT NULL,
        last_error character varying(1000),
        CONSTRAINT "PK_outbox_messages" PRIMARY KEY (id)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128003456_Lab2DomainExpansion') THEN
    CREATE TABLE transactions.transaction_categories (
        id uuid NOT NULL,
        code character varying(40) NOT NULL,
        name character varying(100) NOT NULL,
        is_system boolean NOT NULL,
        created_at_utc timestamp with time zone NOT NULL,
        CONSTRAINT "PK_transaction_categories" PRIMARY KEY (id)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128003456_Lab2DomainExpansion') THEN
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
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128003456_Lab2DomainExpansion') THEN
    CREATE TABLE transactions.payment_templates (
        id uuid NOT NULL,
        client_id uuid NOT NULL,
        name character varying(100) NOT NULL,
        to_iban character varying(34) NOT NULL,
        default_amount numeric(18,2),
        category_id uuid,
        description character varying(250),
        created_at_utc timestamp with time zone NOT NULL,
        CONSTRAINT "PK_payment_templates" PRIMARY KEY (id),
        CONSTRAINT ck_payment_templates_amount_positive CHECK (default_amount IS NULL OR default_amount > 0),
        CONSTRAINT "FK_payment_templates_transaction_categories_category_id" FOREIGN KEY (category_id) REFERENCES transactions.transaction_categories (id) ON DELETE SET NULL
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128003456_Lab2DomainExpansion') THEN
    CREATE INDEX ix_transactions_category_id ON transactions.transactions (category_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128003456_Lab2DomainExpansion') THEN
    ALTER TABLE transactions.transactions ADD CONSTRAINT ck_transactions_fee_non_negative CHECK (fee_amount >= 0);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128003456_Lab2DomainExpansion') THEN
    ALTER TABLE accounts.accounts ADD CONSTRAINT ck_accounts_blocked_lte_balance CHECK (blocked_amount <= balance);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128003456_Lab2DomainExpansion') THEN
    CREATE INDEX ix_account_holds_account_status ON accounts.account_holds (account_id, status);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128003456_Lab2DomainExpansion') THEN
    CREATE UNIQUE INDEX ux_account_limits_account_id ON accounts.account_limits (account_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128003456_Lab2DomainExpansion') THEN
    CREATE INDEX ix_balance_entries_account_created ON accounts.balance_entries (account_id, created_at_utc);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128003456_Lab2DomainExpansion') THEN
    CREATE INDEX ix_client_kyc_documents_client_submitted ON clients.client_kyc_documents (client_id, submitted_at_utc);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128003456_Lab2DomainExpansion') THEN
    CREATE INDEX ix_client_kyc_documents_status_submitted ON clients.client_kyc_documents (status, submitted_at_utc);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128003456_Lab2DomainExpansion') THEN
    CREATE INDEX ix_client_sessions_client_id ON clients.client_sessions (client_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128003456_Lab2DomainExpansion') THEN
    CREATE UNIQUE INDEX ux_client_sessions_refresh_token_hash ON clients.client_sessions (refresh_token_hash);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128003456_Lab2DomainExpansion') THEN
    CREATE INDEX ix_client_status_history_client_changed ON clients.client_status_history (client_id, changed_at_utc);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128003456_Lab2DomainExpansion') THEN
    CREATE INDEX ix_notification_logs_client_created ON notifications.notification_logs (client_id, created_at_utc);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128003456_Lab2DomainExpansion') THEN
    CREATE INDEX "IX_notification_logs_template_id" ON notifications.notification_logs (template_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128003456_Lab2DomainExpansion') THEN
    CREATE UNIQUE INDEX ux_notification_logs_idempotency ON notifications.notification_logs (event_id, client_id, channel);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128003456_Lab2DomainExpansion') THEN
    CREATE UNIQUE INDEX ux_notification_templates_event_channel ON notifications.notification_templates (event_type, channel);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128003456_Lab2DomainExpansion') THEN
    CREATE INDEX ix_outbox_messages_unprocessed ON transactions.outbox_messages (id) WHERE processed_at_utc IS NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128003456_Lab2DomainExpansion') THEN
    CREATE UNIQUE INDEX ux_outbox_messages_event_id ON transactions.outbox_messages (event_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128003456_Lab2DomainExpansion') THEN
    CREATE INDEX "IX_payment_templates_category_id" ON transactions.payment_templates (category_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128003456_Lab2DomainExpansion') THEN
    CREATE INDEX ix_payment_templates_client_id ON transactions.payment_templates (client_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128003456_Lab2DomainExpansion') THEN
    CREATE UNIQUE INDEX ux_transaction_categories_code ON transactions.transaction_categories (code);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128003456_Lab2DomainExpansion') THEN
    ALTER TABLE transactions.transactions ADD CONSTRAINT "FK_transactions_transaction_categories_category_id" FOREIGN KEY (category_id) REFERENCES transactions.transaction_categories (id) ON DELETE SET NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128003456_Lab2DomainExpansion') THEN
    INSERT INTO public."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261128003456_Lab2DomainExpansion', '10.0.15');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128140154_Lab2ReviewFixes') THEN
    DROP INDEX transactions.ix_outbox_messages_unprocessed;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128140154_Lab2ReviewFixes') THEN
    ALTER TABLE transactions.outbox_messages ADD dead_lettered_at_utc timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128140154_Lab2ReviewFixes') THEN
    ALTER TABLE transactions.outbox_messages ADD next_retry_at_utc timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128140154_Lab2ReviewFixes') THEN
    ALTER TABLE accounts.accounts ADD frozen_by_admin boolean NOT NULL DEFAULT FALSE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128140154_Lab2ReviewFixes') THEN
    CREATE INDEX ix_transactions_from_account_created ON transactions.transactions (from_account_id, created_at_utc);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128140154_Lab2ReviewFixes') THEN
    CREATE INDEX ix_transactions_to_account_created ON transactions.transactions (to_account_id, created_at_utc);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128140154_Lab2ReviewFixes') THEN
    CREATE INDEX ix_outbox_messages_unprocessed ON transactions.outbox_messages (id) WHERE processed_at_utc IS NULL AND dead_lettered_at_utc IS NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128140154_Lab2ReviewFixes') THEN
    CREATE INDEX ix_notification_logs_client_channel_created ON notifications.notification_logs (client_id, channel, created_at_utc);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128140154_Lab2ReviewFixes') THEN
    INSERT INTO transactions.transaction_categories (id, code, name, is_system, created_at_utc)
    VALUES
        ('33333333-3333-3333-3333-333333333301', 'TRANSFERS', 'Transfers', true, NOW()),
        ('33333333-3333-3333-3333-333333333302', 'GROCERIES', 'Groceries & Food', true, NOW()),
        ('33333333-3333-3333-3333-333333333303', 'UTILITIES', 'Utilities & Bills', true, NOW()),
        ('33333333-3333-3333-3333-333333333304', 'TRANSPORT', 'Transport & Fuel', true, NOW()),
        ('33333333-3333-3333-3333-333333333305', 'SALARY', 'Salary & Income', true, NOW()),
        ('33333333-3333-3333-3333-333333333306', 'ENTERTAINMENT', 'Entertainment & Media', true, NOW()),
        ('33333333-3333-3333-3333-333333333307', 'OTHER', 'Other', true, NOW())
    ON CONFLICT DO NOTHING;

    INSERT INTO notifications.notification_templates (id, event_type, channel, subject_template, body_template, is_active, updated_at_utc)
    VALUES
        ('44444444-4444-4444-4444-444444444401', 'PaymentCompleted', 'InApp', 'Transfer {{amount}} {{currency}} completed', 'Transfer to {{toIban}} for {{amount}} {{currency}} (fee {{feeAmount}} {{currency}}) completed. {{description}}', true, NOW()),
        ('44444444-4444-4444-4444-444444444402', 'PaymentCompleted', 'Email', 'Online Banking: Payment {{amount}} {{currency}} completed', 'Your payment of {{amount}} {{currency}} to {{toIban}} has been completed. Transaction ID: {{transactionId}}.', true, NOW()),
        ('44444444-4444-4444-4444-444444444403', 'PaymentReceived', 'InApp', 'Incoming transfer {{amount}} {{currency}}', 'You received {{amount}} {{currency}} to {{toIban}}. {{description}}', true, NOW()),
        ('44444444-4444-4444-4444-444444444404', 'PaymentFailed', 'InApp', 'Transfer {{amount}} {{currency}} failed', 'Transfer to {{toIban}} for {{amount}} {{currency}} failed ({{failureCode}}): {{failureReason}}', true, NOW()),
        ('44444444-4444-4444-4444-444444444405', 'ClientRegistered', 'InApp', 'Welcome to Online Banking, {{fullName}}', 'Your client profile is active. Complete KYC verification to unlock higher transfer limits.', true, NOW()),
        ('44444444-4444-4444-4444-444444444406', 'ClientStatusChanged', 'InApp', 'Account profile status: {{newStatus}}', 'Your client profile status changed from {{previousStatus}} to {{newStatus}}. Reason: {{reason}}', true, NOW()),
        ('44444444-4444-4444-4444-444444444407', 'ClientKycReviewed', 'InApp', 'KYC verification {{kycStatus}}', 'Your KYC verification status is now {{kycStatus}}. {{reviewNote}}', true, NOW()),
        ('44444444-4444-4444-4444-444444444408', 'AccountStatusChanged', 'InApp', 'Bank account {{iban}} is {{newStatus}}', 'Status of account {{iban}} changed from {{previousStatus}} to {{newStatus}}. {{reason}}', true, NOW()),
        ('44444444-4444-4444-4444-444444444409', 'AccountHoldChanged', 'InApp', 'Account hold {{action}}: {{amount}} {{currency}}', 'Hold on account {{accountId}} was {{action}} for {{amount}} {{currency}}. {{reason}}', true, NOW())
    ON CONFLICT DO NOTHING;

    INSERT INTO accounts.account_limits (id, account_id, single_transfer_limit, daily_transfer_limit, updated_at_utc)
    SELECT
        a.id,
        a.id,
        CASE WHEN c.kyc_status = 'Verified' THEN 100000.00 ELSE 20000.00 END,
        CASE WHEN c.kyc_status = 'Verified' THEN 300000.00 ELSE 50000.00 END,
        COALESCE(a.opened_at_utc, NOW())
    FROM accounts.accounts a
    LEFT JOIN clients.clients c ON c.id = a.client_id
    WHERE NOT EXISTS (
        SELECT 1 FROM accounts.account_limits l WHERE l.account_id = a.id
    )
    ON CONFLICT DO NOTHING;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261128140154_Lab2ReviewFixes') THEN
    INSERT INTO public."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261128140154_Lab2ReviewFixes', '10.0.15');
    END IF;
END $EF$;
COMMIT;

