using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace OnlineBanking.TransactionService.Data.Migrations
{
    /// <inheritdoc />
    public partial class InitialTransactionsSchema : Migration
    {
        private static readonly string[] FromAccountCreatedColumns = ["from_account_id", "created_at_utc"];
        private static readonly string[] ToAccountCreatedColumns = ["to_account_id", "created_at_utc"];
        private static readonly string[] ClientIdempotencyColumns = ["initiated_by_client_id", "idempotency_key"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "transactions");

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
                    next_retry_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    dead_lettered_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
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

            migrationBuilder.CreateTable(
                name: "transactions",
                schema: "transactions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    initiated_by_client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    to_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    to_iban = table.Column<string>(type: "character varying(34)", maxLength: 34, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    fee_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false, defaultValue: 0m),
                    currency = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    category_id = table.Column<Guid>(type: "uuid", nullable: true),
                    description = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: true),
                    idempotency_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    failure_code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    failure_error_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    failure_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    completed_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_transactions", x => x.id);
                    table.CheckConstraint("ck_transactions_amount_positive", "amount > 0");
                    table.CheckConstraint("ck_transactions_fee_non_negative", "fee_amount >= 0");
                    table.ForeignKey(
                        name: "FK_transactions_transaction_categories_category_id",
                        column: x => x.category_id,
                        principalSchema: "transactions",
                        principalTable: "transaction_categories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "ix_outbox_messages_unprocessed",
                schema: "transactions",
                table: "outbox_messages",
                column: "id",
                filter: "processed_at_utc IS NULL AND dead_lettered_at_utc IS NULL");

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

            migrationBuilder.CreateIndex(
                name: "ix_transactions_category_id",
                schema: "transactions",
                table: "transactions",
                column: "category_id");

            migrationBuilder.CreateIndex(
                name: "ix_transactions_created_at_utc",
                schema: "transactions",
                table: "transactions",
                column: "created_at_utc");

            migrationBuilder.CreateIndex(
                name: "ix_transactions_from_account_created",
                schema: "transactions",
                table: "transactions",
                columns: FromAccountCreatedColumns);

            migrationBuilder.CreateIndex(
                name: "ix_transactions_from_account_id",
                schema: "transactions",
                table: "transactions",
                column: "from_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_transactions_to_account_created",
                schema: "transactions",
                table: "transactions",
                columns: ToAccountCreatedColumns);

            migrationBuilder.CreateIndex(
                name: "ix_transactions_to_account_id",
                schema: "transactions",
                table: "transactions",
                column: "to_account_id");

            migrationBuilder.CreateIndex(
                name: "ux_transactions_client_idempotency_key",
                schema: "transactions",
                table: "transactions",
                columns: ClientIdempotencyColumns,
                unique: true,
                filter: "idempotency_key IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "outbox_messages",
                schema: "transactions");

            migrationBuilder.DropTable(
                name: "payment_templates",
                schema: "transactions");

            migrationBuilder.DropTable(
                name: "transactions",
                schema: "transactions");

            migrationBuilder.DropTable(
                name: "transaction_categories",
                schema: "transactions");
        }
    }
}
