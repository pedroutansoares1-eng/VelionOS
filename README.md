# VélionOS

ERP open-source **local-first** em ASP.NET Core MVC para gestão comercial, controle financeiro e emissão de DANFE simplificado em PDF — pensado para rodar direto no seu computador (SQLite em modo WAL com onboarding em `/Setup`, sem Docker e sem variáveis obrigatórias) ou, opcionalmente, como servidor self-hosted com **Docker Compose + PostgreSQL 17**.

> **Open Source — Licença MIT.** Consulte [LICENSE](LICENSE), [CONTRIBUTING.md](CONTRIBUTING.md), [CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md) e [SECURITY.md](SECURITY.md).

---

## Sumário

- [Visão Geral e Capturas de Tela](#visão-geral-e-capturas-de-tela)
- [Funcionalidades](#funcionalidades)
- [Como Rodar Localmente](#como-rodar-localmente)
- [Self-Hosted Opcional (Docker Compose + PostgreSQL 17)](#self-hosted-opcional-docker-compose--postgresql-17)
- [Stack e Arquitetura Atual](#stack-e-arquitetura-atual)
- [Testes e Cobertura](#testes-e-cobertura)
- [Segurança e Limitações Conhecidas](#segurança-e-limitações-conhecidas)
- [Contribuição, Segurança e Licença](#contribuição-segurança-e-licença)

---

## Visão Geral e Capturas de Tela

| Onboarding inicial (`/Setup`) | Painel operacional (`Dashboard`) |
|---|---|
| ![Setup inicial](docs/screenshots/setup.png) | ![Painel](docs/screenshots/painel.png) |

| Pedidos (`Orders`) | Financeiro (`Financial`) |
|---|---|
| ![Pedidos](docs/screenshots/pedidos.png) | ![Financeiro](docs/screenshots/financeiro.png) |

| Clientes (`Customers`) | Notas Fiscais (`NotasFiscais`) |
|---|---|
| ![Clientes](docs/screenshots/clientes.png) | ![Notas Fiscais](docs/screenshots/notas-fiscais.png) |

| Login (`Account/Login`) |
|---|
| ![Login](docs/screenshots/login.png) |

---

## Funcionalidades

- **Clientes (`Customers`)**: cadastro PF/PJ com validação real de CPF/CNPJ (`ValidadorDocumento`), consulta opcional na ReceitaWS com cache em memória de 24 h (`ReceitaService`), histórico de pedidos e saldo devedor consolidado.
- **Pedidos (`Orders`)**: numeração sequencial `PED-0001+` com retry sob concorrência, múltiplos itens por pedido com recálculo de total no servidor e teto de valor (`ValidationRules`), catálogo único de seis status (`OrderStatus`), pagamentos parciais e isolamento automático por vendedor.
- **Financeiro (`Financial`)**: lançamentos de entrada e saída com whitelist de tipos e categorias, baixa atômica de pagamento (`AddPayment` com normalização canônica de método), fluxo de caixa e carteira de devedores (`/Financial/Debtors` via `DebtorQueries`).
- **Notas Fiscais (`NotasFiscais`)**: emissão interna para pedidos concluídos (numeração e série com retry sob concorrência em `NotaFiscalEmissorService`), cancelamento por `Admin` com justificativa e geração de **DANFE simplificado em PDF** via QuestPDF.
- **Relatórios (`Reports`)**: exportação de pedidos e lançamentos financeiros em Excel (`ClosedXML` `.xlsx`) e geração de relatórios de pedidos, devedores e DANFE em PDF (`QuestPDF` `.pdf`).
- **Busca Global (`Search`)**: pesquisa unificada em `/Search` por pedidos e clientes respeitando o isolamento de vendedor.
- **Usuários & Autenticação (`Setup` / `Account` / `Users`)**: papéis `Admin` e `Vendedor`, onboarding inicial `/Setup` no modo local (criação do primeiro administrador com carga opcional de dados de demonstração), login direto sem 2FA (`AccountController.Login` + `SignInService`) com **BCrypt**, lockout e validação contínua de `SecurityStamp`, além de cadastro configurável (`ConfirmacaoEmail`, `AprovacaoAdmin`, `Aberto`), redefinição de senha por link e troca de senha.

---

## Como Rodar Localmente

No modo **Local-First**, o VélionOS inicia sem Docker, sem `.env` e sem configuração prévia de SMTP ou certificados.

### Opção 1: Pelo código-fonte

Pré-requisitos: **[.NET 10 SDK](https://dotnet.microsoft.com/download)** (`net10.0`) e **[Node.js / npm](https://nodejs.org/)** (apenas se precisar recompilar o Tailwind CSS).

```bash
git clone https://github.com/pedroutansoares1-eng/VelionOS.git
cd VelionOS
dotnet run -- --local
```

Ao subir em modo local:

1. O servidor escuta em `http://127.0.0.1:5255` (ou escolhe automaticamente uma porta livre caso a `5255` esteja ocupada) e **abre o navegador padrão** via `LocalBrowserLauncher` (exceto em ambientes headless ou com `--no-browser`).
2. O banco **SQLite** em modo `WAL` (`SqlitePragmaConnectionInterceptor` aplicando `busy_timeout = 15000` e `synchronous = NORMAL` em cada conexão aberta) é criado e migrado em `LocalApplicationData/VelionOS/velion.db` (ou na pasta informada em `VELION_DATA_DIR`).
3. Na primeira execução (sem usuários cadastrados), o acesso redireciona direto para **`/Setup`**, onde você cria a conta de `Admin` e decide se deseja carregar a base de demonstração.

### Opção 2: Executável standalone (single-file)

Você pode gerar binários autocontidos com `-p:VelionLocalDefault=true`, `PublishSingleFile=true` e `IncludeNativeLibrariesForSelfExtract=true` (o script compila o Tailwind CSS via `npm run build` antes de publicar):

```bash
./scripts/publish-local.sh              # gera linux-x64, win-x64 e osx-arm64 em artifacts/local/
./scripts/publish-local.sh linux-x64    # ou escolha um RID: linux-x64 | win-x64 | osx-arm64
```

Como `VelionLocalDefault=true` é embutido no assembly, o binário gerado já inicia em modo Local-First sem precisar passar `--local`.

### Flags e variáveis do modo local

| Flag / Variável | Comportamento |
|---|---|
| `--local` | Ativa explicitamente o modo Local-First (também aceito via `App__Modo=Local` ou `VELION_LOCAL=1`/`true`). |
| `--server` | Força o modo Web/Server padrão, mesmo em executáveis compilados com `VelionLocalDefault=true` (ou `App__Modo=Web`). |
| `--no-browser` | Impede a abertura automática do navegador ao iniciar em modo local. |
| `--port <N>` | Define a porta HTTP local (`http://127.0.0.1:<N>`), também aceito como `--port=<N>`. |
| `VELION_DATA_DIR` | Sobrescreve o diretório onde `velion.db` é salvo (padrão: `LocalApplicationData/VelionOS`). |

---

## Self-Hosted Opcional (Docker Compose + PostgreSQL 17)

Para operar em rede/servidor próprio com múltiplos usuários e banco **PostgreSQL 17**, utilize `docker-compose.yml` e `.env.example`:

```bash
cp .env.example .env
# Preencha no .env: POSTGRES_PASSWORD, GESTPRO_ADMIN_PASSWORD,
# GESTPRO_VENDEDOR_PASSWORD e GESTPRO_DATAPROTECTION_CERT_BASE64
docker compose up --build -d
curl -fsS http://localhost:8080/health
```

- O container `db` executa `postgres:17-alpine` com volume persistente (`db`); `docker compose down` preserva os dados e `down -v` apaga o volume.
- O container `app` aplica as migrations automaticamente no boot (`DbInitializer.Initialize`) e cria os usuários iniciais (`admin` e `vendedor`).
- Principais variáveis suportadas (veja `.env.example` para detalhes):
  - **Obrigatórias em produção (modo servidor):** `ConnectionStrings__Default` ou `DATABASE_URL` (suporta URI `postgresql://...` normalizada por `ConexaoPostgres`), `GESTPRO_DATAPROTECTION_CERT_BASE64` (`.pfx` para cifrar chaves de sessão em repouso) e `GESTPRO_ADMIN_PASSWORD` / `GESTPRO_VENDEDOR_PASSWORD` no primeiro start.
  - **E-mail e cadastro:** `App__PublicUrl` (fail-closed contra host header injection em links de confirmação/reset), `Cadastro__Modo` (`confirmacaoemail`, `aprovacaoadmin` ou `aberto`), `Email__Provider` (`brevo` via API HTTP ou `smtp` via STARTTLS 587) e credenciais `Brevo__*` / `Smtp__*`.
  - **Operação:** `GESTPRO_SEED_DEMO=true` (dados fictícios para avaliação), `GESTPRO_SESSION_HOURS` (1–720, padrão 8) e `Trust__ProxyHeaders=true` (apenas atrás de proxy confiável sem IP fixo).

---

## Stack e Arquitetura Atual

- **Runtime & Web:** .NET 10 (`net10.0`), ASP.NET Core MVC (Razor, sem SPA)
- **Persistência:** EF Core 10 com **SQLite** (WAL + `SqlitePragmaConnectionInterceptor` no modo local e desenvolvimento/testes) e **PostgreSQL 17** (`Npgsql.EntityFrameworkCore.PostgreSQL` para self-hosting)
- **Frontend & Assets Locais:** Tailwind CSS v4 (`src/tw.css` -> `wwwroot/css/tw.css` via `npm run build`), Bootstrap 5, Chart.js, Font Awesome, IMask e fontes auto-hospedadas em `wwwroot/fonts/` (sem CDN)
- **Bibliotecas:** `BCrypt.Net-Next`, `ClosedXML` (`.xlsx`), `QuestPDF` (`.pdf`), `DnsClient` (validação de domínio de e-mail)

```text
Controllers/    12 controllers MVC (Account, CspReport, Customers, Dashboard, Financial,
                Home, NotasFiscais, Orders, Reports, Search, Setup, Users)
Models/         Entidades e modelos de domínio (Customer, Order, OrderItem, OrderStatus,
                Payment, FinancialTransaction, NotaFiscal, User, EmailConfirmationToken,
                ErrorViewModel, StatusCodeViewModel)
ViewModels/     Contratos das telas e DataAnnotations (inclui SetupViewModel)
Validation/     Regras compartilhadas (ValidationRules)
Formatting/     Leitura/formatação monetária independente de locale (Moeda)
ModelBinding/   MoedaModelBinder
Extensions/     ClaimsPrincipalExtensions
Services/       AppModeOptions, LocalBrowserLauncher, SignInService, ReceitaService,
                NotaFiscalEmissorService, DebtorQueries, Dominio (Roles/Statuses),
                PoliticaDeCadastro, EmailSender/BrevoEmailSender, DatabaseHealthCheck,
                SecurityStampCache, SessaoConfig, ValidadorDocumento/ValidadorEmail
Data/           AppDbContext, AppDbContextFactory (Npgsql), DbInitializer,
                SqlitePragmaConnectionInterceptor, ConexaoPostgres, DbErrors,
                Normalization e Migrations/ (inclui 20261203032020_DropContactLeads)
Views/          Razor Views (Setup/, Account/, Customers/, Dashboard/, Financial/,
                Home/, NotasFiscais/, Orders/, Search/, Users/, Shared/)
src/            Entrada Tailwind CSS v4 (tw.css)
wwwroot/        css/ (tw.css, fonts.css, site.css), fonts/, js/, lib/,
                logo-velion.svg, favicon.ico, favicon.svg, robots.txt
GestPro.Tests/  433 testes automatizados (unitários, integração HTTP+DB e smoke SQLite)
scripts/        publish-local.sh, coverage_gate.py, gerar_favicon.py
.github/        workflows/ci.yml, ISSUE_TEMPLATE/, PULL_REQUEST_TEMPLATE.md
```

---

## Testes e Cobertura

```bash
# Opcional — ao alterar classes utilitárias ou src/tw.css
npm install && npm run build

# Build e execução dos 433 testes
dotnet build
dotnet test GestPro.Tests/GestPro.Tests.csproj

# Coleta de cobertura e verificação do piso (84.0% de linhas)
dotnet test GestPro.Tests/GestPro.Tests.csproj \
  --no-restore --verbosity normal \
  --collect:"XPlat Code Coverage" --settings coverlet.runsettings
python3 scripts/coverage_gate.py

# Verificação de drift de migrations EF Core (contra AppDbContextFactory / Npgsql)
dotnet tool restore
dotnet ef migrations has-pending-model-changes --project .
```

- A suíte em `GestPro.Tests` soma **433 testes** (integração HTTP + banco com `GestProWebAppFactory`, `LocalModeSetupTests`, testes unitários de regras/segurança e smoke de migrations SQLite).
- O gate `scripts/coverage_gate.py` aplica ratchet no piso mínimo de cobertura de linhas (**84.0%**).
- O workflow de CI (`.github/workflows/ci.yml`) executa restore, build, testes com Coverlet, `coverage_gate.py`, auditoria `dotnet list package --vulnerable --include-transitive` e `dotnet ef migrations has-pending-model-changes --project .`.

---

## Segurança e Limitações Conhecidas

- **Proteções ativas:** senhas com **BCrypt** (e hash dummy contra enumeração por timing), tokens de confirmação/redefinição armazenados apenas como hash de uso único, antiforgery global (`AutoValidateAntiforgeryTokenAttribute`), rate limiting por IP e por `(IP, usuário)`, CSP restritiva com nonce por requisição e endpoint de relatório (`/CspReport`), validação contínua de `SecurityStamp` e falha fechada em links de e-mail (`App__PublicUrl`).
- **Single-tenant:** cada instância atende uma única empresa (não há isolamento multi-tenant por `TenantId`).
- **Nota fiscal interna:** gera numeração, série e DANFE simplificado em PDF, sem transmissão para SEFAZ nem assinatura digital A1/A3.
- **SQLite vs PostgreSQL:** SQLite em modo `WAL` (`busy_timeout = 15000`) atende operação local e instância única; múltiplas réplicas simultâneas exigem PostgreSQL.

---

## Contribuição, Segurança e Licença

- **Como contribuir:** [CONTRIBUTING.md](CONTRIBUTING.md)
- **Código de conduta:** [CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md)
- **Política de segurança e reporte de vulnerabilidades:** [SECURITY.md](SECURITY.md) (não abra issue pública para vulnerabilidades)
- **Licença:** distribuído sob a **Licença MIT** — veja [LICENSE](LICENSE).
