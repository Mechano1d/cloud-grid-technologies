using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnlineBanking.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Lab2ReviewFixes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_outbox_messages_unprocessed",
                schema: "transactions",
                table: "outbox_messages");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "dead_lettered_at_utc",
                schema: "transactions",
                table: "outbox_messages",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "next_retry_at_utc",
                schema: "transactions",
                table: "outbox_messages",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "frozen_by_admin",
                schema: "accounts",
                table: "accounts",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "ix_transactions_from_account_created",
                schema: "transactions",
                table: "transactions",
                columns: new[] { "from_account_id", "created_at_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_transactions_to_account_created",
                schema: "transactions",
                table: "transactions",
                columns: new[] { "to_account_id", "created_at_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_outbox_messages_unprocessed",
                schema: "transactions",
                table: "outbox_messages",
                column: "id",
                filter: "processed_at_utc IS NULL AND dead_lettered_at_utc IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_notification_logs_client_channel_created",
                schema: "notifications",
                table: "notification_logs",
                columns: new[] { "client_id", "channel", "created_at_utc" });

            migrationBuilder.Sql("""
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
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_transactions_from_account_created",
                schema: "transactions",
                table: "transactions");

            migrationBuilder.DropIndex(
                name: "ix_transactions_to_account_created",
                schema: "transactions",
                table: "transactions");

            migrationBuilder.DropIndex(
                name: "ix_outbox_messages_unprocessed",
                schema: "transactions",
                table: "outbox_messages");

            migrationBuilder.DropIndex(
                name: "ix_notification_logs_client_channel_created",
                schema: "notifications",
                table: "notification_logs");

            migrationBuilder.DropColumn(
                name: "dead_lettered_at_utc",
                schema: "transactions",
                table: "outbox_messages");

            migrationBuilder.DropColumn(
                name: "next_retry_at_utc",
                schema: "transactions",
                table: "outbox_messages");

            migrationBuilder.DropColumn(
                name: "frozen_by_admin",
                schema: "accounts",
                table: "accounts");

            migrationBuilder.CreateIndex(
                name: "ix_outbox_messages_unprocessed",
                schema: "transactions",
                table: "outbox_messages",
                column: "id",
                filter: "processed_at_utc IS NULL");
        }
    }
}
