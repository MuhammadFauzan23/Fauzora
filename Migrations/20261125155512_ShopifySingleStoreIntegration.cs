using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fauzora.Migrations
{
    /// <inheritdoc />
    public partial class ShopifySingleStoreIntegration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_orders_users_CustomerId",
                table: "orders");

            migrationBuilder.AddColumn<string>(
                name: "ShopifyHandle",
                table: "products",
                type: "character varying(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ShopifyProductId",
                table: "products",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ShopifyVariantId",
                table: "products",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "CustomerId",
                table: "orders",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.AddColumn<string>(
                name: "CustomerAddressCountry",
                table: "orders",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ShopifyBuyerEmail",
                table: "orders",
                type: "character varying(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ShopifyBuyerName",
                table: "orders",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ShopifyBuyerPhone",
                table: "orders",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ShopifyOrderId",
                table: "orders",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "DiscountTotal",
                table: "order_items",
                type: "numeric(18,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateTable(
                name: "shopify_webhook_receipts",
                columns: table => new
                {
                    WebhookId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Topic = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ShopifyOrderId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ReceivedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_shopify_webhook_receipts", x => x.WebhookId);
                });

            migrationBuilder.CreateIndex(
                name: "IX_products_ShopifyProductId",
                table: "products",
                column: "ShopifyProductId",
                unique: true,
                filter: "\"ShopifyProductId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_products_ShopifyVariantId",
                table: "products",
                column: "ShopifyVariantId",
                unique: true,
                filter: "\"ShopifyVariantId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_orders_ShopifyOrderId_SellerId",
                table: "orders",
                columns: new[] { "ShopifyOrderId", "SellerId" },
                unique: true,
                filter: "\"ShopifyOrderId\" IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_orders_users_CustomerId",
                table: "orders",
                column: "CustomerId",
                principalTable: "users",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_orders_users_CustomerId",
                table: "orders");

            migrationBuilder.DropTable(
                name: "shopify_webhook_receipts");

            migrationBuilder.DropIndex(
                name: "IX_products_ShopifyProductId",
                table: "products");

            migrationBuilder.DropIndex(
                name: "IX_products_ShopifyVariantId",
                table: "products");

            migrationBuilder.DropIndex(
                name: "IX_orders_ShopifyOrderId_SellerId",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "ShopifyHandle",
                table: "products");

            migrationBuilder.DropColumn(
                name: "ShopifyProductId",
                table: "products");

            migrationBuilder.DropColumn(
                name: "ShopifyVariantId",
                table: "products");

            migrationBuilder.DropColumn(
                name: "CustomerAddressCountry",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "ShopifyBuyerEmail",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "ShopifyBuyerName",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "ShopifyBuyerPhone",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "ShopifyOrderId",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "DiscountTotal",
                table: "order_items");

            migrationBuilder.AlterColumn<string>(
                name: "CustomerId",
                table: "orders",
                type: "text",
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);

            migrationBuilder.AddForeignKey(
                name: "FK_orders_users_CustomerId",
                table: "orders",
                column: "CustomerId",
                principalTable: "users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
