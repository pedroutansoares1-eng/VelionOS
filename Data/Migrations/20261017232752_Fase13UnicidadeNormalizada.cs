using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GestPro.Data.Migrations
{
    /// <summary>
    /// Unicidade caso-insensível de usuário/e-mail e de documento/e-mail de
    /// cliente, garantida pelo banco.
    /// </summary>
    /// <remarks>
    /// Antes a unicidade era só uma checagem em código (<c>AnyAsync</c> seguido de
    /// <c>INSERT</c>): duas requisições simultâneas passavam pela checagem e
    /// gravavam duplicado, e a comparação com <c>ToLower()</c> anulava o índice.
    /// Os índices únicos antigos (em <c>Users.Email</c>/<c>Username</c>) eram
    /// sensíveis a maiúsculas — aceitavam "Admin@x.com" e "admin@x.com" como
    /// contas distintas.
    ///
    /// Como os dados existentes podem conter duplicados criados justamente por
    /// essa corrida, a migração normaliza, resolve os duplicados e só então cria
    /// os índices:
    /// <list type="bullet">
    /// <item>Usuários: mantém a conta de menor Id e renomeia as demais para
    /// <c>*_dup{Id}</c> (e-mail: <c>local_dup{Id}@dominio</c>). As outras contas
    /// continuam existindo e utilizáveis.</item>
    /// <item>Clientes: o cadastro e o histórico são preservados; o documento ou
    /// e-mail repetido do registro mais novo é limpo (fica nulo) para o operador
    /// recadastrar o valor correto. Nada referencia esses dois campos.</item>
    /// </list>
    /// </remarks>
    public partial class Fase13UnicidadeNormalizada : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "EmailNormalized",
                table: "Users",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "UsernameNormalized",
                table: "Users",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "CpfCnpjNormalized",
                table: "Customers",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EmailNormalized",
                table: "Customers",
                type: "text",
                nullable: true);

            BackfillNormalizedColumns(migrationBuilder);
            ResolveDuplicates(migrationBuilder);

            migrationBuilder.DropIndex(
                name: "IX_Users_Email",
                table: "Users");

            migrationBuilder.DropIndex(
                name: "IX_Users_Username",
                table: "Users");

            migrationBuilder.DropIndex(
                name: "IX_Customers_CpfCnpj",
                table: "Customers");

            migrationBuilder.CreateIndex(
                name: "IX_Users_EmailNormalized",
                table: "Users",
                column: "EmailNormalized",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Users_UsernameNormalized",
                table: "Users",
                column: "UsernameNormalized",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Customers_CpfCnpjNormalized",
                table: "Customers",
                column: "CpfCnpjNormalized",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Customers_EmailNormalized",
                table: "Customers",
                column: "EmailNormalized",
                unique: true);
        }

        private static bool IsPostgres(MigrationBuilder migrationBuilder)
            => migrationBuilder.ActiveProvider?.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) == true;

        /// <summary>
        /// Preenche as colunas novas a partir do valor exibido, com a mesma regra
        /// de <c>Data/Normalization</c>. Documentos legados podem ter máscara (o
        /// cadastro só passou a gravar dígitos na Fase 9).
        /// </summary>
        /// <remarks>
        /// O SQL é o mesmo nos dois provedores de propósito: a suíte roda em
        /// SQLite e a produção em PostgreSQL, então qualquer ramo exclusivo de um
        /// deles é código que só seria exercitado em produção. As funções usadas
        /// (trim, lower, replace, substr, length, cast, nullif) existem nos dois.
        /// </remarks>
        private static void BackfillNormalizedColumns(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                UPDATE "Users"
                SET "UsernameNormalized" = lower(trim("Username")),
                    "EmailNormalized" = lower(trim("Email"));
                """);

            migrationBuilder.Sql(
                """
                UPDATE "Customers"
                SET "EmailNormalized" = NULLIF(lower(trim("Email")), '')
                WHERE "Email" IS NOT NULL;
                """);

            // Máscara de CPF/CNPJ usa apenas . / - e espaço.
            migrationBuilder.Sql(
                """
                UPDATE "Customers"
                SET "CpfCnpjNormalized" = NULLIF(
                    replace(replace(replace(replace("CpfCnpj", '.', ''), '/', ''), '-', ''), ' ', ''), '')
                WHERE "CpfCnpj" IS NOT NULL;
                """);
        }

        /// <summary>
        /// Resolve os duplicados que a checagem em código deixou passar, antes de
        /// criar os índices únicos. Sem isso a migração falharia em produção e o
        /// container entraria em crash-loop.
        /// </summary>
        private static void ResolveDuplicates(MigrationBuilder migrationBuilder)
        {
            if (IsPostgres(migrationBuilder))
            {
                // Deixa rastro no log: o operador precisa saber que existiam
                // contas/registros duplicados na base e o que foi feito com eles.
                migrationBuilder.Sql(
                    """
                    DO $$
                    DECLARE emails int; usernames int; documentos int; emails_cliente int;
                    BEGIN
                        SELECT count(*) INTO emails FROM (SELECT 1 FROM "Users" GROUP BY "EmailNormalized" HAVING count(*) > 1) d;
                        SELECT count(*) INTO usernames FROM (SELECT 1 FROM "Users" GROUP BY "UsernameNormalized" HAVING count(*) > 1) d;
                        SELECT count(*) INTO documentos FROM (SELECT 1 FROM "Customers" WHERE "CpfCnpjNormalized" IS NOT NULL GROUP BY "CpfCnpjNormalized" HAVING count(*) > 1) d;
                        SELECT count(*) INTO emails_cliente FROM (SELECT 1 FROM "Customers" WHERE "EmailNormalized" IS NOT NULL GROUP BY "EmailNormalized" HAVING count(*) > 1) d;
                        IF emails > 0 OR usernames > 0 OR documentos > 0 OR emails_cliente > 0 THEN
                            RAISE NOTICE 'Fase 13: duplicados encontrados (e-mail usuario=%, usuario=%, documento cliente=%, e-mail cliente=%). Contas de usuario foram renomeadas para *_dup{Id}; documento/e-mail de cliente repetido foi limpo no registro mais novo.',
                                emails, usernames, documentos, emails_cliente;
                        END IF;
                    END $$;
                    """);
            }

            // Usuários: mantém o menor Id e renomeia o e-mail das demais contas
            // para local_dup{Id}@dominio. O replace insere o sufixo antes do '@'
            // (todo e-mail válido tem exatamente um).
            migrationBuilder.Sql(
                """
                CREATE TEMPORARY TABLE "_fase13_keep_users" AS
                    SELECT MIN("Id") AS "Id" FROM "Users" GROUP BY "EmailNormalized";
                """);

            migrationBuilder.Sql(
                """
                UPDATE "Users"
                SET "Email" = replace("EmailNormalized", '@', '_dup' || CAST("Id" AS TEXT) || '@'),
                    "EmailNormalized" = replace("EmailNormalized", '@', '_dup' || CAST("Id" AS TEXT) || '@')
                WHERE "Id" NOT IN (SELECT "Id" FROM "_fase13_keep_users");
                """);

            migrationBuilder.Sql("""DROP TABLE "_fase13_keep_users";""");

            // Usuários: mesmo tratamento para o nome de usuário. O sufixo usa "_"
            // porque o validador exige letra inicial e só aceita letras, números,
            // ponto e underline; a base é truncada para caber nos 20 caracteres.
            migrationBuilder.Sql(
                """
                CREATE TEMPORARY TABLE "_fase13_keep_usernames" AS
                    SELECT MIN("Id") AS "Id" FROM "Users" GROUP BY "UsernameNormalized";
                """);

            migrationBuilder.Sql(
                """
                UPDATE "Users"
                SET "Username" = substr("UsernameNormalized", 1, 16 - length(CAST("Id" AS TEXT))) || '_dup' || CAST("Id" AS TEXT),
                    "UsernameNormalized" = substr("UsernameNormalized", 1, 16 - length(CAST("Id" AS TEXT))) || '_dup' || CAST("Id" AS TEXT)
                WHERE "Id" NOT IN (SELECT "Id" FROM "_fase13_keep_usernames");
                """);

            migrationBuilder.Sql("""DROP TABLE "_fase13_keep_usernames";""");

            // Clientes: limpa o documento repetido do registro mais novo. O
            // cadastro e o histórico continuam intactos — nada referencia
            // CpfCnpj/Email do cliente — e o operador recadastra o valor correto.
            migrationBuilder.Sql(
                """
                CREATE TEMPORARY TABLE "_fase13_keep_cpf" AS
                    SELECT MIN("Id") AS "Id" FROM "Customers"
                    WHERE "CpfCnpjNormalized" IS NOT NULL
                    GROUP BY "CpfCnpjNormalized";
                """);

            migrationBuilder.Sql(
                """
                UPDATE "Customers"
                SET "CpfCnpj" = NULL, "CpfCnpjNormalized" = NULL
                WHERE "CpfCnpjNormalized" IS NOT NULL
                  AND "Id" NOT IN (SELECT "Id" FROM "_fase13_keep_cpf");
                """);

            migrationBuilder.Sql("""DROP TABLE "_fase13_keep_cpf";""");

            migrationBuilder.Sql(
                """
                CREATE TEMPORARY TABLE "_fase13_keep_customer_emails" AS
                    SELECT MIN("Id") AS "Id" FROM "Customers"
                    WHERE "EmailNormalized" IS NOT NULL
                    GROUP BY "EmailNormalized";
                """);

            migrationBuilder.Sql(
                """
                UPDATE "Customers"
                SET "Email" = NULL, "EmailNormalized" = NULL
                WHERE "EmailNormalized" IS NOT NULL
                  AND "Id" NOT IN (SELECT "Id" FROM "_fase13_keep_customer_emails");
                """);

            migrationBuilder.Sql("""DROP TABLE "_fase13_keep_customer_emails";""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Users_EmailNormalized",
                table: "Users");

            migrationBuilder.DropIndex(
                name: "IX_Users_UsernameNormalized",
                table: "Users");

            migrationBuilder.DropIndex(
                name: "IX_Customers_CpfCnpjNormalized",
                table: "Customers");

            migrationBuilder.DropIndex(
                name: "IX_Customers_EmailNormalized",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "EmailNormalized",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "UsernameNormalized",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "CpfCnpjNormalized",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "EmailNormalized",
                table: "Customers");

            migrationBuilder.CreateIndex(
                name: "IX_Users_Email",
                table: "Users",
                column: "Email",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Users_Username",
                table: "Users",
                column: "Username",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Customers_CpfCnpj",
                table: "Customers",
                column: "CpfCnpj");
        }
    }
}
