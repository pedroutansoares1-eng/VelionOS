# VélionOS

Sistema de gestão comercial, financeira e fiscal em ASP.NET Core MVC: site
público, portal do cliente, clientes, pedidos, financeiro, notas fiscais e
relatórios em uma instância só — com controle de acesso por papel, trilha de
auditoria de valores e foco em operação real.

> **Licença proprietária.** Todos os direitos reservados — ver [LICENSE](LICENSE).
> O acesso ao repositório não concede direito de uso, cópia ou distribuição.

## Sumário

- [O que o sistema faz](#o-que-o-sistema-faz)
- [Capturas](#capturas)
- [Stack](#stack)
- [Rodar localmente](#rodar-localmente)
- [Rodar com Docker Compose](#rodar-com-docker-compose)
- [Configuração](#configuração)
- [Testes e cobertura](#testes-e-cobertura)
- [Arquitetura](#arquitetura)
- [Segurança](#segurança)
- [Limitações conhecidas](#limitações-conhecidas)
- [Deploy](#deploy)
- [Contato](#contato)

## O que o sistema faz

| Módulo | O que resolve |
|---|---|
| **Site público (`Home`)** | Páginas institucionais (`/`, `/servicos`, `/sobre`, `/casos`, `/contato`, `/privacidade`, `/termos`) apresentando os módulos do VélionOS e captura sanitizada de leads (`ContactLeads`) com retenção automática de 24 meses (`ContactLeadRetentionService`). |
| **Portal do cliente (`Portal`)** | Área autenticada (`/portal`, `/portal/projetos`, `/portal/documentos`, `/portal/consultoria`, `/portal/dossie`) protegida pela policy `PortalCliente` (`Admin` e `Cliente`). |
| **Painel (`Dashboard`)** | Indicadores do período (faturamento, pedidos abertos, recebido, a receber), gráficos de status e de fluxo de caixa, pedidos recentes e alertas de cobrança. |
| **Clientes (`Customers`)** | Cadastro PF/PJ com validação real de CPF/CNPJ, consulta opcional na ReceitaWS com cache em memória de 24 h (`ReceitaService`), histórico de pedidos e saldo devedor. |
| **Pedidos (`Orders`)** | Numeração sequencial `PED-0001+` com retry sob concorrência, múltiplos itens com recálculo de total no servidor e teto de valor, seis status (`OrderStatus`), pagamentos parciais e isolamento por vendedor. |
| **Financeiro (`Financial`)** | Lançamentos de entrada/saída com whitelist de tipos e categorias, baixa atômica de pagamento (`AddPayment` com normalização canônica de método), fluxo de caixa e lista de devedores (`/Financial/Debtors`). |
| **Notas fiscais (`NotasFiscais`)** | Emissão para pedido concluído (numeração e série com retry sob concorrência), cancelamento por `Admin` com justificativa e DANFE em PDF via QuestPDF. |
| **Relatórios (`Reports`)** | Exportação de pedidos e financeiro em Excel (`ClosedXML` `.xlsx`); pedidos, devedores e DANFE em PDF (`QuestPDF` `.pdf`). |
| **Busca (`Search`)** | Busca global (`/Search`) por pedidos e clientes respeitando o isolamento de vendedor. |
| **Usuários e Conta (`Users` / `Account`)** | Papéis `Admin`, `Vendedor` e `Cliente`, login direto por usuário ou e-mail (`AccountController.Login` + `SignInService`) com BCrypt, lockout e validação contínua de `SecurityStamp`, além de cadastro configurável (`ConfirmacaoEmail`, `AprovacaoAdmin`, `Aberto`), redefinição por link e troca de senha. |

## Capturas

| Painel | Pedidos |
|---|---|
| ![Painel](docs/screenshots/painel.png) | ![Pedidos](docs/screenshots/pedidos.png) |

| Clientes | Financeiro |
|---|---|
| ![Clientes](docs/screenshots/clientes.png) | ![Financeiro](docs/screenshots/financeiro.png) |

| Login | Página inicial |
|---|---|
| ![Login](docs/screenshots/login.png) | ![Página inicial](docs/screenshots/home.png) |

## Stack

- **.NET 10 / ASP.NET Core MVC** (Razor, sem SPA)
- **EF Core 10** com **PostgreSQL 17** (`Npgsql.EntityFrameworkCore.PostgreSQL`, padrão em produção e Docker Compose) e **SQLite** (padrão em desenvolvimento e testes, configurado com `PRAGMA journal_mode = WAL` no startup e `SqlitePragmaConnectionInterceptor` aplicando `busy_timeout = 15000` e `synchronous = NORMAL` em toda conexão aberta)
- **Tailwind CSS v4** (`src/tw.css` compilado para `wwwroot/css/tw.css` via `npm run build`) no site público, com fontes auto-hospedadas (`wwwroot/css/fonts.css`, `wwwroot/fonts/`)
- **Bootstrap 5**, **Chart.js**, **Font Awesome**, **IMask** e `wwwroot/css/portal.css` servidos localmente no painel operacional e no Portal do Cliente (sem CDN; `landing.css` e `marketing.css` foram removidos)
- **BCrypt.Net-Next** para senhas, **ClosedXML** para Excel, **QuestPDF** para PDF e **DnsClient** para validação de domínio de e-mail
- **xUnit** + `Microsoft.AspNetCore.Mvc.Testing` (**454 testes** em `GestPro.Tests`)
- **CSP com nonce**, antiforgery global, rate limiting particionado por IP e `(IP, usuário)` e health checks (`/health` e `/health/live`)

## Rodar localmente

Requisitos: [.NET SDK 10](https://dotnet.microsoft.com/download) (`net10.0`),
opcionalmente [Node.js](https://nodejs.org/) (apenas se for alterar `src/tw.css` e
rodar `npm run build`) e Docker para o PostgreSQL.

```bash
git clone <url-do-repositório>
cd VelionOS

# Opcional — apenas ao alterar src/tw.css:
npm install && npm run build

export GESTPRO_ADMIN_PASSWORD='uma-senha-forte'
export GESTPRO_VENDEDOR_PASSWORD='outra-senha-forte'
dotnet run
```

Abra `http://localhost:5255` (perfil `http` do `launchSettings.json`) e entre com
`admin` ou `vendedor` e a senha que você definiu (configure um transporte de
e-mail abaixo caso queira enviar links reais de confirmação ou redefinição).

Observações:

- Em `Development` o banco é um **SQLite local** (`gestpro.db`) criado no primeiro
  start, com migrações aplicadas automaticamente, `PRAGMA journal_mode = WAL`,
  `busy_timeout = 15000` (`SqlitePragmaConnectionInterceptor`) e **dados de
  demonstração** (clientes, pedidos e lançamentos fictícios).
- As duas variáveis de senha são **obrigatórias no primeiro start**: é com elas
  que o seed cria os dois usuários iniciais.
- Para começar sem dados de demonstração, rode com
  `ASPNETCORE_ENVIRONMENT=Production` e um `ConnectionStrings__Default` (ou
  `DATABASE_URL`) apontando para o banco — o seed cria só os usuários.

### Contas iniciais

| Usuário | Papel | E-mail |
|---|---|---|
| `admin` | Admin | `admin@gestpro.com` |
| `vendedor` | Vendedor | `vendedor@gestpro.com` |

Os e-mails também podem ser usados como identificador no login e para
recuperação de senha; podem ser trocados em **Usuários**.

## Rodar com Docker Compose

Sobe o app e um PostgreSQL 17 com volume persistente:

```bash
cp .env.example .env
# edite .env com as senhas, o PFX de Data Protection em base64 e a senha dele
# (se houver); mantenha o arquivo local fora do repositório e protegido
docker compose up --build -d
curl -fsS http://localhost:8080/health
```

- O app aplica as migrações no startup e cria os usuários iniciais na primeira
  execução.
- `GESTPRO_SEED_DEMO=true` no `.env` inclui a base fictícia de demonstração.
- `docker compose logs -f app` acompanha o log; `docker compose down` preserva o
  volume e `down -v` apaga os dados.
- A imagem de produção é publicada em
  `ghcr.io/<owner>/gestpro:latest` (e `:sha-<commit>` para rollback) pelo
  workflow de deploy.

## Configuração

Variáveis lidas pelo app (todas por ambiente — nada de segredo em arquivo):

| Variável | Obrigatória | Para que serve |
|---|---|---|
| `ConnectionStrings__Default` ou `DATABASE_URL` | produção | Connection string. Aceita o formato URI (`postgresql://…`), convertido automaticamente, ou `Host=…;SSL Mode=Require`. Com `Host=...` usa PostgreSQL; vazia em desenvolvimento cai no SQLite `gestpro.db`. |
| `GESTPRO_ADMIN_PASSWORD` | 1º start | Senha do usuário `admin` criado pelo seed. |
| `GESTPRO_VENDEDOR_PASSWORD` | 1º start | Senha do usuário `vendedor` criado pelo seed. |
| `App__PublicUrl` | produção | Host público dos links de e-mail. Sem ele, os links **não são gerados** (falha fechada contra host header injection). |
| `GESTPRO_SEED_DEMO` | não | `true` inclui clientes/pedidos fictícios fora de Development. |
| `GESTPRO_SESSION_HOURS` | não | Expiração da sessão em horas (padrão 8; aceita 1–720). |
| `GESTPRO_DATAPROTECTION_CERT_BASE64` | produção | Certificado `.pfx` em base64 que criptografa as chaves de sessão em repouso no banco. **Obrigatório em produção** — o boot falha sem ele. Armazene o valor no gerenciador de segredos do provedor ou em `.env` local protegido; nunca versione o segredo. |
| `GESTPRO_DATAPROTECTION_CERT_PASSWORD` | se necessário | Senha do PFX, quando o certificado estiver protegido. Armazene-a como segredo; não versione o valor. |
| `Smtp__Host`, `Smtp__Port`, `Smtp__User`, `Smtp__Password`, `Smtp__From` | não | Envio por SMTP (STARTTLS). Sem transporte configurado o cadastro conclui e avisa que o e-mail não saiu. |
| `Email__Provider` | não | `smtp` ou `brevo`. Sem valor, usa Brevo quando `Brevo__ApiKey` existe; senão SMTP. |
| `Brevo__ApiKey`, `Brevo__From`, `Brevo__FromName` | não | Envio pela API HTTP do Brevo (HTTPS 443) — funciona onde SMTP de saída é bloqueado. `Brevo__From` cai em `Smtp__From` quando ausente. |
| `Cadastro__Modo` | não | Como o cadastro público libera acesso: `confirmacaoemail` (padrão), `aprovacaoadmin` ou `aberto`. Ver [Cadastro de usuários](#cadastro-de-usuários). |

### Proxy e IP real do cliente

O app descobre o IP real do cliente pelos headers `X-Forwarded-For/Proto/Host`
(para rate limiting por IP, log de auditoria e redirect HTTPS). Esse IP só vale
se vindo de um proxy confiável:

- **Padrão**: só o loopback é aceito. Se seu proxy tem IPs fixos, adicione-os a
  `KnownProxies`/`KnownNetworks` no `ForwardedHeadersOptions` (procure
  `UseForwardedHeaders` no `Program.cs`).
- **`Trust__ProxyHeaders=true`**: aceita `X-Forwarded-For` de qualquer origem;
  use apenas em PaaS com proxy de IPs dinâmicos (Render, Heroku). **Nunca** deixe o cliente alcançar o app direto nesse modo: ele falsificaria o
  IP e furaria rate limits e logs.

Sem confiança nem proxy conhecido, todas as requisições parecem vir do próprio
proxy e todos os usuários compartilham as mesmas partições de rate limiter.

### Cadastro de usuários

`Cadastro__Modo` decide como uma conta criada na tela de registro passa a ter
acesso:

| Valor | Como libera | Quando usar |
|---|---|---|
| `confirmacaoemail` (padrão) | link de confirmação por e-mail (24 h, uso único) | há SMTP de saída disponível |
| `aprovacaoadmin` | o cadastro nasce **Pendente** e um administrador libera em **Usuários → ✓** | cadastro sem confirmação por link (e-mail fica só para recuperação de senha) |
| `aberto` | entra imediatamente após o cadastro | cadastro interno, sem link de confirmação (e-mail fica só para recuperação de senha) |

Qualquer outro valor — inclusive ausente — cai em `confirmacaoemail`: um erro de
digitação na configuração não abre acesso sem verificação. O modo efetivo aparece
no log de boot (`Modo de cadastro: ...`).

Nos três modos o nome de usuário é gerado a partir do e-mail e mostrado na tela
de login logo após o cadastro (ele não vai em nenhum e-mail). Contas criadas pelo
administrador em **Usuários** já nascem liberadas, e a aprovação serve também
para contas antigas presas em "confirme seu email". Em `aprovacaoadmin` a tela de
acesso esconde o "Reenviar email de confirmação".

### Envio de e-mail (SMTP ou API HTTP)

Dois fluxos dependem de e-mail: **confirmação de conta** (link válido por 24 h,
uso único) e **redefinição de senha** (2 h, uso único). No modo padrão
(`confirmacaoemail`) o login exige conta com e-mail confirmado e a tela de
acesso oferece "Reenviar email de confirmação"; nos modos `aprovacaoadmin` e
`aberto` o cadastro dispensa o link de confirmação, mas a recuperação de senha
continua usando o transporte configurado.

Dois transportes, escolhidos por `Email__Provider`:

| Transporte | Como autentica | Quando usar |
|---|---|---|
| `brevo` | `Brevo__ApiKey`, HTTPS 443 | hospedagem que bloqueia SMTP de saída (Render Free, Heroku) ou com IP de saída dinâmico |
| `smtp` | login + SMTP key, STARTTLS 587 | servidor próprio/VPS, ou provedor com IP fixo autorizado |

Sem `Email__Provider`, a presença de `Brevo__ApiKey` decide (API HTTP vence). O
transporte efetivo aparece no log de boot: `Envio de e-mail: Brevo (configurado)`.

O link é montado a partir de `App__PublicUrl`. Sem ela em produção, o envio falha
fechado — de propósito, para não usar o `Host` da requisição (host header
injection). Em `Development`, sem transporte configurado, o link é **escrito no
log** em vez de enviado, o que permite testar o fluxo inteiro sem provedor:

```bash
grep -A3 "Link de confirmação" <log-da-aplicação>
```

#### Exemplo com Brevo

1. **Remetente** — *Senders, Domains & Dedicated IPs → Senders → Add a sender* e
   confirme o e-mail. Para produção, autentique um **domínio próprio** (DKIM +
   SPF no Brevo): enviar "de" `@gmail.com` ou `@protonmail.com` através de outro
   relay não alinha SPF/DKIM e tende a cair em spam.
2. **Credenciais** — *SMTP & API → SMTP*: copie o **login** (ex.:
   `9xxxxx001@smtp-brevo.com`) e gere uma **SMTP key** (`xsmtpsib-…`). A **API
   key não serve** para SMTP.
3. **IP autorizado** — o Brevo bloqueia IPs não listados em *Authorized IPs*.
   Libere o IP de saída; IP residencial muda com o tempo e o envio passa a
   falhar com `525 Unauthorized IP address`.
4. **Configuração**:

```env
SMTP_HOST=smtp-relay.brevo.com
SMTP_PORT=587
SMTP_USER=SEU_SMTP_LOGIN
SMTP_PASSWORD=SUA_SMTP_KEY
SMTP_FROM="Vélion OS <nao-responda@seudominio.com>"
APP_PUBLIC_URL=https://seudominio.com
```

| Sintoma no log | Causa |
|---|---|
| `525 Unauthorized IP address` | IP de saída fora da lista autorizada do Brevo |
| `535 Authentication failed` | API key no lugar da SMTP key, ou login incorreto |
| `550 sender not verified` | `Smtp__From` não é um remetente verificado |
| timeout ou erro de TLS | porta 465 (TLS implícito); o cliente do app usa STARTTLS na 587 |

`Smtp__From` aceita nome de exibição (`Vélion OS <...>`). A falha de envio nunca
derruba o cadastro: a conta é criada e a tela avisa que o e-mail não saiu.

#### Brevo por API HTTP (recomendado sem SMTP)

Mesma conta do Brevo, outra porta: HTTPS 443, sem allowlist de IP. É o caminho
para hospedagem gratuita que bloqueia 25/465/587.

1. *SMTP & API → API Keys* → **Create a new API key** (`xkeysib-…`). É uma chave
   diferente da SMTP key.
2. O remetente precisa estar verificado (mesma regra do SMTP).
3. **Configuração**:

```env
Email__Provider=brevo
Brevo__ApiKey=xkeysib-...
Brevo__From=nao-responda@seudominio.com
Brevo__FromName=Vélion OS
APP_PUBLIC_URL=https://seudominio.com
```

O envio usa `POST https://api.brevo.com/v3/smtp/email` com timeout de 10 s. Um
`429` (limite de taxa) é repetido **uma vez**; `5xx` não é repetido de propósito,
porque a API não tem chave de idempotência e a repetição poderia duplicar o
e-mail. Falha vira log com status e mensagem do Brevo — nunca com a chave.

| Sintoma no log | Causa |
|---|---|
| `401 Unauthorized` | chave revogada ou copiada incompleta |
| `400 sender not valid` | `Brevo__From` não é remetente verificado |
| `429 Too Many Requests` | limite diário/por segundo do plano; o app repete uma vez e desiste |

## Testes e cobertura

```bash
npm run build # opcional, apenas ao alterar src/tw.css

dotnet build

dotnet test GestPro.Tests/GestPro.Tests.csproj

dotnet test GestPro.Tests/GestPro.Tests.csproj \
  --collect:"XPlat Code Coverage" --settings coverlet.runsettings
python3 scripts/coverage_gate.py
```

- A suíte reúne **454 testes** em `GestPro.Tests` (integração de ponta a ponta
  HTTP + banco, testes unitários de regras/validação e smoke de migrations SQLite),
  com dublês apenas para envio de e-mail e consulta na ReceitaWS.
- O piso de cobertura é **ratchet**: `scripts/coverage_gate.py` compara o total
  com o piso versionado (hoje **84.0%** de linhas) e falha se regredir.
- O CI (`.github/workflows/ci.yml`) roda build, testes, cobertura, checagem de
  pacotes vulneráveis e `dotnet ef migrations has-pending-model-changes`.

## Arquitetura

```
Controllers/    12 controllers MVC (Account, CspReport, Customers, Dashboard,
                Financial, Home, NotasFiscais, Orders, Portal, Reports, Search, Users)
Models/         entidades (inclui ContactLead), view models de erro/contato e OrderStatus
ViewModels/     contratos das telas + DataAnnotations
Validation/     regras e mensagens compartilhadas (ValidationRules, atributos)
Services/       e-mail (SMTP/Brevo), SignInService, ReceitaService (cache 24h),
                NotaFiscalEmissorService, DebtorQueries, ContactLeadRetentionService, health
Data/           AppDbContext, AppDbContextFactory (Npgsql), DbInitializer (WAL + seed),
                SqlitePragmaConnectionInterceptor, ConexaoPostgres, Normalization e Migrations
Views/          Razor (Views/Home/, Views/Portal/, Views/Account/, painel operacional)
src/            entrada Tailwind CSS v4 (tw.css)
wwwroot/        css/tw.css, css/fonts.css, css/portal.css, css/site.css, fonts/ e lib/ locais
GestPro.Tests/  454 testes (Integration/, SmokeSqliteMigrationsTests, TestDoubles, etc.)
scripts/        gate de cobertura (coverage_gate.py) e gerador do favicon
```

Decisões que sustentam o resto:

- **Catálogo único de status** (`Models/OrderStatus.cs`): controllers, views,
  validação e gráficos saem da mesma lista. Não existe string de status solta.
- **Regras de validação em um lugar** (`Validation/ValidationRules.cs`): limites,
  mensagens e atributos compartilhados; mensagens com número têm teste de
  coerência contra a constante real.
- **Escrita sempre validada no servidor**: os formulários não dependem de
  validação de cliente para aceitar ou recusar dados; `OrdersController`
  recalcula totais no servidor e `FinancialController.AddPayment` atualiza
  `AmountPaid` atomicamente com normalização canônica do método de pagamento.
- **Sem CDN em produção**: CSS/JS/fontes locais (`tw.css`, `fonts.css`,
  `portal.css`, `site.css`, `lib/`) e CSP com nonce por requisição, permitindo
  `report-uri /CspReport` para auditar violações.
- **Migrações no startup com retry e histórico forward**: vários pods podem
  subir juntos; a corrida é tratada em `DbInitializer.MigrateWithRetry`.
  As migrations são scaffoldeadas contra PostgreSQL (`AppDbContextFactory`),
  incluindo a criação e posterior remoção de `LoginVerificationChallenges`
  (`20261130195151_AddLoginVerificationChallenges` seguida de
  `20261202212023_DropLoginVerificationChallenges`).
- **Concorrência no SQLite**: `DbInitializer` habilita `PRAGMA journal_mode = WAL`
  e `SqlitePragmaConnectionInterceptor` aplica `PRAGMA busy_timeout = 15000` e
  `PRAGMA synchronous = NORMAL` em toda conexão aberta.

## Segurança

- Senhas com **BCrypt** (`SignInService` com hash dummy contra enumeração por
  timing); tokens de confirmação (24 h) e redefinição de senha (2 h) guardados
  apenas como **hash**, com uso único.
- **Antiforgery global** em métodos não idempotentes, **rate limiting**
  particionado por `(IP, usuário)` no login e por IP nos demais endpoints
  públicos/sensíveis, e **lockout** por tentativas inválidas.
- **CSP** restritiva com nonce + endpoint de relatório (`/CspReport`); headers
  `X-Content-Type-Options`, `X-Frame-Options`, `Referrer-Policy`,
  `Permissions-Policy` e COOP/CORP.
- **Chaves de proteção de dados** no banco (cifradas por certificado PFX em
  produção) e sessão invalidada por `SecurityStamp` ao trocar/redefinir senha
  ou editar usuário.
- **Links de e-mail** só com host fixo (`App__PublicUrl`), nunca com o `Host` da
  requisição — evita roubo de token por host header injection.
- **Leads de contato** sanitizados no servidor antes de persistir em
  `ContactLeads` e expurgados automaticamente após 24 meses pelo
  `ContactLeadRetentionService`.
- Detalhes, versões suportadas e como reportar: [SECURITY.md](SECURITY.md).

## Limitações conhecidas

- **Uma empresa por instância** (single-tenant): não há `TenantId` nem
  isolamento multiempresa; o Portal do Cliente restringe acesso por papel
  (`PortalCliente` para `Admin`/`Cliente`) sobre dados de demonstração.
- A **nota fiscal** é o registro interno (numeração, série, DANFE em PDF); não há
  transmissão para SEFAZ nem assinatura digital.
- **SQLite** com `WAL` e `busy_timeout = 15000` atende bem desenvolvimento e
  instância única concorrente; múltiplas instâncias e backup contínuo pedem
  PostgreSQL.
- Pedidos com status **fora do catálogo** (gravados antes da fase 19) não são
  migrados: o painel os ignora e a edição passa a exigir um status válido.
- O piso de cobertura é de **linhas**; cobertura de ramos é acompanhada, mas não
  bloqueia o merge.

## Deploy

Passo a passo de produção (Neon/PostgreSQL, provedor com Docker, backup e
verificação pós-deploy): [DEPLOY.md](DEPLOY.md). O passo a passo específico do
Render — incluindo health check, variáveis e diagnóstico de falhas — está em
[DEPLOY.md §7](DEPLOY.md#7-deploy-no-render-passo-a-passo).

Resumo:

1. Configure `DATABASE_URL`, `App__PublicUrl`, as senhas do seed e o transporte
   de e-mail (`Email__Provider` + `Brevo__ApiKey` ou `Smtp__*`) no painel do
   provedor. Sem SMTP de saída, use `Cadastro__Modo=aprovacaoadmin`.
2. Publique a imagem (`main` publica `ghcr.io/<owner>/gestpro:latest`) ou use
   `docker compose up -d`.
3. Confira `/health` (200 = banco acessível) e os logs de migração.
   Para o health check do provedor, prefira `/health/live` (200 enquanto o
   processo está de pé, sem consultar o banco) e monitore `/health` por fora —
   assim um banco que está acordando não reinicia a aplicação.
4. Teste login, cadastro de cliente e um pedido; reinicie e confirme que os
   dados persistem.

## Contato

Licenciamento, suporte e segurança: **VelionOS@protonmail.com**.

Para vulnerabilidades, ver [SECURITY.md](SECURITY.md) — não abra issue pública.
