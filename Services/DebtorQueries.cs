using GestPro.Data;
using GestPro.Models;
using Microsoft.EntityFrameworkCore;

namespace GestPro.Services;

/// <summary>
/// Resumo financeiro de um cliente: total comprado, total pago, saldo e
/// pendências. Calculado por agregação no banco (ver <see cref="DebtorQueries"/>).
/// </summary>
public sealed record DebtorSummary(
    int CustomerId,
    string CustomerName,
    string? Phone,
    string? Email,
    decimal TotalSpent,
    decimal TotalPaid,
    decimal BalanceDue,
    int UnpaidOrdersCount,
    DateTime? OldestUnpaidDate);

/// <summary>
/// Agregação de devedores compartilhada pelo dashboard, pela tela de devedores e
/// pelo relatório em PDF.
/// </summary>
/// <remarks>
/// Antes cada uma dessas telas fazia
/// <c>Customers.Include(c =&gt; c.Orders).ToListAsync()</c> e somava em memória:
/// a carteira inteira de pedidos era materializada a cada abertura de página —
/// dezenas de milhares de linhas por request numa base real, e o custo crescia
/// junto com o histórico (não com o que a tela mostra). Aqui o
/// <c>GROUP BY</c>/<c>SUM</c> roda no banco e só as linhas já agregadas voltam.
/// </remarks>
public static class DebtorQueries
{
    /// <summary>
    /// Agrega os pedidos não cancelados por cliente, do maior saldo devedor para
    /// o menor.
    /// </summary>
    /// <param name="restrictToUserId">
    /// Quando informado, considera apenas pedidos desse vendedor — é o isolamento
    /// por dono que o relatório aplica para o perfil Vendedor.
    /// </param>
    public static IQueryable<DebtorSummary> Debtors(AppDbContext context, int? restrictToUserId = null)
    {
        var orders =
            from c in context.Customers.AsNoTracking()
            from o in c.Orders
            where o.Status != OrderStatus.Cancelado
            select new { Customer = c, Order = o };

        if (restrictToUserId is int userId)
        {
            orders = orders.Where(x => x.Order.UserId == userId);
        }

        // Filtro e ordenação ficam sobre o agrupamento (viram HAVING e ORDER BY de
        // agregado). Filtrar depois do Select em DebtorSummary não é traduzível: o
        // EF não consegue reabrir um construtor de record num WHERE.
        return orders
            .GroupBy(x => new { x.Customer.Id, x.Customer.Name, x.Customer.Phone, x.Customer.Email })
            .Where(g => g.Sum(x => x.Order.TotalAmount) - g.Sum(x => x.Order.AmountPaid) > 0)
            .OrderByDescending(g => g.Sum(x => x.Order.TotalAmount) - g.Sum(x => x.Order.AmountPaid))
            .Select(g => new DebtorSummary(
                g.Key.Id,
                g.Key.Name,
                g.Key.Phone,
                g.Key.Email,
                g.Sum(x => x.Order.TotalAmount),
                g.Sum(x => x.Order.AmountPaid),
                g.Sum(x => x.Order.TotalAmount) - g.Sum(x => x.Order.AmountPaid),
                // Os dois campos abaixo olham pedido a pedido, então viram
                // COUNT/MIN condicionais no SQL (não são somas).
                g.Count(x => x.Order.TotalAmount - x.Order.AmountPaid > 0),
                g.Min(x => x.Order.TotalAmount - x.Order.AmountPaid > 0
                    ? (DateTime?)x.Order.OrderDate
                    : null)));
    }
}
