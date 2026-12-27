using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Inventory.Persistence.Migrations
{
    /// <summary>
    /// T2-03: the reservations table becomes the customer orders' (K1, K6). It only adds: every existing row says that it is
    /// a reservation, that the ledger names it by the kind Reservation and that its priority is normal; its code, last
    /// day, movements and balances are untouched, and no line, allocation or history is made up for it. Going back drops
    /// what the new columns and tables hold, and is refused once a document was written under the kind CustomerOrder.
    /// </summary>
    public partial class AddCustomerOrders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence(
                name: "CustomerOrderCodes",
                schema: "inventory");

            // No cache: a restart of the server would skip the cached order codes.
            migrationBuilder.Sql("ALTER SEQUENCE [inventory].[CustomerOrderCodes] NO CACHE;");

            migrationBuilder.AlterColumn<DateOnly>(
                name: "ExpiresAt",
                schema: "inventory",
                table: "Reservations",
                type: "date",
                nullable: true,
                oldClrType: typeof(DateOnly),
                oldType: "date");

            migrationBuilder.AddColumn<string>(
                name: "CancelReason",
                schema: "inventory",
                table: "Reservations",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CancelledAt",
                schema: "inventory",
                table: "Reservations",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CancelledBy",
                schema: "inventory",
                table: "Reservations",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ConvertedAt",
                schema: "inventory",
                table: "Reservations",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ConvertedBy",
                schema: "inventory",
                table: "Reservations",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "DeliveryDate",
                schema: "inventory",
                table: "Reservations",
                type: "date",
                nullable: true);

            // The value of the existing rows; the default goes at once, so a later row can never forget what it is.
            foreach (var column in new[] { "Type", "DocumentKind", "Priority" })
            {
                migrationBuilder.Sql($"""
                    ALTER TABLE [inventory].[Reservations] ADD [{column}] tinyint NOT NULL CONSTRAINT [DF_Reservations_{column}] DEFAULT CAST(1 AS tinyint);
                    ALTER TABLE [inventory].[Reservations] DROP CONSTRAINT [DF_Reservations_{column}];
                    """);
            }

            migrationBuilder.AddColumn<byte[]>(
                name: "RowVersion",
                schema: "inventory",
                table: "Reservations",
                type: "rowversion",
                rowVersion: true,
                nullable: false);

            migrationBuilder.CreateTable(
                name: "CustomerOrderEvents",
                schema: "inventory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<byte>(type: "tinyint", nullable: false),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PreviousQuantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: true),
                    Quantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: true),
                    MovementId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    IdempotencyKey = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    RequestHash = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerOrderEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CustomerOrderEvents_Reservations_OrderId",
                        column: x => x.OrderId,
                        principalSchema: "inventory",
                        principalTable: "Reservations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CustomerOrderLines",
                schema: "inventory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LineNo = table.Column<int>(type: "int", nullable: false),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: true),
                    AllocatedQuantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    EnteredUnitId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    EnteredQuantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: true),
                    UnitPrice = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: true),
                    Currency = table.Column<string>(type: "char(3)", unicode: false, fixedLength: true, maxLength: 3, nullable: true),
                    Rate = table.Column<decimal>(type: "decimal(18,6)", precision: 18, scale: 6, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerOrderLines", x => x.Id);
                    table.CheckConstraint("CK_CustomerOrderLines_Allocated", "[AllocatedQuantity] >= 0 AND [AllocatedQuantity] <= ISNULL([Quantity], 0)");
                    table.CheckConstraint("CK_CustomerOrderLines_Quantity", "[Quantity] IS NULL OR [Quantity] >= 0");
                    table.ForeignKey(
                        name: "FK_CustomerOrderLines_Reservations_OrderId",
                        column: x => x.OrderId,
                        principalSchema: "inventory",
                        principalTable: "Reservations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProductAllocations",
                schema: "inventory",
                columns: table => new
                {
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BranchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProductAllocations", x => new { x.ProductId, x.BranchId });
                    table.CheckConstraint("CK_ProductAllocations_Quantity", "[Quantity] >= 0");
                });

            migrationBuilder.CreateIndex(
                name: "IX_Reservations_BranchId_Type_ClosedAt_DeliveryDate",
                schema: "inventory",
                table: "Reservations",
                columns: new[] { "BranchId", "Type", "ClosedAt", "DeliveryDate" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Reservations_DocumentKind",
                schema: "inventory",
                table: "Reservations",
                sql: "[DocumentKind] IN (1, 2)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Reservations_ExpiresAt",
                schema: "inventory",
                table: "Reservations",
                sql: "([Type] = 1 AND [ExpiresAt] IS NOT NULL) OR ([Type] <> 1 AND [ExpiresAt] IS NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerOrderEvents_CompanyId_IdempotencyKey",
                schema: "inventory",
                table: "CustomerOrderEvents",
                columns: new[] { "CompanyId", "IdempotencyKey" },
                unique: true,
                filter: "[IdempotencyKey] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerOrderEvents_OrderId_CreatedAt",
                schema: "inventory",
                table: "CustomerOrderEvents",
                columns: new[] { "OrderId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_CustomerOrderLines_OrderId_ProductId",
                schema: "inventory",
                table: "CustomerOrderLines",
                columns: new[] { "OrderId", "ProductId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CustomerOrderLines_ProductId",
                schema: "inventory",
                table: "CustomerOrderLines",
                column: "ProductId",
                filter: "[Quantity] IS NOT NULL")
                .Annotation("SqlServer:Include", new[] { "OrderId", "Quantity", "AllocatedQuantity" });

            // Append-only at the database level too, like the ledger. A trigger must be alone in its batch.
            migrationBuilder.Sql("EXEC(N'CREATE TRIGGER [inventory].[TR_CustomerOrderEvents_Immutable] ON [inventory].[CustomerOrderEvents] INSTEAD OF UPDATE, DELETE AS BEGIN SET NOCOUNT ON; THROW 50001, N''The history of an order cannot be changed or deleted.'', 1; END');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The version before knows only the kind Reservation: movements and goods under the new kind would belong to nothing.
            migrationBuilder.Sql("IF EXISTS (SELECT 1 FROM [inventory].[Reservations] WHERE [DocumentKind] = 2) THROW 50002, N'MS- numaralı sipariş ya da ayırma var; bu sürümden geri dönülmez, yedekten dönün.', 1;");

            migrationBuilder.Sql("DROP TRIGGER IF EXISTS [inventory].[TR_CustomerOrderEvents_Immutable];");

            migrationBuilder.DropTable(
                name: "CustomerOrderEvents",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "CustomerOrderLines",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "ProductAllocations",
                schema: "inventory");

            migrationBuilder.DropIndex(
                name: "IX_Reservations_BranchId_Type_ClosedAt_DeliveryDate",
                schema: "inventory",
                table: "Reservations");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Reservations_DocumentKind",
                schema: "inventory",
                table: "Reservations");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Reservations_ExpiresAt",
                schema: "inventory",
                table: "Reservations");

            // An order has no last day, and the column takes none again.
            migrationBuilder.Sql("UPDATE [inventory].[Reservations] SET [ExpiresAt] = COALESCE([DeliveryDate], CAST([CreatedAt] AS date)) WHERE [ExpiresAt] IS NULL;");

            migrationBuilder.DropColumn(
                name: "CancelReason",
                schema: "inventory",
                table: "Reservations");

            migrationBuilder.DropColumn(
                name: "CancelledAt",
                schema: "inventory",
                table: "Reservations");

            migrationBuilder.DropColumn(
                name: "CancelledBy",
                schema: "inventory",
                table: "Reservations");

            migrationBuilder.DropColumn(
                name: "ConvertedAt",
                schema: "inventory",
                table: "Reservations");

            migrationBuilder.DropColumn(
                name: "ConvertedBy",
                schema: "inventory",
                table: "Reservations");

            migrationBuilder.DropColumn(
                name: "DeliveryDate",
                schema: "inventory",
                table: "Reservations");

            migrationBuilder.DropColumn(
                name: "DocumentKind",
                schema: "inventory",
                table: "Reservations");

            migrationBuilder.DropColumn(
                name: "Priority",
                schema: "inventory",
                table: "Reservations");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                schema: "inventory",
                table: "Reservations");

            migrationBuilder.DropColumn(
                name: "Type",
                schema: "inventory",
                table: "Reservations");

            migrationBuilder.DropSequence(
                name: "CustomerOrderCodes",
                schema: "inventory");

            migrationBuilder.AlterColumn<DateOnly>(
                name: "ExpiresAt",
                schema: "inventory",
                table: "Reservations",
                type: "date",
                nullable: false,
                oldClrType: typeof(DateOnly),
                oldType: "date",
                oldNullable: true);
        }
    }
}
