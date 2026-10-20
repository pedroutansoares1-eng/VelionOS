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

# Host público fixo usado nos links de e-mail (confirmação e recuperação de
# senha). Sem ele o app sobe normalmente, mas os links NÃO são gerados — e com
# razão: o host viria do request, e um atacante poderia injetar um host falso via
# header Host/X-Forwarded-Host para roubar os tokens (host header injection).
App__PublicUrl=https://seu-dominio.com
```

Variáveis opcionais de segurança (recomendadas em produção):

```text
# Certificado X509 (.pfx) que criptografa as chaves de sessão em repouso no
# banco. Sem ele, um vazamento do banco permitiria forjar cookies.
GESTPRO_DATAPROTECTION_CERT_PATH=/caminho/para/cert.pfx
GESTPRO_DATAPROTECTION_CERT_PASSWORD=senha-do-certificado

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
