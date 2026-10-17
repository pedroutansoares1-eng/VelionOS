using ClosedXML.Excel;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using GestPro.Data;
using System.Security.Claims;

namespace GestPro.Controllers
{
    [Authorize]
    public class ReportsController : Controller
    {
        // Teto de linhas por exportação: evita que um filtro amplo (ou muitos
        // dados) carregue a tabela inteira na memória e derrube o container.
        // 50k linhas é suficiente para relatórios reais e mantém o pico de
        // memória sob controle.
        private const int MaxExportRows = 50_000;

        private readonly AppDbContext _context;

        static ReportsController()
        {
            QuestPDF.Settings.License = LicenseType.Community;
        }

        public ReportsController(AppDbContext context)
        {
            _context = context;
        }

        private int CurrentUserId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

        // Vendedor enxerga apenas os proprios pedidos, igual ao OrdersController.Index.
        private bool IsVendedor => User.IsInRole("Vendedor");

        // Export Orders to Excel (.xlsx)
        public async Task<IActionResult> ExportOrdersExcel(string? status, DateTime? startDate, DateTime? endDate)
        {
            var query = _context.Orders
                .Include(o => o.Customer)
                .Include(o => o.User)
                .AsQueryable();

            if (IsVendedor)
                query = query.Where(o => o.UserId == CurrentUserId);

            if (!string.IsNullOrWhiteSpace(status))
                query = query.Where(o => o.Status == status);

            if (startDate.HasValue)
                query = query.Where(o => o.OrderDate.Date >= startDate.Value.Date);

            if (endDate.HasValue)
                query = query.Where(o => o.OrderDate.Date <= endDate.Value.Date);

            var orders = await query.OrderByDescending(o => o.OrderDate).Take(MaxExportRows).ToListAsync();

            using var workbook = new XLWorkbook();
            var worksheet = workbook.Worksheets.Add("Pedidos");

            // Headers
            worksheet.Cell(1, 1).Value = "Número";
            worksheet.Cell(1, 2).Value = "Cliente";
            worksheet.Cell(1, 3).Value = "Vendedor";
            worksheet.Cell(1, 4).Value = "Data";
            worksheet.Cell(1, 5).Value = "Status";
            worksheet.Cell(1, 6).Value = "Valor Total (R$)";
            worksheet.Cell(1, 7).Value = "Valor Pago (R$)";
            worksheet.Cell(1, 8).Value = "Saldo Devedor (R$)";

            var headerRange = worksheet.Range(1, 1, 1, 8);
            headerRange.Style.Font.Bold = true;
            headerRange.Style.Fill.BackgroundColor = XLColor.FromHtml("#0D6EFD");
            headerRange.Style.Font.FontColor = XLColor.White;

            int row = 2;
            foreach (var o in orders)
            {
                worksheet.Cell(row, 1).Value = o.OrderNumber;
                worksheet.Cell(row, 2).Value = o.Customer?.Name ?? "-";
                worksheet.Cell(row, 3).Value = o.User?.FullName ?? "-";
                worksheet.Cell(row, 4).Value = o.OrderDate.ToString("dd/MM/yyyy");
                worksheet.Cell(row, 5).Value = o.Status;
                worksheet.Cell(row, 6).Value = o.TotalAmount;
                worksheet.Cell(row, 7).Value = o.AmountPaid;
                worksheet.Cell(row, 8).Value = o.BalanceDue;

                worksheet.Cell(row, 6).Style.NumberFormat.Format = "R$ #,##0.00";
                worksheet.Cell(row, 7).Style.NumberFormat.Format = "R$ #,##0.00";
                worksheet.Cell(row, 8).Style.NumberFormat.Format = "R$ #,##0.00";

                row++;
            }

            worksheet.Columns().AdjustToContents();

            using var stream = new MemoryStream();
            workbook.SaveAs(stream);
            var content = stream.ToArray();

            return File(content, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"GestPro_Pedidos_{DateTime.UtcNow:yyyyMMdd}.xlsx");
        }

        // Export Financial Transactions to Excel (.xlsx)
        public async Task<IActionResult> ExportFinancialExcel(string? type, DateTime? startDate, DateTime? endDate)
        {
            var query = _context.FinancialTransactions
                .Include(t => t.Customer)
                .Include(t => t.Order)
                .AsQueryable();

            if (!string.IsNullOrWhiteSpace(type))
                query = query.Where(t => t.Type == type);

            if (startDate.HasValue)
                query = query.Where(t => t.Date.Date >= startDate.Value.Date);

            if (endDate.HasValue)
                query = query.Where(t => t.Date.Date <= endDate.Value.Date);

            var transactions = await query.OrderByDescending(t => t.Date).Take(MaxExportRows).ToListAsync();

            using var workbook = new XLWorkbook();
            var worksheet = workbook.Worksheets.Add("Fluxo de Caixa");

            worksheet.Cell(1, 1).Value = "ID";
            worksheet.Cell(1, 2).Value = "Data";
            worksheet.Cell(1, 3).Value = "Descrição";
            worksheet.Cell(1, 4).Value = "Tipo";
            worksheet.Cell(1, 5).Value = "Categoria";
            worksheet.Cell(1, 6).Value = "Cliente";
            worksheet.Cell(1, 7).Value = "Pedido";
            worksheet.Cell(1, 8).Value = "Valor (R$)";

            var headerRange = worksheet.Range(1, 1, 1, 8);
            headerRange.Style.Font.Bold = true;
            headerRange.Style.Fill.BackgroundColor = XLColor.FromHtml("#0D6EFD");
            headerRange.Style.Font.FontColor = XLColor.White;

            int row = 2;
            foreach (var t in transactions)
            {
                worksheet.Cell(row, 1).Value = t.Id;
                worksheet.Cell(row, 2).Value = t.Date.ToString("dd/MM/yyyy HH:mm");
                worksheet.Cell(row, 3).Value = t.Description;
                worksheet.Cell(row, 4).Value = t.Type;
                worksheet.Cell(row, 5).Value = t.Category;
                worksheet.Cell(row, 6).Value = t.Customer?.Name ?? "-";
                worksheet.Cell(row, 7).Value = t.Order?.OrderNumber ?? "-";
                worksheet.Cell(row, 8).Value = t.Amount;

                worksheet.Cell(row, 8).Style.NumberFormat.Format = "R$ #,##0.00";

                if (t.Type == "Entrada")
                    worksheet.Cell(row, 4).Style.Font.FontColor = XLColor.Green;
                else
                    worksheet.Cell(row, 4).Style.Font.FontColor = XLColor.Red;

                row++;
            }

            worksheet.Columns().AdjustToContents();

            using var stream = new MemoryStream();
            workbook.SaveAs(stream);
            var content = stream.ToArray();

            return File(content, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"GestPro_Financeiro_{DateTime.UtcNow:yyyyMMdd}.xlsx");
        }

        // Export Order to PDF
        public async Task<IActionResult> ExportOrderPdf(int id)
        {
            var order = await _context.Orders
                .Include(o => o.Customer)
                .Include(o => o.User)
                .Include(o => o.Items)
                .Include(o => o.Payments)
                .FirstOrDefaultAsync(o => o.Id == id);

            if (order == null) return NotFound();

            if (IsVendedor && order.UserId != CurrentUserId)
            {
                return Forbid();
            }

            var pdfStream = Document.Create(container =>
            {
                container.Page(page =>
                {
                    page.Size(PageSizes.A4);
                    page.Margin(2, Unit.Centimetre);
                    page.PageColor(Colors.White);
                    page.DefaultTextStyle(x => x.FontSize(10).FontFamily("Lato"));

                    page.Header().Row(row =>
                    {
                        row.RelativeItem().Column(col =>
                        {
                            col.Item().Text("GestPro - Gestão Comercial").FontSize(18).Bold().FontColor("#0D6EFD");
                            col.Item().Text($"Comprovante do Pedido {order.OrderNumber}").FontSize(12).SemiBold();
                        });

                        row.ConstantItem(120).Column(col =>
                        {
                            col.Item().Text($"Data: {order.OrderDate:dd/MM/yyyy}").AlignRight();
                            col.Item().Text($"Status: {order.Status}").AlignRight().Bold();
                        });
                    });

                    page.Content().PaddingVertical(1, Unit.Centimetre).Column(col =>
                    {
                        col.Item().LineHorizontal(1).LineColor(Colors.Grey.Lighten2);
                        col.Item().PaddingVertical(5);

                        // Customer & Seller details
                        col.Item().Row(row =>
                        {
                            row.RelativeItem().Column(c =>
                            {
                                c.Item().Text("Dados do Cliente:").Bold();
                                c.Item().Text($"Nome: {order.Customer?.Name}");
                                c.Item().Text($"CPF/CNPJ: {order.Customer?.CpfCnpj ?? "N/A"}");
                                c.Item().Text($"Telefone: {order.Customer?.Phone ?? "N/A"}");
                                c.Item().Text($"E-mail: {order.Customer?.Email ?? "N/A"}");
                            });

                            row.RelativeItem().Column(c =>
                            {
                                c.Item().Text("Atendimento:").Bold();
                                c.Item().Text($"Vendedor: {order.User?.FullName ?? "N/A"}");
                                c.Item().Text($"Observações: {order.Observations ?? "Nenhuma"}");
                            });
                        });

                        col.Item().PaddingVertical(10);
                        col.Item().Text("Itens do Pedido").FontSize(14).Bold().FontColor("#0D6EFD");

                        // Items Table
                        col.Item().Table(table =>
                        {
                            table.ColumnsDefinition(columns =>
                            {
                                columns.RelativeColumn(4);
                                columns.RelativeColumn(1);
                                columns.RelativeColumn(2);
                                columns.RelativeColumn(2);
                            });

                            table.Header(header =>
                            {
                                header.Cell().Background("#0D6EFD").Padding(5).Text("Descrição").Bold().FontColor(Colors.White);
                                header.Cell().Background("#0D6EFD").Padding(5).Text("Qtd").Bold().FontColor(Colors.White).AlignRight();
                                header.Cell().Background("#0D6EFD").Padding(5).Text("Preço Unit.").Bold().FontColor(Colors.White).AlignRight();
                                header.Cell().Background("#0D6EFD").Padding(5).Text("Total").Bold().FontColor(Colors.White).AlignRight();
                            });

                            foreach (var item in order.Items)
                            {
                                table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten3).Padding(5).Text(item.Description);
                                table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten3).Padding(5).Text(item.Quantity.ToString()).AlignRight();
                                table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten3).Padding(5).Text($"R$ {item.UnitPrice:N2}").AlignRight();
                                table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten3).Padding(5).Text($"R$ {item.TotalPrice:N2}").AlignRight();
                            }
                        });

                        col.Item().PaddingVertical(10);

                        // Totals summary
                        col.Item().AlignRight().Column(c =>
                        {
                            c.Item().Text($"Valor Total: R$ {order.TotalAmount:N2}").FontSize(12).Bold();
                            c.Item().Text($"Valor Pago: R$ {order.AmountPaid:N2}").FontSize(11).FontColor(Colors.Green.Medium);
                            c.Item().Text($"Saldo Devedor: R$ {order.BalanceDue:N2}").FontSize(12).Bold().FontColor(order.BalanceDue > 0 ? Colors.Red.Medium : Colors.Green.Medium);
                        });

                        // Payment details if any
                        if (order.Payments.Any())
                        {
                            col.Item().PaddingVertical(10);
                            col.Item().Text("Histórico de Pagamentos").FontSize(12).Bold();
                            col.Item().Table(t =>
                            {
                                t.ColumnsDefinition(cd =>
                                {
                                    cd.RelativeColumn(2);
                                    cd.RelativeColumn(2);
                                    cd.RelativeColumn(2);
                                });

                                t.Header(h =>
                                {
                                    h.Cell().Padding(3).Text("Data").Bold();
                                    h.Cell().Padding(3).Text("Forma").Bold();
                                    h.Cell().Padding(3).Text("Valor").Bold().AlignRight();
                                });

                                foreach (var p in order.Payments)
                                {
                                    t.Cell().Padding(3).Text(p.Date.ToString("dd/MM/yyyy HH:mm"));
                                    t.Cell().Padding(3).Text(p.PaymentMethod);
                                    t.Cell().Padding(3).Text($"R$ {p.Amount:N2}").AlignRight();
                                }
                            });
                        }
                    });

                    page.Footer().AlignCenter().Text(x =>
                    {
                        x.Span("GestPro - Sistema de Gestão Comercial | ");
                        x.CurrentPageNumber();
                        x.Span(" de ");
                        x.TotalPages();
                    });
                });
            }).GeneratePdf();

            return File(pdfStream, "application/pdf", $"Pedido_{order.OrderNumber}.pdf");
        }

        // Export Debtors Report to PDF
        public async Task<IActionResult> ExportDebtorsPdf()
        {
            var customersQuery = _context.Customers
                .Include(c => c.Orders)
                .AsQueryable();

            if (IsVendedor)
            {
                // Vendedor so ve clientes/saldos dos proprios pedidos.
                customersQuery = customersQuery.Where(c => c.Orders.Any(o => o.UserId == CurrentUserId));
            }

            var customers = await customersQuery.Take(MaxExportRows).ToListAsync();

            var debtorsList = customers.Select(c =>
            {
                var activeOrders = c.Orders
                    .Where(o => o.Status != "Cancelado" && (!IsVendedor || o.UserId == CurrentUserId))
                    .ToList();
                var totalSpent = activeOrders.Sum(o => o.TotalAmount);
                var totalPaid = activeOrders.Sum(o => o.AmountPaid);
                var balanceDue = totalSpent - totalPaid;

                return new
                {
                    CustomerName = c.Name,
                    Phone = c.Phone ?? "N/A",
                    Email = c.Email ?? "N/A",
                    TotalSpent = totalSpent,
                    TotalPaid = totalPaid,
                    BalanceDue = balanceDue
                };
            })
            .Where(d => d.BalanceDue > 0)
            .OrderByDescending(d => d.BalanceDue)
            .ToList();

            var pdfStream = Document.Create(container =>
            {
                container.Page(page =>
                {
                    page.Size(PageSizes.A4);
                    page.Margin(2, Unit.Centimetre);
                    page.PageColor(Colors.White);
                    page.DefaultTextStyle(x => x.FontSize(10).FontFamily("Lato"));

                    page.Header().Row(row =>
                    {
                        row.RelativeItem().Column(col =>
                        {
                            col.Item().Text("GestPro - Gestão Comercial").FontSize(18).Bold().FontColor("#0D6EFD");
                            col.Item().Text($"Relatório de Clientes Devedores").FontSize(12).SemiBold();
                        });

                        row.ConstantItem(120).Text($"Emissão: {DateTime.UtcNow:dd/MM/yyyy}").AlignRight();
                    });

                    page.Content().PaddingVertical(1, Unit.Centimetre).Column(col =>
                    {
                        col.Item().Table(table =>
                        {
                            table.ColumnsDefinition(columns =>
                            {
                                columns.RelativeColumn(3);
                                columns.RelativeColumn(2);
                                columns.RelativeColumn(2);
                                columns.RelativeColumn(2);
                                columns.RelativeColumn(2);
                            });

                            table.Header(header =>
                            {
                                header.Cell().Background("#0D6EFD").Padding(5).Text("Cliente").Bold().FontColor(Colors.White);
                                header.Cell().Background("#0D6EFD").Padding(5).Text("Telefone").Bold().FontColor(Colors.White);
                                header.Cell().Background("#0D6EFD").Padding(5).Text("Total Comprado").Bold().FontColor(Colors.White).AlignRight();
                                header.Cell().Background("#0D6EFD").Padding(5).Text("Total Pago").Bold().FontColor(Colors.White).AlignRight();
                                header.Cell().Background("#0D6EFD").Padding(5).Text("Saldo Devedor").Bold().FontColor(Colors.White).AlignRight();
                            });

                            foreach (var item in debtorsList)
                            {
                                table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten3).Padding(5).Text(item.CustomerName);
                                table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten3).Padding(5).Text(item.Phone);
                                table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten3).Padding(5).Text($"R$ {item.TotalSpent:N2}").AlignRight();
                                table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten3).Padding(5).Text($"R$ {item.TotalPaid:N2}").AlignRight();
                                table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten3).Padding(5).Text($"R$ {item.BalanceDue:N2}").AlignRight().Bold().FontColor(Colors.Red.Medium);
                            }
                        });

                        col.Item().PaddingVertical(10);
                        col.Item().AlignRight().Text($"Total Geral Pendente: R$ {debtorsList.Sum(d => d.BalanceDue):N2}").FontSize(13).Bold().FontColor(Colors.Red.Medium);
                    });

                    page.Footer().AlignCenter().Text(x =>
                    {
                        x.Span("GestPro - Relatório Gerencial | ");
                        x.CurrentPageNumber();
                        x.Span(" de ");
                        x.TotalPages();
                    });
                });
            }).GeneratePdf();

            return File(pdfStream, "application/pdf", $"Clientes_Devedores_{DateTime.UtcNow:yyyyMMdd}.pdf");
        }
    }
}
