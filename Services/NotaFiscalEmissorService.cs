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
            await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
            var order = await _context.Orders.Include(o => o.Customer).Include(o => o.Items).SingleOrDefaultAsync(o => o.Id == pedidoId, cancellationToken)
                ?? throw new InvalidOperationException("Pedido não encontrado.");
            if (order.Status != "Concluído") throw new InvalidOperationException("Somente pedidos concluídos podem ser faturados.");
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
    }
}
