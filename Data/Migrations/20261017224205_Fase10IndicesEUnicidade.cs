using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GestPro.Data.Migrations
{
    /// <inheritdoc />
    public partial class Fase10IndicesEUnicidade : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Antes de criar o índice único em Orders.OrderNumber, resolve eventuais
            // números duplicados deixados pela numeração antiga (checagem em memória
            // sem constraint = check-then-act). Sem este passo a criação do índice
            // falharia e derrubaria o deploy em uma base já com duplicados.
            if (ActiveProvider.Contains("Npgsql", StringComparison.OrdinalIgnoreCase))
            {
                migrationBuilder.Sql(
                    "UPDATE \"Orders\" SET \"OrderNumber\" = COALESCE(\"OrderNumber\", '') || '-DUP-' || \"Id\" " +
                    "WHERE \"Id\" NOT IN (SELECT MIN(\"Id\") FROM \"Orders\" GROUP BY \"OrderNumber\");");
            }
            else if (ActiveProvider.Contains("Sqlite", StringComparison.OrdinalIgnoreCase))
            {
                migrationBuilder.Sql(
                    "UPDATE Orders SET OrderNumber = COALESCE(OrderNumber, '') || '-DUP-' || Id " +
                    "WHERE Id NOT IN (SELECT MIN(Id) FROM Orders GROUP BY OrderNumber);");
            }

            migrationBuilder.CreateIndex(
                name: "IX_Orders_OrderDate",
                table: "Orders",
                column: "OrderDate");

            migrationBuilder.CreateIndex(
                name: "IX_Orders_OrderNumber",
                table: "Orders",
                column: "OrderNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Orders_Status",
                table: "Orders",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_NotasFiscais_DataEmissao",
                table: "NotasFiscais",
                column: "DataEmissao");

            migrationBuilder.CreateIndex(
                name: "IX_NotasFiscais_Status",
                table: "NotasFiscais",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_FinancialTransactions_Date",
                table: "FinancialTransactions",
                column: "Date");

            migrationBuilder.CreateIndex(
                name: "IX_FinancialTransactions_Type",
                table: "FinancialTransactions",
                column: "Type");

            migrationBuilder.CreateIndex(
                name: "IX_Customers_CpfCnpj",
                table: "Customers",
                column: "CpfCnpj");

            migrationBuilder.CreateIndex(
                name: "IX_Customers_Name",
                table: "Customers",
                column: "Name");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Orders_OrderDate",
                table: "Orders");

            migrationBuilder.DropIndex(
                name: "IX_Orders_OrderNumber",
                table: "Orders");

            migrationBuilder.DropIndex(
                name: "IX_Orders_Status",
                table: "Orders");

            migrationBuilder.DropIndex(
                name: "IX_NotasFiscais_DataEmissao",
                table: "NotasFiscais");

            migrationBuilder.DropIndex(
                name: "IX_NotasFiscais_Status",
                table: "NotasFiscais");

            migrationBuilder.DropIndex(
                name: "IX_FinancialTransactions_Date",
                table: "FinancialTransactions");

            migrationBuilder.DropIndex(
                name: "IX_FinancialTransactions_Type",
                table: "FinancialTransactions");

            migrationBuilder.DropIndex(
                name: "IX_Customers_CpfCnpj",
                table: "Customers");

            migrationBuilder.DropIndex(
                name: "IX_Customers_Name",
                table: "Customers");
        }
    }
}
