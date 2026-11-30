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
        public DbSet<LoginVerificationChallenge> LoginVerificationChallenges { get; set; } = null!;
        public DbSet<NotaFiscal> NotasFiscais { get; set; } = null!;
        public DbSet<ContactLead> ContactLeads { get; set; } = null!;

        // ContactLead: sem índice. O único índice que existia (CreatedAtUtc) não
        // tinha nenhuma query leitora — não há listagem de leads no sistema, só
        // inserção — então era custo puro de escrita. Quando a listagem/purge de
        // retenção entrar, o índice volta junto dela.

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

            // Unicidade caso-insensível: o índice é sobre a coluna normalizada.
            // Antes ele ficava em Email/Username crus, então "Admin@x.com" e
            // "admin@x.com" passavam como contas diferentes — e o app só evitava
            // isso com ToLower() na checagem, que é check-then-act (duas
            // requisições simultâneas furavam) e ainda anulava o índice.
            modelBuilder.Entity<User>().HasIndex(u => u.EmailNormalized).IsUnique();
            modelBuilder.Entity<User>().HasIndex(u => u.UsernameNormalized).IsUnique();
            modelBuilder.Entity<EmailConfirmationToken>().HasIndex(t => t.TokenHash).IsUnique();
            modelBuilder.Entity<EmailConfirmationToken>()
                .HasOne(t => t.User).WithMany(u => u.EmailConfirmationTokens)
                .HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<LoginVerificationChallenge>().HasIndex(c => c.ChallengeTokenHash).IsUnique();
            modelBuilder.Entity<LoginVerificationChallenge>().HasIndex(c => c.UserId);
            modelBuilder.Entity<LoginVerificationChallenge>()
                .HasOne<User>().WithMany()
                .HasForeignKey(c => c.UserId).OnDelete(DeleteBehavior.Cascade);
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
            // Documento e e-mail do cliente: o cadastro já recusava duplicados,
            // mas só por checagem prévia. O índice único impede o duplicado que
            // nasce de duas requisições simultâneas.
            modelBuilder.Entity<Customer>().HasIndex(c => c.CpfCnpjNormalized).IsUnique();
            modelBuilder.Entity<Customer>().HasIndex(c => c.EmailNormalized).IsUnique();
            modelBuilder.Entity<FinancialTransaction>().HasIndex(t => t.Type);
            modelBuilder.Entity<FinancialTransaction>().HasIndex(t => t.Date);
            modelBuilder.Entity<NotaFiscal>().HasIndex(n => n.DataEmissao);
            modelBuilder.Entity<NotaFiscal>().HasIndex(n => n.Status);
        }

        /// <summary>
        /// Mantém as colunas *Normalized em sincronia com o valor exibido antes de
        /// qualquer gravação.
        /// </summary>
        /// <remarks>
        /// Fica aqui, e não em cada controller, porque são muitos caminhos de
        /// escrita (seed, cadastro público, admin, edição, backfills) e basta um
        /// esquecer de preencher para o índice único não proteger nada. Como o
        /// valor é sempre recalculado a partir da coluna exibida, um valor forjado
        /// no formulário também é descartado.
        /// </remarks>
        private void NormalizeUniqueFields()
        {
            foreach (var entry in ChangeTracker.Entries())
            {
                if (entry.State != EntityState.Added && entry.State != EntityState.Modified)
                {
                    continue;
                }

                switch (entry.Entity)
                {
                    case User user:
                        user.UsernameNormalized = Normalization.Key(user.Username);
                        user.EmailNormalized = Normalization.Key(user.Email);
                        break;
                    case Customer customer:
                        customer.CpfCnpjNormalized = Normalization.Document(customer.CpfCnpj);
                        customer.EmailNormalized = Normalization.OptionalKey(customer.Email);
                        break;
                }
            }
        }

        public override int SaveChanges()
        {
            NormalizeUniqueFields();
            return base.SaveChanges();
        }

        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            NormalizeUniqueFields();
            return base.SaveChangesAsync(cancellationToken);
        }
    }
}
