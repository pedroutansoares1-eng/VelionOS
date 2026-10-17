using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using GestPro.Models;

namespace GestPro.Data
{
    public class AppDbContext : DbContext, IDataProtectionKeyContext
    {
        public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
        {
        }

        public DbSet<User> Users { get; set; } = null!;
        public DbSet<Customer> Customers { get; set; } = null!;
        public DbSet<Order> Orders { get; set; } = null!;
        public DbSet<OrderItem> OrderItems { get; set; } = null!;
        public DbSet<Payment> Payments { get; set; } = null!;
        public DbSet<FinancialTransaction> FinancialTransactions { get; set; } = null!;
        public DbSet<EmailConfirmationToken> EmailConfirmationTokens { get; set; } = null!;
        public DbSet<NotaFiscal> NotasFiscais { get; set; } = null!;

        /// <summary>
        /// Chaves do Data Protection persistidas no banco. Sem isso cada restart
        /// do container gera chaves novas, invalidando todos os cookies de sessão
        /// e os tokens antiforgery.
        /// </summary>
        public DbSet<DataProtectionKey> DataProtectionKeys { get; set; } = null!;

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            var utcDateTimeConverter = new ValueConverter<DateTime, DateTime>(
                value => value.Kind == DateTimeKind.Utc ? value : value.ToUniversalTime(),
                value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
            var nullableUtcDateTimeConverter = new ValueConverter<DateTime?, DateTime?>(
                value => value.HasValue
                    ? (value.Value.Kind == DateTimeKind.Utc ? value : value.Value.ToUniversalTime())
                    : value,
                value => value.HasValue
                    ? DateTime.SpecifyKind(value.Value, DateTimeKind.Utc)
                    : value);

            foreach (var entityType in modelBuilder.Model.GetEntityTypes())
            {
                foreach (var property in entityType.GetProperties())
                {
                    if (property.ClrType == typeof(DateTime))
                        property.SetValueConverter(utcDateTimeConverter);
                    else if (property.ClrType == typeof(DateTime?))
                        property.SetValueConverter(nullableUtcDateTimeConverter);
                }
            }

            modelBuilder.Entity<Order>()
                .HasOne(o => o.Customer)
                .WithMany(c => c.Orders)
                .HasForeignKey(o => o.CustomerId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<Order>()
                .HasOne(o => o.User)
                .WithMany(u => u.Orders)
                .HasForeignKey(o => o.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<OrderItem>()
                .HasOne(i => i.Order)
                .WithMany(o => o.Items)
                .HasForeignKey(i => i.OrderId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<Payment>()
                .HasOne(p => p.Order)
                .WithMany(o => o.Payments)
                .HasForeignKey(p => p.OrderId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<FinancialTransaction>()
                .HasOne(t => t.Order)
                .WithMany(o => o.FinancialTransactions)
                .HasForeignKey(t => t.OrderId)
                .OnDelete(DeleteBehavior.SetNull);

            modelBuilder.Entity<FinancialTransaction>()
                .HasOne(t => t.Customer)
                .WithMany(c => c.FinancialTransactions)
                .HasForeignKey(t => t.CustomerId)
                .OnDelete(DeleteBehavior.SetNull);

            modelBuilder.Entity<User>().HasIndex(u => u.Email).IsUnique();
            modelBuilder.Entity<User>().HasIndex(u => u.Username).IsUnique();
            modelBuilder.Entity<EmailConfirmationToken>().HasIndex(t => t.TokenHash).IsUnique();
            modelBuilder.Entity<EmailConfirmationToken>()
                .HasOne(t => t.User).WithMany(u => u.EmailConfirmationTokens)
                .HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<NotaFiscal>().HasIndex(n => new { n.Numero, n.Serie }).IsUnique();
            modelBuilder.Entity<NotaFiscal>().HasIndex(n => n.PedidoId).IsUnique();
            modelBuilder.Entity<NotaFiscal>()
                .HasOne(n => n.Cliente).WithMany(c => c.NotasFiscais)
                .HasForeignKey(n => n.ClienteId).OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<NotaFiscal>()
                .HasOne(n => n.Pedido).WithOne(o => o.NotaFiscal)
                .HasForeignKey<NotaFiscal>(n => n.PedidoId).OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<NotaFiscal>()
                .HasOne(n => n.CanceladoPor).WithMany(u => u.NotasFiscaisCanceladas)
                .HasForeignKey(n => n.CanceladoPorId).OnDelete(DeleteBehavior.SetNull);

            // Índices nas colunas mais filtradas/agrupadas e nas usadas pelas
            // checagens de unicidade. Sem eles, listagens por status/período e as
            // buscas de documento/numeração fazem full scan conforme a base cresce.
            //
            // O índice único em Orders.OrderNumber não é só performance: é o que
            // transforma a numeração (MAX+1 / checagem em memória, que é
            // check-then-act) em algo seguro sob concorrência — a colisão vira
            // violação de unicidade detectável e o chamador tenta o próximo sufixo.
            modelBuilder.Entity<Order>().HasIndex(o => o.OrderNumber).IsUnique();
            modelBuilder.Entity<Order>().HasIndex(o => o.Status);
            modelBuilder.Entity<Order>().HasIndex(o => o.OrderDate);
            modelBuilder.Entity<Customer>().HasIndex(c => c.Name);
            modelBuilder.Entity<Customer>().HasIndex(c => c.CpfCnpj);
            modelBuilder.Entity<FinancialTransaction>().HasIndex(t => t.Type);
            modelBuilder.Entity<FinancialTransaction>().HasIndex(t => t.Date);
            modelBuilder.Entity<NotaFiscal>().HasIndex(n => n.DataEmissao);
            modelBuilder.Entity<NotaFiscal>().HasIndex(n => n.Status);
        }
    }
}
