using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Warehouse.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDepartmentDocuments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Departments",
                schema: "Business",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    CreatedOn = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    LastModifiedOn = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LastModifiedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    ConcurrencyStamp = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWID()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Departments", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DepartmentDeliveries",
                schema: "Business",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DocumentNumber = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Date = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    WarehouseId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DepartmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReceiverPersonId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    CreatedOn = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    LastModifiedOn = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LastModifiedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    ConcurrencyStamp = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWID()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DepartmentDeliveries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DepartmentDeliveries_Departments_DepartmentId",
                        column: x => x.DepartmentId,
                        principalSchema: "Business",
                        principalTable: "Departments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DepartmentDeliveries_People_ReceiverPersonId",
                        column: x => x.ReceiverPersonId,
                        principalSchema: "Business",
                        principalTable: "People",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DepartmentDeliveries_Warehouses_WarehouseId",
                        column: x => x.WarehouseId,
                        principalSchema: "Business",
                        principalTable: "Warehouses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DepartmentReceipts",
                schema: "Business",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DocumentNumber = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Date = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    WarehouseId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DepartmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DelivererPersonId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    CreatedOn = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    LastModifiedOn = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LastModifiedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    ConcurrencyStamp = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWID()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DepartmentReceipts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DepartmentReceipts_Departments_DepartmentId",
                        column: x => x.DepartmentId,
                        principalSchema: "Business",
                        principalTable: "Departments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DepartmentReceipts_People_DelivererPersonId",
                        column: x => x.DelivererPersonId,
                        principalSchema: "Business",
                        principalTable: "People",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DepartmentReceipts_Warehouses_WarehouseId",
                        column: x => x.WarehouseId,
                        principalSchema: "Business",
                        principalTable: "Warehouses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DepartmentDeliveryItems",
                schema: "Business",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DepartmentDeliveryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    AssetNumber = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    CreatedOn = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    LastModifiedOn = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LastModifiedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DepartmentDeliveryItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DepartmentDeliveryItems_DepartmentDeliveries_DepartmentDeliveryId",
                        column: x => x.DepartmentDeliveryId,
                        principalSchema: "Business",
                        principalTable: "DepartmentDeliveries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_DepartmentDeliveryItems_Products_ProductId",
                        column: x => x.ProductId,
                        principalSchema: "Business",
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DepartmentReceiptItems",
                schema: "Business",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DepartmentReceiptId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    AssetNumber = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    CreatedOn = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    LastModifiedOn = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LastModifiedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DepartmentReceiptItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DepartmentReceiptItems_DepartmentReceipts_DepartmentReceiptId",
                        column: x => x.DepartmentReceiptId,
                        principalSchema: "Business",
                        principalTable: "DepartmentReceipts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_DepartmentReceiptItems_Products_ProductId",
                        column: x => x.ProductId,
                        principalSchema: "Business",
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DepartmentDeliveries_Date",
                schema: "Business",
                table: "DepartmentDeliveries",
                column: "Date");

            migrationBuilder.CreateIndex(
                name: "IX_DepartmentDeliveries_DepartmentId",
                schema: "Business",
                table: "DepartmentDeliveries",
                column: "DepartmentId");

            migrationBuilder.CreateIndex(
                name: "IX_DepartmentDeliveries_DocumentNumber",
                schema: "Business",
                table: "DepartmentDeliveries",
                column: "DocumentNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DepartmentDeliveries_ReceiverPersonId",
                schema: "Business",
                table: "DepartmentDeliveries",
                column: "ReceiverPersonId");

            migrationBuilder.CreateIndex(
                name: "IX_DepartmentDeliveries_WarehouseId",
                schema: "Business",
                table: "DepartmentDeliveries",
                column: "WarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_DepartmentDeliveryItems_DepartmentDeliveryId",
                schema: "Business",
                table: "DepartmentDeliveryItems",
                column: "DepartmentDeliveryId");

            migrationBuilder.CreateIndex(
                name: "IX_DepartmentDeliveryItems_ProductId",
                schema: "Business",
                table: "DepartmentDeliveryItems",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_DepartmentReceiptItems_DepartmentReceiptId",
                schema: "Business",
                table: "DepartmentReceiptItems",
                column: "DepartmentReceiptId");

            migrationBuilder.CreateIndex(
                name: "IX_DepartmentReceiptItems_ProductId",
                schema: "Business",
                table: "DepartmentReceiptItems",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_DepartmentReceipts_Date",
                schema: "Business",
                table: "DepartmentReceipts",
                column: "Date");

            migrationBuilder.CreateIndex(
                name: "IX_DepartmentReceipts_DelivererPersonId",
                schema: "Business",
                table: "DepartmentReceipts",
                column: "DelivererPersonId");

            migrationBuilder.CreateIndex(
                name: "IX_DepartmentReceipts_DepartmentId",
                schema: "Business",
                table: "DepartmentReceipts",
                column: "DepartmentId");

            migrationBuilder.CreateIndex(
                name: "IX_DepartmentReceipts_DocumentNumber",
                schema: "Business",
                table: "DepartmentReceipts",
                column: "DocumentNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DepartmentReceipts_WarehouseId",
                schema: "Business",
                table: "DepartmentReceipts",
                column: "WarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_Departments_Title",
                schema: "Business",
                table: "Departments",
                column: "Title",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DepartmentDeliveryItems",
                schema: "Business");

            migrationBuilder.DropTable(
                name: "DepartmentReceiptItems",
                schema: "Business");

            migrationBuilder.DropTable(
                name: "DepartmentDeliveries",
                schema: "Business");

            migrationBuilder.DropTable(
                name: "DepartmentReceipts",
                schema: "Business");

            migrationBuilder.DropTable(
                name: "Departments",
                schema: "Business");
        }
    }
}
