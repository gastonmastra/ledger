using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ledger.Modules.Debts.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class DebtOffsets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "Offset",
                schema: "debts",
                table: "debts",
                type: "numeric(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateTable(
                name: "debt_offsets",
                schema: "debts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    DebtId = table.Column<Guid>(type: "uuid", nullable: false),
                    OppositeDebtId = table.Column<Guid>(type: "uuid", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_debt_offsets", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_debt_offsets_DebtId",
                schema: "debts",
                table: "debt_offsets",
                column: "DebtId");

            migrationBuilder.CreateIndex(
                name: "IX_debt_offsets_OppositeDebtId",
                schema: "debts",
                table: "debt_offsets",
                column: "OppositeDebtId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "debt_offsets",
                schema: "debts");

            migrationBuilder.DropColumn(
                name: "Offset",
                schema: "debts",
                table: "debts");
        }
    }
}
