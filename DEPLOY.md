# Deploy do Vélion OS com Neon

Este guia cobre o deploy em provedor de hospedagem com Docker + PostgreSQL
gerenciado (Neon). Para subir tudo em um host único com `docker compose`
(app + Postgres + volume), o caminho curto está no
[README](README.md#rodar-com-docker-compose).

## Pré-requisitos

- Conta no GitHub, Neon e um provedor de hospedagem com suporte a Docker.
- Docker instalado localmente apenas se desejar validar a imagem.
- Nenhuma senha, arquivo `.db` ou arquivo `.env` deve ser enviado ao GitHub.

## 1. Criar o banco no Neon

1. Acesse `neon.tech` e crie um projeto gratuito.
2. Crie ou copie a connection string do banco.
3. Mantenha a string somente no gerenciador de secrets do provedor de hospedagem. Não grave a senha em `appsettings.json`, no código ou no Git.

Exemplo de formato, usando valores fictícios:

```text
Host=ep-exemplo.neon.tech;Database=neondb;Username=usuario;Password=senha;SSL Mode=Require
```

Saída esperada: um banco PostgreSQL acessível e uma connection string disponível para configuração do serviço.

## 2. Validar e subir o repositório

Na raiz do projeto:

```powershell
git status
dotnet build
dotnet test GestPro.Tests\GestPro.Tests.csproj
git add .
git commit -m "Prepare deployment with Neon PostgreSQL"
git push origin main
```

Saída esperada:

```text
Build succeeded.
Passed! - Failed: 0
```

Antes do `git add`, confirme que `git status` não lista `*.db`, `.env`, `appsettings.Production.json` ou arquivos com secrets.

## 3. Criar o serviço no provedor de hospedagem

1. Acesse o painel do seu provedor de hospedagem e crie um serviço.
2. Escolha `Create Service` → `GitHub`.
3. Selecione o repositório e a branch `main`.
4. Escolha o modo de build por Dockerfile.
5. Use a porta `8080`.
6. Configure as variáveis de ambiente:

```text
ASPNETCORE_ENVIRONMENT=Production
DATABASE_URL=Host=ep-exemplo.neon.tech;Database=neondb;Username=usuario;Password=senha;SSL Mode=Require
GESTPRO_ADMIN_PASSWORD=uma-senha-forte
GESTPRO_VENDEDOR_PASSWORD=outra-senha-forte
GESTPRO_DATAPROTECTION_CERT_BASE64=<PFX codificado em base64>
GESTPRO_DATAPROTECTION_CERT_PASSWORD=<senha do PFX, se houver>

# Host público fixo usado nos links de e-mail (confirmação e recuperação de
# senha). Sem ele o app sobe normalmente, mas os links NÃO são gerados — e com
# razão: o host viria do request, e um atacante poderia injetar um host falso via
# header Host/X-Forwarded-Host para roubar os tokens (host header injection).
App__PublicUrl=https://seu-dominio.com
```

O certificado de Data Protection é obrigatório em produção. Armazene o PFX
como segredo no provedor de hospedagem e injete seu conteúdo em base64 por
`GESTPRO_DATAPROTECTION_CERT_BASE64`; configure também a senha em
`GESTPRO_DATAPROTECTION_CERT_PASSWORD` se o PFX for protegido. Não coloque o
arquivo `.pfx` nem os valores reais no repositório. Para Docker Compose, use um
`.env` local ignorado pelo Git, com acesso restrito (por exemplo,
`chmod 600 .env`); o Compose falha antes de iniciar se o conteúdo em base64
estiver ausente.

Variável opcional de segurança:

```text
# Timeout de sessão em horas (padrão 8; aceita 1-720). Sem "lembrar de mim",
# a sessão expira após esse período; valores fora da faixa caem para 8.
GESTPRO_SESSION_HOURS=8
```

Use os valores reais somente no painel do provedor. Não copie a connection string real para este arquivo.

Saída esperada: o provedor inicia o build do Dockerfile e cria uma revisão do serviço.

## 4. Primeiro deploy

O container usa `ASPNETCORE_URLS=http://0.0.0.0:8080`, expõe a porta `8080` e inicia com:

```text
dotnet GestPro.dll
```

O startup executa `context.Database.Migrate()`. Portanto, as migrações PostgreSQL pendentes são aplicadas automaticamente no primeiro start, sem comando manual adicional.

No log do serviço, espere mensagens equivalentes a:

```text
Applying migration ...
Now listening on: http://0.0.0.0:8080
Application started
```

Se o banco já contiver dados, o seed não recria registros: ele só roda quando a tabela `Users` está vazia.

### Migração de unicidade (Fase 13)

A migração `Fase13UnicidadeNormalizada` troca os índices únicos case-sensitive de
`Users.Email`/`Username` por índices sobre colunas normalizadas (minúsculas, sem
espaços) e cria índices únicos para documento/e-mail de cliente. Ela também
resolve duplicados que a checagem em código deixou passar antes:

- **Usuários**: a conta de menor `Id` é preservada; as demais são renomeadas para
  `*_dup{Id}` (e-mail no formato `local_dup{Id}@dominio`) e continuam válidas.
- **Clientes**: o cadastro e o histórico são preservados; o documento ou e-mail
  repetido do registro mais novo é **limpo** (fica nulo) e deve ser recadastrado
  pelo operador.

Se existiam duplicados, o PostgreSQL registra um `NOTICE` no log do serviço
durante a migração, com a contagem por tipo. Vale conferir esse log no primeiro
deploy e revisar os cadastros afetados.

## 5. Verificação pós-deploy

1. Abra a URL pública do serviço.
2. Teste login com as credenciais definidas nas variáveis `GESTPRO_ADMIN_PASSWORD` e `GESTPRO_VENDEDOR_PASSWORD`.
3. Crie um cliente de teste.
4. Reinicie o serviço e confirme que o cliente continua no Neon.
5. Confira os logs para erros de conexão, migração ou SSL.

## Validação opcional da imagem local

```powershell
docker build -t gestpro:local .
docker run --rm -p 8080:8080 `
  -e ASPNETCORE_ENVIRONMENT=Production `
  -e DATABASE_URL="Host=...;Database=...;Username=...;Password=...;SSL Mode=Require" `
  -e GESTPRO_ADMIN_PASSWORD="..." `
  -e GESTPRO_VENDEDOR_PASSWORD="..." `
  -e GESTPRO_DATAPROTECTION_CERT_BASE64 `
  -e GESTPRO_DATAPROTECTION_CERT_PASSWORD `
  -e App__PublicUrl="https://seu-dominio.com" `
  gestpro:local
```

Não use credenciais reais em histórico de shell compartilhado.

## 6. Backup do banco de dados

O banco (PostgreSQL no Neon) guarda todos os dados do negócio: clientes,
pedidos, financeiro e notas fiscais. Sem backup, uma exclusão acidental ou
corrupção significa perda permanente.

### Estratégia recomendada (Neon)

1. **Ponto de restauração (PITR) do próprio Neon** — ative no painel do Neon
   (Settings → Restore). Guarda o histórico contínuo do banco e permite voltar
   a qualquer ponto nas últimas 7 dias (plano gratuito) ou até 30 dias
   (planos pagos). É a primeira linha de defesa.
2. **Snapshots agendados** — no Neon, configure snapshots automáticos diários
   ( Projects →Snapshots). Servem para "voltar ontem" de forma rápida sem
   rodar PITR.
3. **Dump fora da plataforma (defesa contra exclusão da conta)** — mesmo com
   PITR, exporte uma cópia para um local que você controla:

   ```bash
   # Requer o pg_dump local (client PostgreSQL 14+)
   pg_dump "$DATABASE_URL" -Fc -f gestpro-$(date +%Y%m%d).dump
   ```

   Agende (cron local ou GitHub Actions com `schedule`) para rodar diariamente
   e envie o arquivo para um bucket/objeto storage com versionamento (ex.:
   Cloudflare R2, Backblaze B2, S3). Mantenha ao menos 30 dias.

### Restauração

- **Neon PITR/snapshot:** use o botão de restore do painel do Neon.
- **Dump manual:** `pg_restore --clean --if-exists -d "$DATABASE_URL" gestpro-AAAAMMDD.dump`

### Checklist mínimo

- [ ] PITR habilitado no Neon
- [ ] Snapshots diários configurados
- [ ] Dump `pg_dump` agendado para storage externo (além do Neon)
- [ ] Teste de restauração executado ao menos uma vez (um backup só vale se
      já foi restaurado com sucesso alguma vez)

> Regra prática: **3-2-1** — 3 cópias dos dados, em 2 meios diferentes, com
> 1 cópia fora da plataforma (não só no Neon).

## 7. Deploy no Render (passo a passo)

O Render não tem região no Brasil; a mais próxima é **Virginia (us-east-1)**.

### 7.1 Banco (Neon)

1. Crie o projeto em `sa-east-1` (São Paulo) e copie a connection string
   **pooled** (host com `-pooler`).
2. O app aceita a URI como o Neon entrega
   (`postgresql://...?sslmode=require`) e também o formato
   `Host=...;SSL Mode=Require` — a URI é convertida automaticamente.
3. No plano gratuito o banco suspende após ~5 min de inatividade: a primeira
   consulta demora 1–3 s. As migrações têm 5 tentativas com backoff, então o
   primeiro start não falha por causa disso.

### 7.2 Serviço

1. **New → Web Service**.
2. Fonte: **Deploy an existing image** (`ghcr.io/<owner>/gestpro:latest`) ou
   **Build and deploy from a Git repository** (Dockerfile na raiz).
3. Região **Virginia (us-east-1)**; instância **Free** para avaliar.
4. **Health Check Path:** `/health/live` — não consulta o banco (ver
   [README](README.md#deploy)).
5. Para a imagem privada do GHCR, informe usuário do GitHub e um PAT com
   `read:packages` em *Registry Credentials*.
6. Ative *Auto-Deploy* se disponível para imagem; senão use *Manual Deploy*
   após cada merge em `main`.

### 7.3 Variáveis de ambiente

```text
PORT=8080
DATABASE_URL=postgresql://usuario:senha@ep-...-pooler.sa-east-1.aws.neon.tech/neondb?sslmode=require
App__PublicUrl=https://SEU-SERVICO.onrender.com
GESTPRO_ADMIN_PASSWORD=uma-senha-forte
GESTPRO_VENDEDOR_PASSWORD=outra-senha-forte

# Sem SMTP de saída no plano free: o admin libera os cadastros em Usuários.
Cadastro__Modo=aprovacaoadmin

# E-mail por HTTPS 443 (funciona onde SMTP é bloqueado).
Email__Provider=brevo
Brevo__ApiKey=xkeysib-...
Brevo__From=nao-responda@seudominio.com
Brevo__FromName=Vélion OS
```

Não defina `GESTPRO_SEED_DEMO` em produção — ele grava clientes e pedidos
fictícios na base real.

`PORT` é obrigatório: o container escuta `0.0.0.0:8080` e o Render roteia pelo
valor de `PORT`. Sem ele, o serviço responde 502 mesmo com o processo de pé.

### 7.4 Primeiro deploy — o que deve aparecer no log

```text
Banco de dados configurado: PostgreSQL
Modo de cadastro: AprovacaoAdmin
Envio de e-mail: Brevo (configurado)
Applying migration ...
Now listening on: http://0.0.0.0:8080
```

Se `DATABASE_URL` vier como URI, aparece também
`DATABASE_URL veio em formato URI ... convertida para chave=valor do Npgsql`.

Depois: entre como `admin` (senha de `GESTPRO_ADMIN_PASSWORD`), abra **Usuários**
e libere os cadastros pendentes no botão ✓.

### 7.5 E-mail no plano gratuito

O Render Free bloqueia saída SMTP (25/465/587) e a porta 2525 do Brevo exige
plano pago. Use a **API HTTP** (`Email__Provider=brevo`): HTTPS 443, sem allowlist
de IP. Com ela, confirmação de conta e "esqueceu a senha" voltam a funcionar — e
`Cadastro__Modo` pode voltar para `confirmacaoemail` se você quiser cadastro
aberto.

### 7.6 Problemas conhecidos

| Sintoma no log | Causa e correção |
|---|---|
| `Couldn't set postgresql://...` | imagem anterior à normalização de URI; publique a `latest` ou use `Host=...;SSL Mode=Require` |
| `GESTPRO_ADMIN_PASSWORD and GESTPRO_VENDEDOR_PASSWORD must be configured` | variáveis de seed ausentes no primeiro start |
| `Exited with status 139` após 5 tentativas de migração | falha de configuração (connection string/senha); corrija a variável e redeploye |
| 502 ou timeout no health check | use `/health/live`; o `/health` consulta o banco e pode passar de 5 s com o Neon acordando |
| `525 Unauthorized IP address` | SMTP do Brevo com IP fora da allowlist — use a API HTTP |
| `401 Unauthorized` no Brevo | chave revogada ou copiada incompleta |
| `400 sender not valid` | `Brevo__From` não é um remetente verificado |

### 7.7 Checklist

- [ ] `PORT=8080`, `DATABASE_URL`, `App__PublicUrl` e senhas do seed definidos
- [ ] Health check em `/health/live`
- [ ] `Cadastro__Modo` coerente com o transporte de e-mail disponível
- [ ] Login do admin, um cliente de teste e um pedido
- [ ] Reiniciar o serviço e confirmar que os dados persistem
- [ ] Senha do Neon e chaves do Brevo rotacionadas após qualquer exposição
