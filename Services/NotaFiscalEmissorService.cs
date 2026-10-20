using System.Security.Cryptography;
using GestPro.Data;
using GestPro.Models;
using Microsoft.EntityFrameworkCore;

namespace GestPro.Services
{
    public interface INotaFiscalEmissorService
    {
        Task<NotaFiscal> EmitirAsync(int pedidoId, CancellationToken cancellationToken = default);
    }

    public sealed class NotaFiscalEmissorService : INotaFiscalEmissorService
    {
        private readonly AppDbContext _context;
        public NotaFiscalEmissorService(AppDbContext context) => _context = context;

        public async Task<NotaFiscal> EmitirAsync(int pedidoId, CancellationToken cancellationToken = default)
        {
            // MAX+1 é check-then-act: dois pedidos faturados ao mesmo tempo
            // calculam o mesmo número. O índice único (Numero, Serie) — e o de
            // PedidoId — detectam a colisão e a tentativa seguinte recalcula.
            const int maxAttempts = 5;

            for (var attempt = 1; ; attempt++)
            {
                // Uma transação por tentativa: no PostgreSQL um erro de unicidade
                // aborta a transação corrente, então não dá para reaproveitá-la.
                await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
                try
                {
                    var order = await _context.Orders.Include(o => o.Customer).Include(o => o.Items).SingleOrDefaultAsync(o => o.Id == pedidoId, cancellationToken)
                        ?? throw new InvalidOperationException("Pedido não encontrado.");
                    if (order.Status != OrderStatus.Concluido) throw new InvalidOperationException("Somente pedidos concluídos podem ser faturados.");
                    if (await _context.NotasFiscais.AnyAsync(n => n.PedidoId == pedidoId, cancellationToken)) throw new InvalidOperationException("Este pedido já possui nota fiscal.");
                    var numero = (await _context.NotasFiscais.MaxAsync(n => (int?)n.Numero, cancellationToken) ?? 0) + 1;
                    var nf = new NotaFiscal
                    {
                        Numero = numero,
                        Serie = "1",
                        DataEmissao = DateTime.UtcNow,
                        ClienteId = order.CustomerId,
                        PedidoId = order.Id,
                        ValorTotal = order.TotalAmount,
                        ValorICMS = decimal.Round(order.TotalAmount * .18m, 2),
                        ValorIPI = 0,
                        ValorPIS = decimal.Round(order.TotalAmount * .0065m, 2),
                        ValorCOFINS = decimal.Round(order.TotalAmount * .03m, 2),
                        Status = "Emitida",
                        ChaveAcesso = Convert.ToHexString(RandomNumberGenerator.GetBytes(22)).ToLowerInvariant()
                    };
                    _context.NotasFiscais.Add(nf);
                    await _context.SaveChangesAsync(cancellationToken);
                    await transaction.CommitAsync(cancellationToken);
                    return nf;
                }
                catch (DbUpdateException ex) when (DbErrors.IsDuplicateKeyViolation(ex) && attempt < maxAttempts)
                {
                    // Colisão de número (ou o mesmo pedido faturado em paralelo).
                    // Desfaz a tentativa e recomeça com o grafo limpo.
                    await transaction.RollbackAsync(cancellationToken);
                    _context.ChangeTracker.Clear();
                }
            }
        }
    }
}
