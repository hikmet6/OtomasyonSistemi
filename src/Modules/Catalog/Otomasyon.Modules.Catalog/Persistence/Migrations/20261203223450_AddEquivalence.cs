using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Otomasyon.Modules.Catalog.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddEquivalence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "EquivalenceBase",
                schema: "catalog",
                table: "Products",
                type: "nvarchar(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "EquivalenceGroupId",
                schema: "catalog",
                table: "Products",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EquivalenceKey",
                schema: "catalog",
                table: "Products",
                type: "nvarchar(160)",
                maxLength: 160,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "EquivalenceRootCategoryId",
                schema: "catalog",
                table: "Products",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "KeyVersion",
                schema: "catalog",
                table: "Products",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<int>(
                name: "ParseStatus",
                schema: "catalog",
                table: "Products",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "AffixDefinitions",
                schema: "catalog",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CategoryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BrandId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Token = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Position = table.Column<int>(type: "int", nullable: false),
                    ClassCodes = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Effect = table.Column<int>(type: "int", nullable: false),
                    Description = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    Source = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AffixDefinitions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AffixDefinitions_Brands_BrandId",
                        column: x => x.BrandId,
                        principalSchema: "catalog",
                        principalTable: "Brands",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AffixDefinitions_Categories_CategoryId",
                        column: x => x.CategoryId,
                        principalSchema: "catalog",
                        principalTable: "Categories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "BaseCodeAliases",
                schema: "catalog",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CategoryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FromCode = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    ToCode = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BaseCodeAliases", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BaseCodeAliases_Categories_CategoryId",
                        column: x => x.CategoryId,
                        principalSchema: "catalog",
                        principalTable: "Categories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "BaseCodeRules",
                schema: "catalog",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CategoryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FromPattern = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    ToPattern = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BaseCodeRules", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BaseCodeRules_Categories_CategoryId",
                        column: x => x.CategoryId,
                        principalSchema: "catalog",
                        principalTable: "Categories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "EquivalenceClassRelations",
                schema: "catalog",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClassA = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    ClassB = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EquivalenceClassRelations", x => x.Id);
                    table.CheckConstraint("CK_EquivalenceClassRelations_Ordered", "[ClassA] < [ClassB]");
                });

            migrationBuilder.CreateTable(
                name: "EquivalenceGroups",
                schema: "catalog",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    NameSearchKey = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EquivalenceGroups", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "EquivalenceOverrides",
                schema: "catalog",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProductAId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProductBId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EquivalenceOverrides", x => x.Id);
                    table.CheckConstraint("CK_EquivalenceOverrides_Ordered", "[ProductAId] < [ProductBId]");
                    table.ForeignKey(
                        name: "FK_EquivalenceOverrides_Products_ProductAId",
                        column: x => x.ProductAId,
                        principalSchema: "catalog",
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_EquivalenceOverrides_Products_ProductBId",
                        column: x => x.ProductBId,
                        principalSchema: "catalog",
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "EquivalenceStates",
                schema: "catalog",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EquivalenceStates", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ProductAffixes",
                schema: "catalog",
                columns: table => new
                {
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Ordinal = table.Column<int>(type: "int", nullable: false),
                    Token = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    Position = table.Column<int>(type: "int", nullable: false),
                    AffixDefinitionId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ClassCodes = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Effect = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProductAffixes", x => new { x.ProductId, x.Ordinal });
                    table.ForeignKey(
                        name: "FK_ProductAffixes_AffixDefinitions_AffixDefinitionId",
                        column: x => x.AffixDefinitionId,
                        principalSchema: "catalog",
                        principalTable: "AffixDefinitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_ProductAffixes_Products_ProductId",
                        column: x => x.ProductId,
                        principalSchema: "catalog",
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                schema: "catalog",
                table: "EquivalenceStates",
                columns: new[] { "Id", "Version" },
                values: new object[] { 1, 0L });

            migrationBuilder.CreateIndex(
                name: "IX_Products_CompanyId_EquivalenceRootCategoryId_EquivalenceBase",
                schema: "catalog",
                table: "Products",
                columns: new[] { "CompanyId", "EquivalenceRootCategoryId", "EquivalenceBase" });

            migrationBuilder.CreateIndex(
                name: "IX_Products_CompanyId_EquivalenceRootCategoryId_EquivalenceKey",
                schema: "catalog",
                table: "Products",
                columns: new[] { "CompanyId", "EquivalenceRootCategoryId", "EquivalenceKey" },
                filter: "[EquivalenceKey] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Products_EquivalenceGroupId",
                schema: "catalog",
                table: "Products",
                column: "EquivalenceGroupId");

            migrationBuilder.CreateIndex(
                name: "IX_Products_KeyVersion",
                schema: "catalog",
                table: "Products",
                column: "KeyVersion");

            migrationBuilder.CreateIndex(
                name: "IX_AffixDefinitions_BrandId",
                schema: "catalog",
                table: "AffixDefinitions",
                column: "BrandId");

            migrationBuilder.CreateIndex(
                name: "IX_AffixDefinitions_CategoryId",
                schema: "catalog",
                table: "AffixDefinitions",
                column: "CategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_AffixDefinitions_CompanyId_CategoryId_Position_Token_BrandId",
                schema: "catalog",
                table: "AffixDefinitions",
                columns: new[] { "CompanyId", "CategoryId", "Position", "Token", "BrandId" },
                unique: true,
                filter: "[BrandId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AffixDefinitions_CompanyId_CategoryId_Position_Token_NoBrand",
                schema: "catalog",
                table: "AffixDefinitions",
                columns: new[] { "CompanyId", "CategoryId", "Position", "Token" },
                unique: true,
                filter: "[BrandId] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_BaseCodeAliases_CategoryId",
                schema: "catalog",
                table: "BaseCodeAliases",
                column: "CategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_BaseCodeAliases_CompanyId_CategoryId_FromCode",
                schema: "catalog",
                table: "BaseCodeAliases",
                columns: new[] { "CompanyId", "CategoryId", "FromCode" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BaseCodeRules_CategoryId",
                schema: "catalog",
                table: "BaseCodeRules",
                column: "CategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_BaseCodeRules_CompanyId_CategoryId_FromPattern",
                schema: "catalog",
                table: "BaseCodeRules",
                columns: new[] { "CompanyId", "CategoryId", "FromPattern" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EquivalenceClassRelations_CompanyId_ClassA_ClassB",
                schema: "catalog",
                table: "EquivalenceClassRelations",
                columns: new[] { "CompanyId", "ClassA", "ClassB" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EquivalenceGroups_CompanyId_NameSearchKey",
                schema: "catalog",
                table: "EquivalenceGroups",
                columns: new[] { "CompanyId", "NameSearchKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EquivalenceOverrides_ProductAId_ProductBId",
                schema: "catalog",
                table: "EquivalenceOverrides",
                columns: new[] { "ProductAId", "ProductBId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EquivalenceOverrides_ProductBId",
                schema: "catalog",
                table: "EquivalenceOverrides",
                column: "ProductBId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductAffixes_AffixDefinitionId_Token",
                schema: "catalog",
                table: "ProductAffixes",
                columns: new[] { "AffixDefinitionId", "Token" });

            migrationBuilder.AddForeignKey(
                name: "FK_Products_EquivalenceGroups_EquivalenceGroupId",
                schema: "catalog",
                table: "Products",
                column: "EquivalenceGroupId",
                principalSchema: "catalog",
                principalTable: "EquivalenceGroups",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Products_EquivalenceGroups_EquivalenceGroupId",
                schema: "catalog",
                table: "Products");

            migrationBuilder.DropTable(
                name: "BaseCodeAliases",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "BaseCodeRules",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "EquivalenceClassRelations",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "EquivalenceGroups",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "EquivalenceOverrides",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "EquivalenceStates",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "ProductAffixes",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "AffixDefinitions",
                schema: "catalog");

            migrationBuilder.DropIndex(
                name: "IX_Products_CompanyId_EquivalenceRootCategoryId_EquivalenceBase",
                schema: "catalog",
                table: "Products");

            migrationBuilder.DropIndex(
                name: "IX_Products_CompanyId_EquivalenceRootCategoryId_EquivalenceKey",
                schema: "catalog",
                table: "Products");

            migrationBuilder.DropIndex(
                name: "IX_Products_EquivalenceGroupId",
                schema: "catalog",
                table: "Products");

            migrationBuilder.DropIndex(
                name: "IX_Products_KeyVersion",
                schema: "catalog",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "EquivalenceBase",
                schema: "catalog",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "EquivalenceGroupId",
                schema: "catalog",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "EquivalenceKey",
                schema: "catalog",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "EquivalenceRootCategoryId",
                schema: "catalog",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "KeyVersion",
                schema: "catalog",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "ParseStatus",
                schema: "catalog",
                table: "Products");
        }
    }
}
