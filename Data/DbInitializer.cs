using GestPro.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System.Data;

namespace GestPro.Data
{
    public static class DbInitializer
    {
        public static void Initialize(AppDbContext context, bool includeDemoData = true, ILogger? logger = null)
        {
            MigrateWithRetry(context, logger);
            BackfillSecurityStamps(context);
            SeedInitialUsers(context, includeDemoData, logger);
        }

        /// <summary>
        /// Prepara o banco (migrações, legado SQLite e modo WAL) sem semear usuários.
        /// Usado no modo Local-First para permitir que o primeiro administrador seja
        /// criado via <c>/Setup</c>.
        /// </summary>
        public static Task MigrateAndPrepareAsync(AppDbContext context, ILogger? logger = null)
        {
            MigrateWithRetry(context, logger);
            return Task.CompletedTask;
        }

        // Backfill do security stamp: usuarios criados antes da coluna existir
        // ficam com "" (default da migracao). Cada um recebe um GUID proprio para
        // que a rotacao de senha derrube sessoes de verdade.
        private static void BackfillSecurityStamps(AppDbContext context)
        {
            var usersWithoutStamp = context.Users.Where(u => u.SecurityStamp == "" || u.SecurityStamp == null).ToList();
            if (usersWithoutStamp.Count == 0) return;

            foreach (var u in usersWithoutStamp) u.SecurityStamp = Guid.NewGuid().ToString("N");
            context.SaveChanges();
        }

        /// <summary>
        /// Semeia os usuarios iniciais quando o banco esta vazio. E tolerante a
        /// corrida de startup: com varios pods subindo ao mesmo tempo, o primeiro
        /// semeia e os demais recebem violacao de unicidade — tratada como "ja
        /// semeado", nao como falha de boot.
        /// </summary>
        internal static void SeedInitialUsers(AppDbContext context, bool includeDemoData, ILogger? logger)
        {
            if (context.Users.Any()) return;

            InsertInitialUsers(context, includeDemoData, logger);
        }

        /// <summary>
        /// Insere usuarios (e dados de demonstracao) sem a checagem de existencia.
        /// E separado para que o teste exercite diretamente o caminho de tolerancia
        /// a corrida (violacao de unicidade), que e o que acontece quando outro
        /// processo semeou o banco entre a checagem e o INSERT.
        /// </summary>
        internal static void InsertInitialUsers(AppDbContext context, bool includeDemoData, ILogger? logger)
        {
            var adminPassword = Environment.GetEnvironmentVariable("GESTPRO_ADMIN_PASSWORD");
            var vendedorPassword = Environment.GetEnvironmentVariable("GESTPRO_VENDEDOR_PASSWORD");
            if (string.IsNullOrWhiteSpace(adminPassword) || string.IsNullOrWhiteSpace(vendedorPassword))
                throw new InvalidOperationException("GESTPRO_ADMIN_PASSWORD and GESTPRO_VENDEDOR_PASSWORD must be configured before seeding users.");

            try
            {
                var admin = new User
                {
                    Username = "admin",
                    Email = "admin@gestpro.com",
                    FullName = "Administrador Geral",
                    Role = "Admin",
                    EmailConfirmado = true,
                    PasswordHash = BCrypt.Net.BCrypt.HashPassword(adminPassword),
                    CreatedAt = DateTime.UtcNow
                };

                var vendedor = new User
                {
                    Username = "vendedor",
                    Email = "vendedor@gestpro.com",
                    FullName = "Vendedor Operador",
                    Role = "Vendedor",
                    EmailConfirmado = true,
                    PasswordHash = BCrypt.Net.BCrypt.HashPassword(vendedorPassword),
                    CreatedAt = DateTime.UtcNow
                };

                context.Users.AddRange(admin, vendedor);
                context.SaveChanges();

                // Clientes/pedidos/financas de demonstracao entram so quando pedido
                // explicitamente: em Producao a base comeca vazia de proposito.
                if (!includeDemoData) return;

                SeedDemoDataAsync(context, admin.Id, vendedor.Id).GetAwaiter().GetResult();
            }
            catch (DbUpdateException ex) when (DbErrors.IsDuplicateKeyViolation(ex))
            {
                // Outro pod venceu a corrida de startup e ja semeou os dados. Nao e
                // erro: o banco esta pronto e este processo pode seguir normalmente.
                logger?.LogInformation(ex,
                    "Dados iniciais ja foram semeados por outro processo (corrida de startup); seguindo sem semear.");
            }
        }

        /// <summary>
        /// Insere clientes, pedidos, pagamentos e lançamentos financeiros de
        /// demonstração de forma idempotente (não faz nada se já existirem clientes).
        /// </summary>
        public static Task SeedDemoDataAsync(AppDbContext context, int ownerUserId) =>
            SeedDemoDataAsync(context, ownerUserId, secondaryUserId: null);

        private static async Task SeedDemoDataAsync(AppDbContext context, int ownerUserId, int? secondaryUserId)
        {
            if (await context.Customers.AnyAsync()) return;

            var sellerId = secondaryUserId ?? ownerUserId;

            // Seed sample customers
            var c1 = new Customer
            {
                Name = "Empresa ABC Ltda",
                Email = "contato@abc.com",
                Phone = "(11) 98765-4321",
                CpfCnpj = "12.345.678/0001-95",
                Address = "Av. Paulista, 1000 - São Paulo/SP",
                Notes = "Cliente VIP com pagamento preferencial via Pix.",
                CreatedAt = DateTime.UtcNow.AddDays(-30)
            };

            var c2 = new Customer
            {
                Name = "João Silva Santos",
                Email = "joao.silva@gmail.com",
                Phone = "(21) 99887-1122",
                CpfCnpj = "123.456.789-09",
                Address = "Rua Copacabana, 45 - Rio de Janeiro/RJ",
                Notes = "Solicita envio de nota fiscal por e-mail.",
                CreatedAt = DateTime.UtcNow.AddDays(-20)
            };

            var c3 = new Customer
            {
                Name = "Maria Oliveira - Soluções Tech",
                Email = "maria@solucoestech.com.br",
                Phone = "(31) 97654-3210",
                CpfCnpj = "98.765.432/0001-98",
                Address = "Rua da Bahia, 500 - Belo Horizonte/MG",
                Notes = "Prazo de pagamento 15 dias.",
                CreatedAt = DateTime.UtcNow.AddDays(-10)
            };

            context.Customers.AddRange(c1, c2, c3);
            await context.SaveChangesAsync();

            // Seed sample orders
            var o1 = new Order
            {
                OrderNumber = "PED-0001",
                CustomerId = c1.Id,
                UserId = ownerUserId,
                OrderDate = DateTime.UtcNow.AddDays(-15),
                Status = OrderStatus.Entregue,
                TotalAmount = 1500.00m,
                AmountPaid = 1500.00m,
                Observations = "Pedido entregue com sucesso e pago integralmente."
            };
            o1.Items.Add(new OrderItem { Description = "Desenvolvimento Web Customizado", Quantity = 1, UnitPrice = 1500.00m });
            o1.Payments.Add(new Payment { Amount = 1500.00m, Date = DateTime.UtcNow.AddDays(-15), PaymentMethod = "Pix", Notes = "Pagamento à vista" });

            var o2 = new Order
            {
                OrderNumber = "PED-0002",
                CustomerId = c2.Id,
                UserId = sellerId,
                OrderDate = DateTime.UtcNow.AddDays(-5),
                Status = OrderStatus.EmProducao,
                TotalAmount = 2400.00m,
                AmountPaid = 1000.00m,
                Observations = "Entrada de R$ 1.000,00 efetuada. Restante na entrega."
            };
            o2.Items.Add(new OrderItem { Description = "Consultoria em TI (horas)", Quantity = 10, UnitPrice = 150.00m });
            o2.Items.Add(new OrderItem { Description = "Suporte Técnico", Quantity = 1, UnitPrice = 900.00m });
            o2.Payments.Add(new Payment { Amount = 1000.00m, Date = DateTime.UtcNow.AddDays(-5), PaymentMethod = "Cartão de Crédito", Notes = "Entrada 1/2" });

            var o3 = new Order
            {
                OrderNumber = "PED-0003",
                CustomerId = c3.Id,
                UserId = ownerUserId,
                OrderDate = DateTime.UtcNow.AddDays(-2),
                Status = OrderStatus.Pendente,
                TotalAmount = 850.00m,
                AmountPaid = 0.00m,
                Observations = "Aguardando aprovação de orçamento."
            };
            o3.Items.Add(new OrderItem { Description = "Manutenção Preventiva de Servidores", Quantity = 1, UnitPrice = 850.00m });

            context.Orders.AddRange(o1, o2, o3);
            await context.SaveChangesAsync();

            // Financial Transactions
            context.FinancialTransactions.AddRange(
                new FinancialTransaction
                {
                    Description = "Recebimento PED-0001 - Empresa ABC Ltda",
                    Type = "Entrada",
                    Category = "Vendas",
                    Amount = 1500.00m,
                    Date = DateTime.UtcNow.AddDays(-15),
                    OrderId = o1.Id,
                    CustomerId = c1.Id
                },
                new FinancialTransaction
                {
                    Description = "Entrada PED-0002 - João Silva Santos",
                    Type = "Entrada",
                    Category = "Vendas",
                    Amount = 1000.00m,
                    Date = DateTime.UtcNow.AddDays(-5),
                    OrderId = o2.Id,
                    CustomerId = c2.Id
                },
                new FinancialTransaction
                {
                    Description = "Pagamento de Hospedagem de Servidores",
                    Type = "Saída",
                    Category = "Suprimentos",
                    Amount = 350.00m,
                    Date = DateTime.UtcNow.AddDays(-10),
                    Notes = "Despesa fixa mensal"
                },
                new FinancialTransaction
                {
                    Description = "Licenças de Software",
                    Type = "Saída",
                    Category = "Outros",
                    Amount = 200.00m,
                    Date = DateTime.UtcNow.AddDays(-3),
                    Notes = "Assinatura mensal de ferramentas"
                }
            );
            await context.SaveChangesAsync();
        }

        private static void MigrateWithRetry(AppDbContext context, ILogger? logger = null)
        {
            const int maxAttempts = 5;

            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    if (context.Database.IsSqlite())
                    {
                        UpgradeLegacyDatabase(context);
                    }

                    context.Database.Migrate();

                    if (context.Database.IsSqlite())
                    {
                        EnableSqliteWal(context);
                    }

                    return;
                }
                catch (Exception ex) when (attempt < maxAttempts)
                {
                    // Varios pods sobem ao mesmo tempo e disputam a tabela de migracoes:
                    // o perdedor recebe "already exists"/timeout. Nova tentativa enxerga
                    // o historico ja completo e conclui sem reexecutar nada.
                    logger?.LogWarning(ex,
                        "Falha ao aplicar migracoes (tentativa {Attempt}/{MaxAttempts}). Nova tentativa em {Delay}s.",
                        attempt, maxAttempts, Math.Pow(2, attempt - 1));

                    Thread.Sleep(TimeSpan.FromSeconds(Math.Pow(2, attempt - 1)));
                }
            }
        }

        private static void UpgradeLegacyDatabase(AppDbContext context)
        {
            var connection = context.Database.GetDbConnection();
            if (connection.State != ConnectionState.Open)
            {
                connection.Open();
            }
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='Users'";
            if (Convert.ToInt32(command.ExecuteScalar()) == 0) return;

            command.CommandText = "PRAGMA table_info(Users)";
            var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var reader = command.ExecuteReader())
                while (reader.Read()) columns.Add(reader.GetString(1));
            foreach (var column in new[] { "AccessFailedCount", "LockoutEnd", "LockoutEnabled", "EmailConfirmado" })
            {
                if (columns.Contains(column)) continue;
                command.CommandText = column switch
                {
                    "AccessFailedCount" => "ALTER TABLE Users ADD COLUMN AccessFailedCount INTEGER NOT NULL DEFAULT 0",
                    "LockoutEnd" => "ALTER TABLE Users ADD COLUMN LockoutEnd TEXT NULL",
                    "LockoutEnabled" => "ALTER TABLE Users ADD COLUMN LockoutEnabled INTEGER NOT NULL DEFAULT 1",
                    _ => "ALTER TABLE Users ADD COLUMN EmailConfirmado INTEGER NOT NULL DEFAULT 1"
                };
                command.ExecuteNonQuery();
            }

            // Nota: antes havia aqui uma insercao manual em __EFMigrationsHistory para a
            // migracao "20260922055304_AdicionaLockout". Esse ID nao existe em
            // Data/Migrations, entao o registro era apenas um dado falso no historico e
            // nao influenciava Database.Migrate(). Removido; acima aplicamos apenas o
            // ALTER TABLE real que a base legada precisa.
        }

        private static void EnableSqliteWal(AppDbContext context)
        {
            var connection = context.Database.GetDbConnection();
            var shouldClose = connection.State != ConnectionState.Open;
            if (shouldClose)
            {
                connection.Open();
            }

            try
            {
                using var command = connection.CreateCommand();
                // Em :memory:, SQLite retorna "memory" sem erro e segue funcionando.
                command.CommandText = "PRAGMA journal_mode = WAL;";
                command.ExecuteScalar();
            }
            finally
            {
                if (shouldClose)
                {
                    connection.Close();
                }
            }
        }
    }
}
