using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class P2MaintenanceCostJournal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "cost_journal_id",
                table: "maintenance_work_orders",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_maintenance_work_orders_cost_journal_id",
                table: "maintenance_work_orders",
                column: "cost_journal_id");

            migrationBuilder.AddForeignKey(
                name: "fk_maintenance_work_orders_journals_cost_journal_id",
                table: "maintenance_work_orders",
                column: "cost_journal_id",
                principalTable: "journals",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // Completed work orders stay final except for the link to their cost journal (and the update stamp).
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION rajex_guard_maintenance_work_order() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' THEN RAISE EXCEPTION 'ledger_integrity: maintenance work orders cannot be deleted; cancel them instead'; END IF;
                    IF OLD.status = 'Completed'
                       AND (to_jsonb(NEW) - 'cost_journal_id' - 'updated_at' - 'updated_by') = (to_jsonb(OLD) - 'cost_journal_id' - 'updated_at' - 'updated_by') THEN
                        RETURN NEW;
                    END IF;
                    IF OLD.status IN ('Completed', 'Cancelled') THEN RAISE EXCEPTION 'ledger_integrity: a % maintenance work order is final', OLD.status; END IF;
                    RETURN NEW;
                END $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION rajex_guard_maintenance_work_order() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' THEN RAISE EXCEPTION 'ledger_integrity: maintenance work orders cannot be deleted; cancel them instead'; END IF;
                    IF OLD.status IN ('Completed', 'Cancelled') THEN RAISE EXCEPTION 'ledger_integrity: a % maintenance work order is final', OLD.status; END IF;
                    RETURN NEW;
                END $$;
                """);

            migrationBuilder.DropForeignKey(
                name: "fk_maintenance_work_orders_journals_cost_journal_id",
                table: "maintenance_work_orders");

            migrationBuilder.DropIndex(
                name: "ix_maintenance_work_orders_cost_journal_id",
                table: "maintenance_work_orders");

            migrationBuilder.DropColumn(
                name: "cost_journal_id",
                table: "maintenance_work_orders");
        }
    }
}
