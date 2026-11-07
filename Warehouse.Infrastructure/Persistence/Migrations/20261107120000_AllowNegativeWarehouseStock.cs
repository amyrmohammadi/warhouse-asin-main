using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Warehouse.Infrastructure.Persistence.Migrations;

public partial class AllowNegativeWarehouseStock : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropCheckConstraint(
            name: "CK_WarehouseStockBalances_Nonnegative",
            schema: "Business",
            table: "WarehouseStockBalances");

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AddCheckConstraint(
            name: "CK_WarehouseStockBalances_Nonnegative",
            schema: "Business",
            table: "WarehouseStockBalances",
            sql: "[Quantity] >= 0");
}
