using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace OnlineBanking.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Lab2DomainExpansion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "notifications");

            migrationBuilder.AddColumn<Guid>(
                name: "category_id",
                schema: "transactions",
                table: "transactions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "fee_amount",
                schema: "transactions",
                table: "transactions",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "kyc_status",
                schema: "clients",
                table: "clients",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "Unverified");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "updated_at_utc",
                schema: "clients",
                table: "clients",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

            migrationBuilder.Sql("UPDATE clients.clients SET updated_at_utc = created_at_utc WHERE updated_at_utc < '1970-01-01 00:00:00+00';");

            migrationBuilder.AddColumn<string>(
                name: "account_type",
                schema: "accounts",
                table: "accounts",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "Checking");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "closed_at_utc",
                schema: "accounts",
                table: "accounts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "frozen_reason",
                schema: "accounts",
                table: "accounts",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "account_holds",
                schema: "accounts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    reason = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    resolved_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_account_holds", x => x.id);
                    table.CheckConstraint("ck_account_holds_amount_positive", "amount > 0");
                    table.ForeignKey(
                        name: "FK_account_holds_accounts_account_id",
                        column: x => x.account_id,
                        principalSchema: "accounts",
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "account_limits",
                schema: "accounts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    single_transfer_limit = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    daily_transfer_limit = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_account_limits", x => x.id);
                    table.CheckConstraint("ck_account_limits_daily_gte_single", "daily_transfer_limit >= single_transfer_limit");
                    table.CheckConstraint("ck_account_limits_single_positive", "single_transfer_limit > 0");
                    table.ForeignKey(
                        name: "FK_account_limits_accounts_account_id",
                        column: x => x.account_id,
                        principalSchema: "accounts",
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "balance_entries",
                schema: "accounts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    transaction_id = table.Column<Guid>(type: "uuid", nullable: true),
                    entry_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    balance_after = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_balance_entries", x => x.id);
                    table.CheckConstraint("ck_balance_entries_amount_positive", "amount > 0");
                    table.CheckConstraint("ck_balance_entries_balance_after_non_negative", "balance_after >= 0");
                    table.ForeignKey(
                        name: "FK_balance_entries_accounts_account_id",
                        column: x => x.account_id,
                        principalSchema: "accounts",
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "client_kyc_documents",
                schema: "clients",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    document_number = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    submitted_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    reviewed_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    reviewed_by_client_id = table.Column<Guid>(type: "uuid", nullable: true),
                    review_note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_client_kyc_documents", x => x.id);
                    table.ForeignKey(
                        name: "FK_client_kyc_documents_clients_client_id",
                        column: x => x.client_id,
                        principalSchema: "clients",
                        principalTable: "clients",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "client_notification_preferences",
                schema: "notifications",
                columns: table => new
                {
                    client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    phone = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    is_client_active = table.Column<bool>(type: "boolean", nullable: false),
                    email_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    sms_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    push_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    in_app_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    min_amount_threshold = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_client_notification_preferences", x => x.client_id);
                    table.CheckConstraint("ck_notification_preferences_threshold_non_negative", "min_amount_threshold >= 0");
                });

            migrationBuilder.CreateTable(
                name: "client_sessions",
                schema: "clients",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    refresh_token_hash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    revoked_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_client_sessions", x => x.id);
                    table.ForeignKey(
                        name: "FK_client_sessions_clients_client_id",
                        column: x => x.client_id,
                        principalSchema: "clients",
                        principalTable: "clients",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "client_status_history",
                schema: "clients",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    previous_status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    new_status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    changed_by_client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    changed_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_client_status_history", x => x.id);
                    table.ForeignKey(
                        name: "FK_client_status_history_clients_client_id",
                        column: x => x.client_id,
                        principalSchema: "clients",
                        principalTable: "clients",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "notification_templates",
                schema: "notifications",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    event_type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    channel = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    subject_template = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    body_template = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_notification_templates", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "outbox_messages",
                schema: "transactions",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    event_id = table.Column<Guid>(type: "uuid", nullable: false),
                    event_type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    routing_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    payload_json = table.Column<string>(type: "text", nullable: false),
                    correlation_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    occurred_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    processed_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    retry_count = table.Column<int>(type: "integer", nullable: false),
                    last_error = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_outbox_messages", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "transaction_categories",
                schema: "transactions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    is_system = table.Column<bool>(type: "boolean", nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_transaction_categories", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "notification_logs",
                schema: "notifications",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    event_id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    event_type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    channel = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    template_id = table.Column<Guid>(type: "uuid", nullable: true),
                    subject = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    body = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    error_message = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    sent_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    read_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_notification_logs", x => x.id);
                    table.ForeignKey(
                        name: "FK_notification_logs_notification_templates_template_id",
                        column: x => x.template_id,
                        principalSchema: "notifications",
                        principalTable: "notification_templates",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "payment_templates",
                schema: "transactions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    to_iban = table.Column<string>(type: "character varying(34)", maxLength: 34, nullable: false),
                    default_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    category_id = table.Column<Guid>(type: "uuid", nullable: true),
                    description = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: true),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payment_templates", x => x.id);
                    table.CheckConstraint("ck_payment_templates_amount_positive", "default_amount IS NULL OR default_amount > 0");
                    table.ForeignKey(
                        name: "FK_payment_templates_transaction_categories_category_id",
                        column: x => x.category_id,
                        principalSchema: "transactions",
                        principalTable: "transaction_categories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "ix_transactions_category_id",
                schema: "transactions",
                table: "transactions",
                column: "category_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_transactions_fee_non_negative",
                schema: "transactions",
                table: "transactions",
                sql: "fee_amount >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_accounts_blocked_lte_balance",
                schema: "accounts",
                table: "accounts",
                sql: "blocked_amount <= balance");

            migrationBuilder.CreateIndex(
                name: "ix_account_holds_account_status",
                schema: "accounts",
                table: "account_holds",
                columns: new[] { "account_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ux_account_limits_account_id",
                schema: "accounts",
                table: "account_limits",
                column: "account_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_balance_entries_account_created",
                schema: "accounts",
                table: "balance_entries",
                columns: new[] { "account_id", "created_at_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_client_kyc_documents_client_submitted",
                schema: "clients",
                table: "client_kyc_documents",
                columns: new[] { "client_id", "submitted_at_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_client_kyc_documents_status_submitted",
                schema: "clients",
                table: "client_kyc_documents",
                columns: new[] { "status", "submitted_at_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_client_sessions_client_id",
                schema: "clients",
                table: "client_sessions",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ux_client_sessions_refresh_token_hash",
                schema: "clients",
                table: "client_sessions",
                column: "refresh_token_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_client_status_history_client_changed",
                schema: "clients",
                table: "client_status_history",
                columns: new[] { "client_id", "changed_at_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_notification_logs_client_created",
                schema: "notifications",
                table: "notification_logs",
                columns: new[] { "client_id", "created_at_utc" });

            migrationBuilder.CreateIndex(
                name: "IX_notification_logs_template_id",
                schema: "notifications",
                table: "notification_logs",
                column: "template_id");

            migrationBuilder.CreateIndex(
                name: "ux_notification_logs_idempotency",
                schema: "notifications",
                table: "notification_logs",
                columns: new[] { "event_id", "client_id", "channel" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_notification_templates_event_channel",
                schema: "notifications",
                table: "notification_templates",
                columns: new[] { "event_type", "channel" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_outbox_messages_unprocessed",
                schema: "transactions",
                table: "outbox_messages",
                column: "id",
                filter: "processed_at_utc IS NULL");

            migrationBuilder.CreateIndex(
                name: "ux_outbox_messages_event_id",
                schema: "transactions",
                table: "outbox_messages",
                column: "event_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_payment_templates_category_id",
                schema: "transactions",
                table: "payment_templates",
                column: "category_id");

            migrationBuilder.CreateIndex(
                name: "ix_payment_templates_client_id",
                schema: "transactions",
                table: "payment_templates",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ux_transaction_categories_code",
                schema: "transactions",
                table: "transaction_categories",
                column: "code",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_transactions_transaction_categories_category_id",
                schema: "transactions",
                table: "transactions",
                column: "category_id",
                principalSchema: "transactions",
                principalTable: "transaction_categories",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_transactions_transaction_categories_category_id",
                schema: "transactions",
                table: "transactions");

            migrationBuilder.DropTable(
                name: "account_holds",
                schema: "accounts");

            migrationBuilder.DropTable(
                name: "account_limits",
                schema: "accounts");

            migrationBuilder.DropTable(
                name: "balance_entries",
                schema: "accounts");

            migrationBuilder.DropTable(
                name: "client_kyc_documents",
                schema: "clients");

            migrationBuilder.DropTable(
                name: "client_notification_preferences",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "client_sessions",
                schema: "clients");

            migrationBuilder.DropTable(
                name: "client_status_history",
                schema: "clients");

            migrationBuilder.DropTable(
                name: "notification_logs",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "outbox_messages",
                schema: "transactions");

            migrationBuilder.DropTable(
                name: "payment_templates",
                schema: "transactions");

            migrationBuilder.DropTable(
                name: "notification_templates",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "transaction_categories",
                schema: "transactions");

            migrationBuilder.DropIndex(
                name: "ix_transactions_category_id",
                schema: "transactions",
                table: "transactions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_transactions_fee_non_negative",
                schema: "transactions",
                table: "transactions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_accounts_blocked_lte_balance",
                schema: "accounts",
                table: "accounts");

            migrationBuilder.DropColumn(
                name: "category_id",
                schema: "transactions",
                table: "transactions");

            migrationBuilder.DropColumn(
                name: "fee_amount",
                schema: "transactions",
                table: "transactions");

            migrationBuilder.DropColumn(
                name: "kyc_status",
                schema: "clients",
                table: "clients");

            migrationBuilder.DropColumn(
                name: "updated_at_utc",
                schema: "clients",
                table: "clients");

            migrationBuilder.DropColumn(
                name: "account_type",
                schema: "accounts",
                table: "accounts");

            migrationBuilder.DropColumn(
                name: "closed_at_utc",
                schema: "accounts",
                table: "accounts");

            migrationBuilder.DropColumn(
                name: "frozen_reason",
                schema: "accounts",
                table: "accounts");
        }
    }
}
