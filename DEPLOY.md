# Deploy do GestPro com Neon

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
```

Variáveis opcionais de segurança (recomendadas em produção):

```text
# Host público fixo usado nos links de e-mail (confirmação e recuperação de
# senha). Sem ela, o host vem do request e um atacante pode injetar um host
# falso via header Host/X-Forwarded-Host para roubar tokens.
App__PublicUrl=https://seu-dominio.com

# Certificado X509 (.pfx) que criptografa as chaves de sessão em repouso no
# banco. Sem ele, um vazamento do banco permitiria forjar cookies.
GESTPRO_DATAPROTECTION_CERT_PATH=/caminho/para/cert.pfx
GESTPRO_DATAPROTECTION_CERT_PASSWORD=senha-do-certificado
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
  gestpro:local
```

Não use credenciais reais em histórico de shell compartilhado.
