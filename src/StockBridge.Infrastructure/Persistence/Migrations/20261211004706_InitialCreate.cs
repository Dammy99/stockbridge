using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace StockBridge.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261211004706_InitialCreate : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "inbox_messages",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                source = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                topic = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                delivery_id = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                event_id = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                triggered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                duplicate_count = table.Column<int>(type: "integer", nullable: false),
                aggregate_key = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                payload = table.Column<string>(type: "jsonb", nullable: true),
                correlation_id = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                attempts = table.Column<int>(type: "integer", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                next_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                locked_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                processed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                last_error = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_inbox_messages", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "job_runs",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                trigger = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                finished_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                bulk_operation_id = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                object_count = table.Column<int>(type: "integer", nullable: false),
                summary = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                last_error = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_job_runs", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "orders",
            columns: table => new
            {
                shopify_order_id = table.Column<long>(type: "bigint", nullable: false),
                order_name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                erp_order_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                total = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                shopify_created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                shopify_updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_orders", x => x.shopify_order_id);
            });

        migrationBuilder.CreateTable(
            name: "outbox_messages",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                target = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                type = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                idempotency_key = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                aggregate_key = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                payload = table.Column<string>(type: "jsonb", nullable: true),
                correlation_id = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                attempts = table.Column<int>(type: "integer", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                next_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                locked_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                processed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                last_error = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_outbox_messages", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "product_mappings",
            columns: table => new
            {
                shopify_variant_id = table.Column<long>(type: "bigint", nullable: false),
                shopify_product_id = table.Column<long>(type: "bigint", nullable: false),
                inventory_item_id = table.Column<long>(type: "bigint", nullable: false),
                sku = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                product_title = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                variant_title = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                is_syncable = table.Column<bool>(type: "boolean", nullable: false),
                issue = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                shopify_updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_product_mappings", x => x.shopify_variant_id);
            });

        migrationBuilder.CreateTable(
            name: "reservations",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                shopify_order_id = table.Column<long>(type: "bigint", nullable: false),
                sku = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                quantity = table.Column<int>(type: "integer", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                erp_applied_sequence = table.Column<long>(type: "bigint", nullable: true),
                is_cancelled = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_reservations", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "stock_drifts",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                sku = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                expected = table.Column<int>(type: "integer", nullable: false),
                actual = table.Column<int>(type: "integer", nullable: false),
                detected_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                last_seen_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                resolved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_stock_drifts", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "stock_states",
            columns: table => new
            {
                sku = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                erp_available = table.Column<int>(type: "integer", nullable: true),
                erp_sequence = table.Column<long>(type: "bigint", nullable: false),
                erp_updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                shopify_available = table.Column<int>(type: "integer", nullable: true),
                shopify_updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                expected_shopify_available = table.Column<int>(type: "integer", nullable: true),
                last_synced_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_stock_states", x => x.sku);
            });

        migrationBuilder.CreateTable(
            name: "order_lines",
            columns: table => new
            {
                id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                sku = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                title = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                quantity = table.Column<int>(type: "integer", nullable: false),
                unit_price = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                order_id = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_order_lines", x => x.id);
                table.ForeignKey(
                    name: "fk_order_lines_orders_order_id",
                    column: x => x.order_id,
                    principalTable: "orders",
                    principalColumn: "shopify_order_id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_inbox_messages_aggregate_key_status",
            table: "inbox_messages",
            columns: new[] { "aggregate_key", "status" });

        migrationBuilder.CreateIndex(
            name: "ix_inbox_messages_created_at",
            table: "inbox_messages",
            column: "created_at");

        migrationBuilder.CreateIndex(
            name: "ix_inbox_messages_delivery_id",
            table: "inbox_messages",
            column: "delivery_id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_inbox_messages_source_topic",
            table: "inbox_messages",
            columns: new[] { "source", "topic" });

        migrationBuilder.CreateIndex(
            name: "ix_inbox_messages_status_next_attempt_at",
            table: "inbox_messages",
            columns: new[] { "status", "next_attempt_at" });

        migrationBuilder.CreateIndex(
            name: "ix_job_runs_kind_status",
            table: "job_runs",
            columns: new[] { "kind", "status" });

        migrationBuilder.CreateIndex(
            name: "ix_order_lines_order_id",
            table: "order_lines",
            column: "order_id");

        migrationBuilder.CreateIndex(
            name: "ix_order_lines_sku",
            table: "order_lines",
            column: "sku");

        migrationBuilder.CreateIndex(
            name: "ix_orders_shopify_created_at",
            table: "orders",
            column: "shopify_created_at");

        migrationBuilder.CreateIndex(
            name: "ix_orders_status",
            table: "orders",
            column: "status");

        migrationBuilder.CreateIndex(
            name: "ix_outbox_messages_aggregate_key_status",
            table: "outbox_messages",
            columns: new[] { "aggregate_key", "status" });

        migrationBuilder.CreateIndex(
            name: "ix_outbox_messages_created_at",
            table: "outbox_messages",
            column: "created_at");

        migrationBuilder.CreateIndex(
            name: "ix_outbox_messages_idempotency_key",
            table: "outbox_messages",
            column: "idempotency_key",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_outbox_messages_status_next_attempt_at",
            table: "outbox_messages",
            columns: new[] { "status", "next_attempt_at" });

        migrationBuilder.CreateIndex(
            name: "ix_outbox_messages_type",
            table: "outbox_messages",
            column: "type");

        migrationBuilder.CreateIndex(
            name: "ix_product_mappings_inventory_item_id",
            table: "product_mappings",
            column: "inventory_item_id");

        migrationBuilder.CreateIndex(
            name: "ix_product_mappings_sku",
            table: "product_mappings",
            column: "sku");

        migrationBuilder.CreateIndex(
            name: "ix_reservations_shopify_order_id",
            table: "reservations",
            column: "shopify_order_id");

        migrationBuilder.CreateIndex(
            name: "ix_reservations_sku",
            table: "reservations",
            column: "sku");

        migrationBuilder.CreateIndex(
            name: "ix_stock_drifts_sku_resolved_at",
            table: "stock_drifts",
            columns: new[] { "sku", "resolved_at" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "inbox_messages");

        migrationBuilder.DropTable(
            name: "job_runs");

        migrationBuilder.DropTable(
            name: "order_lines");

        migrationBuilder.DropTable(
            name: "outbox_messages");

        migrationBuilder.DropTable(
            name: "product_mappings");

        migrationBuilder.DropTable(
            name: "reservations");

        migrationBuilder.DropTable(
            name: "stock_drifts");

        migrationBuilder.DropTable(
            name: "stock_states");

        migrationBuilder.DropTable(
            name: "orders");
    }
}
