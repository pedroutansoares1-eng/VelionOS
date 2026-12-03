# Contribuindo com o VélionOS

Obrigado pelo interesse em contribuir com o **VélionOS**! Este guia descreve os pré-requisitos, o fluxo de desenvolvimento local, os testes obrigatórios e os padrões adotados pelo projeto.

---

## Pré-requisitos

- **[.NET 10 SDK](https://dotnet.microsoft.com/download)** (`10.0.x`)
- **[Node.js e npm](https://nodejs.org/)** (para compilar o Tailwind CSS v4)
- **Python 3** (opcional para desenvolvimento diário, necessário para executar o gate de cobertura `scripts/coverage_gate.py`)

---

## Rodando localmente

1. Clone o repositório e restaure as dependências:

```bash
git clone https://github.com/pedroutansoares1-eng/VelionOS.git
cd VelionOS
dotnet restore
npm install
```

2. Gere o CSS do Tailwind e inicie a aplicação em modo local:

```bash
npm run build
dotnet run -- --local
```

---

## Recompilando o Tailwind CSS

Sempre que alterar classes utilitárias em views `.cshtml`, `src/tw.css` ou arquivos de frontend, regenere `wwwroot/css/tw.css`:

```bash
npm run build
```

---

## Testes e Gate de Cobertura

Execute a suíte de testes unitários e de integração:

```bash
dotnet test
```

Para executar exatamente como no CI — coletando cobertura com Coverlet e validando o piso mínimo configurado em `scripts/coverage_gate.py`:

```bash
dotnet test GestPro.Tests/GestPro.Tests.csproj --no-restore --verbosity normal --collect:"XPlat Code Coverage" --settings coverlet.runsettings
python3 scripts/coverage_gate.py
```

Se a sua mudança alterar entidades ou mapeamentos do `DbContext`, valide também que não existem alterações pendentes sem migration:

```bash
dotnet tool restore
dotnet ef migrations has-pending-model-changes --project .
```

---

## Padrões de Código e Pull Requests

- **Formatação:** respeite as regras definidas em `.editorconfig` (UTF-8, `LF`, 4 espaços para `.cs`/`.cshtml` e 2 espaços para `.css`/`.json`/`.yml`/`.sh`).
- **Escopo limpo:** mantenha cada PR focado em um único problema ou melhoria. Evite alterações não relacionadas em arquivos fora do escopo.
- **Segurança por padrão:** preserve contratos de segurança existentes (proteção antiforgery, CSP, rate limiting, isolamento de acesso por papel e validações fail-closed). Nunca enfraqueça verificações de autenticação ou autorização.
- **Cobertura de testes:** novas regras de negócio e correções de bugs devem vir acompanhadas de testes em `GestPro.Tests`, mantendo a cobertura acima do piso do projeto.
- **Sem artefatos locais:** não versione arquivos `.env`, bancos SQLite (`*.db`), `bin/`, `obj/`, `TestResults/` ou `repomix-output.xml`.
- **Checklist do PR:** preencha o [template de Pull Request](.github/PULL_REQUEST_TEMPLATE.md) e vincule a issue correspondente, se houver.
- **Conduta:** todas as interações no repositório seguem o [Código de Conduta](CODE_OF_CONDUCT.md).
